using System;
using System.Collections.Generic;
using AliceLink;
using Alice.Link;
using UnityEngine;

namespace Alice.Crafting
{
    /// <summary>Whoever holds a ticket is told when the vanilla consumption it was reserved for has happened - or been called off.</summary>
    internal interface ITicketOwner
    {
        /// <param name="consumed">True: the bag's share was really removed and the escrow was used (commit). False: nothing was consumed (cancel and refund).</param>
        void Settle(Ticket ticket, bool consumed);
    }

    /// <summary>
    /// Materials the server is holding for this player (CraftReserve): exactly <see cref="Held"/>, in escrow, never in the bag.
    /// Bound to the one requirement array, quality and multiplier it was reserved for, so that only that consumption can use it.
    /// </summary>
    internal sealed class Ticket
    {
        public uint Id;
        public CraftPurpose Purpose;
        public Dictionary<string, int> Held = new Dictionary<string, int>();
        public float Deadline;

        /// <summary>How long the server said it would hold this reservation, counted from the moment its reply arrived.</summary>
        public float Lifetime;

        public Piece.Requirement[] Source = null!;
        public int Quality;
        public int Multiplier;
        public string Key = "";
        public ITicketOwner Owner = null!;
        public bool Settled;

        /// <summary>
        /// Crafts this reservation was made for (AAA_Crafting's amount box; 1 everywhere else). With more than one, <see cref="Multiplier"/> and
        /// <see cref="Source"/> describe ONE craft, <see cref="Held"/> is the whole batch's shortfall, and each craft takes its unit from
        /// <see cref="Remaining"/>, escrow first (EscrowMath.UnitSplit); the ticket is committed the moment Remaining is used up.
        /// </summary>
        public int Units = 1;

        /// <summary>What a batch ticket still holds unused (a copy of Held at first). Unused on single tickets.</summary>
        public Dictionary<string, int> Remaining = new Dictionary<string, int>();

        /// <summary>A batch ticket: at least one of its crafts has run (DoCrafting), so it is settled at the end of the frame, not per craft.</summary>
        public bool BatchStarted;

        public bool IsBatch => Units > 1;
    }

    /// <summary>
    /// Client end of crafting and building from chests: the escrow round trips and the one place vanilla's consumption is bent.
    ///
    /// ZERO ITEM LOSS, and no top-up (the owner): reserved items never enter the bag. Vanilla's check is told bag + escrow is enough; when vanilla
    /// then consumes (Player.ConsumeResources), this class removes only the bag's share and Commits the escrow - and ONLY then. Every other
    /// outcome is a Cancel, which the server answers with a refund. Commit and Cancel are retried until the server answers, because the
    /// server settles an unanswered ticket by refunding (so a lost Commit can duplicate one craft's escrow share, never lose anything).
    /// </summary>
    internal static class Escrow
    {
        public delegate void ReserveDone(CraftReserveReply? reply, Status status);

        /// <summary>Stop trusting a ticket this long before the server would refund it.</summary>
        public const float ExpiryMarginSeconds = 3f;

        /// <summary>Resend a commit or cancel that has not been answered this soon. Both are idempotent on the server, so a copy is always safe.</summary>
        private const float TicketRetrySeconds = 1.5f;

        /// <summary>Stop trying after this long: by then the server has handed an unanswered craft reservation back on its own.</summary>
        private const float GiveUpAfterSeconds = 45f;

        /// <summary>
        /// True once Alice has seen the game consume materials in a way it did not plan for (see NoteUnmatched). Crafting and building from
        /// chests then stay off until the game is restarted: the checks would keep saying yes while the consumption no longer matches them.
        /// </summary>
        public static bool Disabled { get; private set; }

        private sealed class TicketOp
        {
            public Op Op;
            public uint Id;
            public float Created;
            public float NextTry;
            public int Tries;
            public bool Finished;
        }

        private static readonly List<TicketOp> Outbox = new List<TicketOp>();

        // ---- reserve ------------------------------------------------------------------------------------------------

        /// <summary>
        /// Asks the server to take these materials out of the chests and hold them. The reply is checked here: the server's echo of what
        /// it took must equal what was asked, exactly, or the reservation is cancelled on the spot and <paramref name="done"/> gets no ticket.
        /// </summary>
        public static bool Reserve(CraftPurpose purpose, ZdoRef station, List<Need> needs, ReserveDone done)
        {
            CraftReserveReq request = new CraftReserveReq { Station = station, Purpose = purpose };
            List<Need> asked = new List<Need>();
            foreach (Need need in needs)
            {
                if (need.Amount < 1 || need.Amount > ushort.MaxValue)
                {
                    return false; // cannot be asked for exactly on the wire, and a ticket must record exactly what is held: ask for nothing
                }
                ushort amount = (ushort)need.Amount;
                request.Needs.Add(new CraftNeed { Item = need.Item, Amount = amount });
                asked.Add(new Need(need.Item, amount));
            }
            if (request.Needs.Count == 0 || request.Needs.Count > CraftNeed.MaxLines)
            {
                return false;
            }
            // The chests the materials were counted in, for the server to read first (0.15.1; an older server ignores them).
            request.Hints = ChestStock.HintsFor(asked);
            return LinkClient.Request(Op.CraftReserve, request.Write, (status, body) =>
            {
                if (status == Status.Insufficient && body != null)
                {
                    try
                    {
                        // The server's own totals for every line: the menu shows those for a few seconds instead of the local guess.
                        ChestStock.Correct(CraftNeed.ReadList(body));
                    }
                    catch (LinkFormatException)
                    {
                        // an unreadable total changes nothing; the polite "not enough" still stands
                    }
                }
                CraftReserveReply? reply = null;
                if (status == Status.Ok && body != null)
                {
                    try
                    {
                        reply = CraftReserveReply.Read(body);
                    }
                    catch (LinkFormatException)
                    {
                        reply = null; // the server holds materials we cannot name; its own expiry refunds them
                    }
                }
                if (reply != null && reply.Id == 0)
                {
                    // The server never issues ticket 0, and a ticket without a name can never be committed or cancelled.
                    AlicePlugin.Log.LogWarning("[escrow] the server answered a reservation with ticket 0; ignoring it (its own expiry hands the materials back).");
                    done(null, Status.BadRequest);
                    return;
                }
                if (reply != null && !EscrowMath.TakenMatches(reply.Taken, asked))
                {
                    Cancel(reply.Id);
                    AlicePlugin.Log.LogWarning($"[escrow] the server's reservation {reply.Id} did not match the request; refunded it.");
                    done(null, Status.BadRequest);
                    return;
                }
                done(reply, status);
            }, (status, body) =>
            {
                // The reply came after LinkClient stopped waiting: whoever asked has already been told it failed, so nobody will ever
                // use this ticket. Hand it straight back instead of leaving the chests short until the server's own expiry.
                if (status != Status.Ok || body == null)
                {
                    return;
                }
                try
                {
                    CraftReserveReply lateReply = CraftReserveReply.Read(body);
                    Cancel(lateReply.Id);
                    AlicePlugin.Log.LogInfo($"[escrow] reservation {lateReply.Id} arrived after the wait ended; handed it back.");
                }
                catch (LinkFormatException)
                {
                    // unreadable: the server's own expiry refunds it
                }
            });
        }

        public static Ticket MakeTicket(CraftReserveReply reply, CraftPurpose purpose, List<Need> needs, Piece.Requirement[] source, int quality, int multiplier, string key, ITicketOwner owner)
        {
            return new Ticket
            {
                Id = reply.Id,
                Purpose = purpose,
                Held = EscrowMath.Total(needs),
                Deadline = Time.unscaledTime + Math.Max(1f, reply.ExpiresSeconds - ExpiryMarginSeconds),
                Lifetime = reply.ExpiresSeconds,
                Source = source,
                Quality = quality,
                Multiplier = multiplier,
                Key = key,
                Owner = owner,
            };
        }

        // ---- the one place vanilla's consumption is bent ---------------------------------------------------------------

        /// <summary>
        /// Prefix of Player.ConsumeResources. If a ticket was reserved for exactly this call, take only the bag's share and settle the
        /// ticket; otherwise leave it to vanilla. Returns true to let vanilla run.
        /// </summary>
        public static bool BeforeConsume(Player player, Piece.Requirement[] requirements, int quality, int itemQuality, int multiplier)
        {
            if (player != Player.m_localPlayer)
            {
                return true;
            }
            Ticket? ticket = Find(requirements, quality, multiplier);
            if (ticket == null)
            {
                NoteUnmatched(requirements);
                return true;
            }
            if (ticket.IsBatch)
            {
                return BeforeConsumeBatchUnit(player, ticket, requirements, quality, itemQuality, multiplier);
            }
            try
            {
                Inventory inventory = player.GetInventory();
                Func<string, int> bag = name => inventory.CountItems(name);
                List<Need> required = CraftMath.RequiredNeeds(player, requirements, quality, multiplier);

                // Bag first: if the bag alone pays for it the escrow is not needed - hand it back and let vanilla consume as always.
                if (EscrowMath.Covers(required, null, bag))
                {
                    ticket.Owner.Settle(ticket, false);
                    return true;
                }
                // Anything unexpected (the escrow does not fit the requirement, the bag cannot give its share): do not touch the escrow.
                // The product is already in the bag by now (vanilla adds it before it consumes), so refunding the escrow here means the player keeps
                // it and pays only what the bag holds - a duplicate, never a loss, which is the side this design always errs toward. Loudly.
                if (!EscrowMath.BagShare(required, ticket.Held, bag, out List<Need> fromBag))
                {
                    AlicePlugin.Log.LogWarning($"[escrow] ticket {ticket.Id}: the bag could not give its share when vanilla consumed ({CraftMath.Summarise(ticket.Held)} was held); the reservation was handed back and vanilla takes what the bag holds.");
                    ticket.Owner.Settle(ticket, false);
                    return true;
                }

                // The bag's share, one item at a time and measured rather than assumed. Inventory.RemoveItem takes the items out first and only
                // then raises the inventory's change event, so a listener that throws (another mod's, say) leaves that removal done; each item is
                // therefore attempted whatever happened to the one before, and what really came out of the bag decides what happens next.
                bool paidAny = false;
                bool exact = true;
                try
                {
                    foreach (Need share in fromBag)
                    {
                        int before = inventory.CountItems(share.Item);
                        try
                        {
                            inventory.RemoveItem(share.Item, share.Amount, itemQuality);
                        }
                        catch (Exception ex)
                        {
                            AlicePlugin.Instance.Report("escrow consume", ex);
                        }
                        int removed = before - inventory.CountItems(share.Item);
                        paidAny |= removed > 0;
                        exact &= removed == share.Amount;
                    }
                }
                finally
                {
                    // Once the bag has paid anything the escrow is spent: committing it keeps the player from paying that part twice. (If the bag
                    // owed a share and nothing came out of it, nothing is committed and the reservation goes back below.)
                    if (paidAny || fromBag.Count == 0)
                    {
                        ticket.Owner.Settle(ticket, true);
                    }
                }
                if (ticket.Settled)
                {
                    if (!exact)
                    {
                        AlicePlugin.Log.LogWarning($"[escrow] ticket {ticket.Id}: not everything the bag owed came out of it ({CraftMath.Summarise(ticket.Held)} came from chests); the reservation was committed, so this one cost slightly less than it should have.");
                    }
                    return false;
                }
                AlicePlugin.Log.LogWarning($"[escrow] ticket {ticket.Id}: nothing could be taken from the bag; the reservation was handed back and vanilla takes what the bag holds.");
                ticket.Owner.Settle(ticket, false);
                return true;
            }
            catch (Exception ex)
            {
                AlicePlugin.Instance.Report("escrow consume", ex);
                if (!ticket.Settled)
                {
                    // Failed before the bag paid anything: let vanilla take everything from the bag, and hand the escrow back.
                    AlicePlugin.Log.LogWarning($"[escrow] ticket {ticket.Id}: the consumption failed before the bag paid anything; the reservation was handed back and vanilla takes what the bag holds.");
                    ticket.Owner.Settle(ticket, false);
                    return true;
                }
                // Failed after the bag began paying: the escrow is already spent, so vanilla must NOT run - it would take the
                // bag's share a second time and the player would pay twice.
                return false;
            }
        }

        /// <summary>
        /// One craft of a batch (AAA_Crafting): escrow first. The unit's escrow part comes off <see cref="Ticket.Remaining"/>, its bag part out of the
        /// bag, measured; once Remaining is used up the ticket is committed (everything reserved went into crafts). A unit that needs nothing from the
        /// escrow is left to vanilla. Same failure rule as a single craft: once the bag has paid anything for this unit, the unit's escrow part counts
        /// as spent and vanilla must not run (it would take the bag's part twice); if nothing came out of the bag, nothing is spent.
        /// </summary>
        private static bool BeforeConsumeBatchUnit(Player player, Ticket ticket, Piece.Requirement[] requirements, int quality, int itemQuality, int multiplier)
        {
            List<Need> fromEscrow = new List<Need>();
            bool paidAny = false;
            bool spent = false;
            try
            {
                Inventory inventory = player.GetInventory();
                List<Need> unit = CraftMath.RequiredNeeds(player, requirements, quality, multiplier);
                EscrowMath.UnitSplit(unit, ticket.Remaining, out fromEscrow, out List<Need> fromBag);
                if (fromEscrow.Count == 0)
                {
                    return true; // the reservation holds nothing this craft uses: an ordinary craft from the bag
                }
                foreach (Need share in fromBag)
                {
                    if (inventory.CountItems(share.Item) < share.Amount)
                    {
                        AlicePlugin.Log.LogWarning($"[escrow] ticket {ticket.Id}: a batch craft found the bag short of its part; that craft takes what the bag holds and the reservation is untouched.");
                        return true;
                    }
                }
                bool exact = true;
                foreach (Need share in fromBag)
                {
                    int before = inventory.CountItems(share.Item);
                    try
                    {
                        inventory.RemoveItem(share.Item, share.Amount, itemQuality);
                    }
                    catch (Exception ex)
                    {
                        AlicePlugin.Instance.Report("escrow consume (batch)", ex);
                    }
                    int removed = before - inventory.CountItems(share.Item);
                    paidAny |= removed > 0;
                    exact &= removed == share.Amount;
                }
                if (fromBag.Count > 0 && !paidAny)
                {
                    AlicePlugin.Log.LogWarning($"[escrow] ticket {ticket.Id}: nothing could be taken from the bag for a batch craft; the reservation is untouched and vanilla takes what the bag holds.");
                    return true;
                }
                Spend(ticket, fromEscrow);
                spent = true;
                if (!exact)
                {
                    AlicePlugin.Log.LogWarning($"[escrow] ticket {ticket.Id}: not everything a batch craft owed came out of the bag; it cost slightly less than it should have.");
                }
                if (EscrowMath.Exhausted(ticket.Remaining))
                {
                    ticket.Owner.Settle(ticket, true); // every reserved item went into a craft: commit
                }
                return false;
            }
            catch (Exception ex)
            {
                AlicePlugin.Instance.Report("escrow consume (batch)", ex);
                if (!paidAny && !spent)
                {
                    return true; // nothing of this craft was paid yet: vanilla takes it from the bag; the batch is settled at the end of the frame
                }
                // The bag already paid its part: this craft's escrow part is spent, and vanilla must NOT run (it would take the bag's part twice).
                if (!spent)
                {
                    Spend(ticket, fromEscrow);
                }
                return false;
            }
        }

        private static void Spend(Ticket ticket, List<Need> fromEscrow)
        {
            foreach (Need e in fromEscrow)
            {
                ticket.Remaining[e.Item] = ticket.Remaining[e.Item] - e.Amount;
            }
        }

        /// <summary>The live ticket reserved for exactly this consumption, if any. A craft ticket counts only inside vanilla's DoCrafting - the
        /// same window in which CraftPatches.CountPatch lets its re-check pass on bag + escrow - so the check and the consumption can never
        /// disagree about whether an escrow is behind a craft.</summary>
        private static Ticket? Find(Piece.Requirement[] requirements, int quality, int multiplier)
        {
            Ticket? craft = CraftSession.Active;
            if (CraftSession.InDoCrafting && Matches(craft, requirements, quality, multiplier))
            {
                return craft;
            }
            Ticket? build = BuildSession.Current;
            return Matches(build, requirements, quality, multiplier) ? build : null;
        }

        private static bool Matches(Ticket? ticket, Piece.Requirement[] requirements, int quality, int multiplier)
        {
            return ticket != null && !ticket.Settled && ReferenceEquals(ticket.Source, requirements) && ticket.Quality == quality && ticket.Multiplier == multiplier;
        }

        /// <summary>
        /// A consumption that matched no ticket. Normally that is just an ordinary craft or placement. But if it is for the very requirement a live
        /// ticket was reserved for - same array, different quality or multiplier - then a game update has changed how it calls ConsumeResources: the
        /// checks (which go by the array) keep saying yes while the consumption no longer takes the escrow into account, so every such craft or
        /// placement would cost only what the bag holds. Stop it at the first one: nothing is lost (the ticket is handed back), the feature goes off.
        /// </summary>
        private static void NoteUnmatched(Piece.Requirement[] requirements)
        {
            Ticket? craft = CraftSession.InDoCrafting ? CraftSession.Active : null;
            Ticket? build = BuildSession.Current;
            bool sameCraft = craft != null && ReferenceEquals(craft.Source, requirements);
            bool sameBuild = build != null && ReferenceEquals(build.Source, requirements);
            if (!sameCraft && !sameBuild)
            {
                return;
            }
            Disabled = true;
            AlicePlugin.Log.LogError("[escrow] the game consumed the materials of a recipe or piece Alice holds a reservation for, but with a quality or multiplier Alice did not expect (a game update?). Crafting and building from chests are switched off until the game is restarted; the reservations are handed back and no item was lost. Please report this with the BepInEx log.");
            CraftSession.Abort("the game consumed materials in an unexpected way");
            BuildSession.ReleaseAll("the game consumed materials in an unexpected way");
        }

        // ---- commit / cancel, retried until answered --------------------------------------------------------------------

        public static void Commit(uint id) => Enqueue(Op.CraftCommit, id);

        public static void Cancel(uint id) => Enqueue(Op.CraftCancel, id);

        private static void Enqueue(Op op, uint id)
        {
            if (id == 0)
            {
                return;
            }
            foreach (TicketOp existing in Outbox)
            {
                if (existing.Id == id && existing.Op == op)
                {
                    return;
                }
            }
            Outbox.Add(new TicketOp { Op = op, Id = id, Created = Time.unscaledTime });
        }

        public static void Update()
        {
            if (Outbox.Count == 0)
            {
                return;
            }
            float now = Time.unscaledTime;
            for (int i = Outbox.Count - 1; i >= 0; i--)
            {
                TicketOp t = Outbox[i];
                if (t.Finished || !LinkClient.Active)
                {
                    Outbox.RemoveAt(i); // answered, or no link: the server refunds an uncommitted reservation when we disconnect
                    continue;
                }
                if (now - t.Created > GiveUpAfterSeconds)
                {
                    Outbox.RemoveAt(i);
                    AlicePlugin.Log.LogWarning($"[escrow] gave up delivering {t.Op} for ticket {t.Id} after {t.Tries} tries; the server settles an unanswered ticket by refunding the chests.");
                    continue;
                }
                if (t.NextTry > now)
                {
                    continue;
                }
                CraftTicketReq body = new CraftTicketReq { Id = t.Id };
                int attempt = t.Tries + 1;
                if (LinkClient.Request(t.Op, body.Write, (status, reply) => OnTicketReply(t, status, attempt)))
                {
                    t.Tries = attempt; // only attempts that were really sent count, not a moment of rate limiting
                    t.NextTry = now + TicketRetrySeconds; // unanswered by then: send another copy; an answer to any attempt settles it
                }
                else
                {
                    t.NextTry = now + 0.25f;
                }
            }
        }

        private static void OnTicketReply(TicketOp t, Status status, int attempt)
        {
            if (t.Finished)
            {
                return; // an earlier attempt was already answered
            }
            if (status == Status.Ok)
            {
                t.Finished = true;
                Outbox.Remove(t);
                return;
            }
            if (status == Status.NotFound)
            {
                t.Finished = true;
                Outbox.Remove(t);
                if (t.Op == Op.CraftCommit)
                {
                    if (attempt <= 1)
                    {
                        AlicePlugin.Log.LogWarning($"[escrow] the server did not know ticket {t.Id} when the commit arrived: it had already handed the reservation back, so at most that one reservation's materials were duplicated, none were lost.");
                    }
                    else
                    {
                        LinkClient.Verbose($"[escrow] ticket {t.Id}: an earlier copy of the commit had already landed; only its reply was lost.");
                    }
                }
                return;
            }
            // Anything else (busy, rate limited, a timeout): the next attempt is already scheduled.
        }

        /// <summary>The link is gone: undelivered tickets are the server's to settle (it refunds on disconnect).</summary>
        public static void OnLinkLost()
        {
            Outbox.Clear();
        }
    }
}
