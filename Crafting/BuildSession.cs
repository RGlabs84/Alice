using System;
using System.Collections.Generic;
using AliceLink;
using Alice.Link;
using UnityEngine;

namespace Alice.Crafting
{
    /// <summary>
    /// Building from chests, client end. ZERO ITEM LOSS and NO TOP-UP: nothing is ever put in the bag.
    ///
    /// Placing a piece is instant in vanilla - the click checks the materials, places the piece and consumes them in one frame - so a server
    /// round trip cannot sit inside it. Instead, while a piece is selected and the bag lacks some of its materials that nearby chests hold,
    /// this keeps the server holding exactly ONE placement's missing materials in escrow (the "current" ticket) and a second one behind it
    /// (the "next" ticket, sized for the bag after the current placement has taken its share). The click then needs no network: vanilla's
    /// check is told bag + escrow is enough (CraftPatches.BuildCountPatch), the piece is placed, and when vanilla consumes, Escrow.BeforeConsume
    /// takes only the bag's share and Commits the current ticket; the next one is promoted and a new one reserved. Nothing was
    /// moved into the bag at any point; the chests simply hold a placement or two less while the hammer is out.
    ///
    /// A ticket is returned (Cancel -> the server refunds) when the piece changes, the hammer is put away for more than a few seconds, the bag
    /// can no longer pay its share, the link drops, or the ticket is about to expire - in that last case a replacement is reserved FIRST, so
    /// there is no gap. A placement that is refused (no room, wrong ground) consumes nothing and Commits nothing. Anything unexpected falls
    /// back to Cancel, never to Commit.
    /// </summary>
    internal static class BuildSession
    {
        private sealed class OwnerImpl : ITicketOwner
        {
            public void Settle(Ticket ticket, bool consumed) => BuildSession.Settle(ticket, consumed);
        }

        private sealed class Slot
        {
            public Ticket? Ticket;
            public bool Requesting;
            public float RetryAt;

            /// <summary>Identifies the request that may still change this slot. A reply carrying an older token belongs to a request that was
            /// released or replaced while it was in flight: it may not touch the slot, only give its ticket back.</summary>
            public int Token;
        }

        private static readonly OwnerImpl Owner = new OwnerImpl();

        private const float PlanIntervalSeconds = 0.2f;

        /// <summary>Renew this long before a ticket runs out - or a third of its lifetime if the server holds tickets for less than 45 s.</summary>
        private const float RenewMarginSeconds = 15f;

        private const float GraceSeconds = 5f;

        /// <summary>When a request could not even be sent (no link slot, rate limit). A refusal that WAS sent waits by RetryPolicy.</summary>
        private const float RetryAfterFailureSeconds = 1.5f;

        /// <summary>A piece must stay selected this long before anything is reserved for it, so scrolling through the hammer menu costs the server nothing.</summary>
        private const float SelectionSettleSeconds = 0.5f;

        private static readonly Slot _current = new Slot();
        private static readonly Slot _next = new Slot();
        private static readonly Slot _renewal = new Slot();

        private static string _key = "";
        private static float _keySince;
        private static int _generation;
        private static float _lastPlan;
        private static float _idleSince = -1f;

        /// <summary>The ticket the next placement will use, once the server has granted it.</summary>
        public static Ticket? Current => _current.Ticket != null && !_current.Ticket.Settled ? _current.Ticket : null;

        private static bool Live() => LinkClient.Has(Feature.BuildFromChests) && AliceConfig.BuildFromChests.Value && !Escrow.Disabled;

        private static bool HasAnything() => _current.Ticket != null || _next.Ticket != null || _renewal.Ticket != null || _current.Requesting || _next.Requesting || _renewal.Requesting;

        /// <summary>
        /// How much of an item the hammer's reservations hold right now, over all of them (the current placement, the one behind it and a
        /// replacement in waiting). For DRAWING only - the build panel's numbers and the build menu's icons: these materials left the chests for
        /// the piece in hand and return when another piece is picked, so a menu that counted the chests alone would show less than is there.
        /// </summary>
        public static int HeldTotal(string item)
        {
            return HeldIn(_current, item) + HeldIn(_next, item) + HeldIn(_renewal, item);
        }

        private static int HeldIn(Slot slot, string item)
        {
            Ticket? ticket = slot.Ticket;
            return ticket != null && !ticket.Settled && ticket.Held.TryGetValue(item, out int n) && n > 0 ? n : 0;
        }

        /// <summary>
        /// Vanilla's conditions for a piece that have nothing to do with materials (Player.HaveRequirements(Piece, CanBuild): the crafting station
        /// in range, the DLC). Alice supplies materials and nothing else, so both of her answers below require these to hold.
        /// </summary>
        private static bool VanillaAllows(Player player, Piece piece)
        {
            if (piece.m_craftingStation != null
                && CraftingStation.HaveBuildStationInRange(piece.m_craftingStation.m_name, player.transform.position) == null
                && !ZoneSystem.instance.GetGlobalKey(GlobalKeys.NoWorkbench))
            {
                return false;
            }
            return piece.m_dlc.Length == 0 || DLCMan.instance.IsDLCInstalled(piece.m_dlc);
        }

        // ---- the menu: what is drawn as buildable -----------------------------------------------------------------

        /// <summary>
        /// For the build menu's icons ONLY (BuildMenuPatches / BuildListPatches open the scope this is asked in): true when the bag plus the
        /// nearby chests would pay for the piece and vanilla's other conditions hold. No reservation is needed or made - a menu shows dozens of
        /// pieces and only the one in hand is ever reserved for - so this must never answer the click: see TryCover.
        /// </summary>
        public static bool MenuShows(Player player, Piece piece)
        {
            return VanillaAllows(player, piece) && CraftMath.ChestsWouldCoverPiece(player, piece);
        }

        // ---- the click: vanilla's check ---------------------------------------------------------------------------

        /// <summary>
        /// Postfix of Player.HaveRequirements(Piece, CanBuild), reached only when vanilla said no. True only when the current ticket plus the bag
        /// cover the piece EXACTLY and vanilla's non-material conditions (the crafting station, the DLC) still hold: the postfix supplies materials, nothing else.
        /// "Exactly" means two things at once: bag + escrow cover every row vanilla's check counts, AND the consumption that follows (Escrow.BeforeConsume)
        /// will accept this very ticket - it applies BagShare to the rows vanilla actually consumes. The click must never be allowed on a ticket the
        /// consumption would then refuse, because by then the piece is already placed and would cost only what the bag holds.
        /// </summary>
        public static bool TryCover(Player player, Piece piece)
        {
            Ticket? ticket = Current;
            if (ticket == null || Time.unscaledTime > ticket.Deadline || piece.gameObject.name != ticket.Key || !ReferenceEquals(piece.m_resources, ticket.Source))
            {
                return false;
            }
            if (!VanillaAllows(player, piece))
            {
                return false;
            }
            Func<string, int> bag = CraftMath.Bag(player);
            return EscrowMath.Covers(CraftMath.PieceNeeds(piece), ticket.Held, bag)
                && EscrowMath.BagShare(CraftMath.RequiredNeeds(player, ticket.Source, ticket.Quality, ticket.Multiplier), ticket.Held, bag, out _);
        }

        // ---- keeping the escrow one placement ahead -------------------------------------------------------------------

        public static void Update()
        {
            if (!Live())
            {
                if (HasAnything())
                {
                    ReleaseAll("building from chests is off");
                }
                return;
            }
            float now = Time.unscaledTime;
            if (now - _lastPlan < PlanIntervalSeconds)
            {
                return;
            }
            _lastPlan = now;

            Player? player = Player.m_localPlayer;
            Piece? piece = player != null && player.InPlaceMode() ? player.GetSelectedPiece() : null;
            if (player == null || piece == null || piece.m_resources == null || CraftMath.BuildIsFree(player, piece))
            {
                Idle(now);
                return;
            }
            string key = piece.gameObject.name;
            if (key != _key)
            {
                ReleaseAll("another piece was selected");
                _key = key;
                _keySince = now;
            }
            if (now - _keySince < SelectionSettleSeconds)
            {
                return; // a piece scrolled past in the menu is not a piece being built with
            }

            List<Need> required = CraftMath.PieceNeeds(piece);
            Func<string, int> bag = CraftMath.Bag(player);
            List<Need> lack = EscrowMath.Shortfall(required, bag);
            if (required.Count == 0 || lack.Count == 0 || lack.Count > CraftNeed.MaxLines)
            {
                Idle(now); // the bag pays for it alone: nothing to hold
                return;
            }
            _idleSince = -1f;
            Plan(now, piece, key, required, lack, bag, player.transform.position);
        }

        private static void Plan(float now, Piece piece, string key, List<Need> required, List<Need> lack, Func<string, int> bag, Vector3 center)
        {
            // A replacement reserved ahead of an expiry has arrived: it takes over, and the old ticket goes back.
            if (_renewal.Ticket != null)
            {
                Drop(_current);
                _current.Ticket = _renewal.Ticket;
                _renewal.Ticket = null;
            }

            Ticket? current = Current;
            if (current != null && (now > current.Deadline || !EscrowMath.Covers(required, current.Held, bag)))
            {
                Drop(_current); // expired, or the bag shrank so it no longer pays its share: give it back
                current = null;
            }
            if (_next.Ticket != null && (_next.Ticket.Settled || now > _next.Ticket.Deadline))
            {
                Drop(_next);
            }

            // The advisory chest figures gate only NEW reservations: tickets already held have taken their items out of the chests.
            if (current == null)
            {
                if (!_current.Requesting && now >= _current.RetryAt && CraftMath.ChestsAppearToCover(lack, piece.m_resources, center))
                {
                    Request(_current, lack, piece, key);
                }
                return;
            }

            float margin = Math.Min(RenewMarginSeconds, current.Lifetime / 3f);
            if (current.Deadline - now < margin && !_renewal.Requesting && now >= _renewal.RetryAt && CraftMath.ChestsAppearToCover(lack, piece.m_resources, center))
            {
                Request(_renewal, lack, piece, key); // reserve the replacement first: no gap
            }
            if (_next.Ticket == null && !_next.Requesting && now >= _next.RetryAt)
            {
                List<Need> nextLack = EscrowMath.NextShortfall(required, current.Held, bag);
                if (nextLack.Count > 0 && nextLack.Count <= CraftNeed.MaxLines && CraftMath.ChestsAppearToCover(nextLack, piece.m_resources, center))
                {
                    Request(_next, nextLack, piece, key);
                }
            }
        }

        private static void Request(Slot slot, List<Need> needs, Piece piece, string key)
        {
            slot.Requesting = true;
            int token = ++slot.Token;
            int generation = _generation;
            Piece.Requirement[] source = piece.m_resources;
            bool sent = Escrow.Reserve(CraftPurpose.Build, default, needs, (reply, status) =>
            {
                if (token != slot.Token)
                {
                    // The slot was released and asked again while this request was in flight: a newer request owns it. This reply may not touch
                    // the slot (it would clear the newer request's in-flight mark and let a duplicate through) - it only gives its ticket back.
                    if (reply != null)
                    {
                        Escrow.Cancel(reply.Id);
                    }
                    return;
                }
                slot.Requesting = false;
                if (reply == null)
                {
                    // A refusal that cannot change in a moment (not allowed, too far, switched off) is not re-asked every second and a half.
                    slot.RetryAt = Time.unscaledTime + RetryPolicy.AfterFailure(status);
                    return;
                }
                if (generation != _generation || key != _key || !Live() || (slot.Ticket != null && !slot.Ticket.Settled))
                {
                    Escrow.Cancel(reply.Id); // no longer wanted by the time it arrived (or the slot is already filled: never overwrite a live ticket)
                    return;
                }
                slot.Ticket = Escrow.MakeTicket(reply, CraftPurpose.Build, needs, source, 0, 1, key, Owner);
            });
            if (!sent)
            {
                slot.Requesting = false;
                slot.RetryAt = Time.unscaledTime + RetryAfterFailureSeconds;
            }
        }

        // ---- the consumption happened (or was called off) ----------------------------------------------------------------

        /// <summary>Called by Escrow.BeforeConsume. A ticket whose bag share was really consumed is committed; any other outcome goes back.</summary>
        private static void Settle(Ticket ticket, bool consumed)
        {
            if (ticket.Settled)
            {
                return;
            }
            ticket.Settled = true;
            if (consumed)
            {
                Escrow.Commit(ticket.Id);
            }
            else
            {
                Escrow.Cancel(ticket.Id);
            }
            if (ReferenceEquals(_current.Ticket, ticket))
            {
                _current.Ticket = _next.Ticket; // promote the one held behind it
                _next.Ticket = null;
            }
            else if (ReferenceEquals(_next.Ticket, ticket))
            {
                _next.Ticket = null;
            }
            else if (ReferenceEquals(_renewal.Ticket, ticket))
            {
                _renewal.Ticket = null;
            }
            _lastPlan = 0f; // re-plan at once: a replacement for the one just used
        }

        // ---- letting go -----------------------------------------------------------------------------------------------

        private static void Drop(Slot slot)
        {
            Ticket? ticket = slot.Ticket;
            slot.Ticket = null;
            if (ticket != null && !ticket.Settled)
            {
                ticket.Settled = true;
                Escrow.Cancel(ticket.Id);
            }
        }

        private static void Idle(float now)
        {
            if (!HasAnything())
            {
                return;
            }
            if (_idleSince < 0f)
            {
                _idleSince = now;
            }
            if (now - _idleSince > GraceSeconds)
            {
                ReleaseAll("no longer building with this piece");
            }
        }

        /// <summary>Gives every ticket back and forgets every request in flight (a reply that still arrives is refunded by its stale token).</summary>
        internal static void ReleaseAll(string reason)
        {
            if (HasAnything())
            {
                LinkClient.Verbose("build reservations returned: " + reason);
            }
            Drop(_current);
            Drop(_next);
            Drop(_renewal);
            _current.Requesting = _next.Requesting = _renewal.Requesting = false;
            _current.RetryAt = _next.RetryAt = _renewal.RetryAt = 0f;
            _current.Token++;
            _next.Token++;
            _renewal.Token++;
            _generation++;
            _idleSince = -1f;
            _key = "";
        }

        /// <summary>The link is gone: the server refunds uncommitted tickets when the player disconnects.</summary>
        public static void OnLinkLost()
        {
            _current.Ticket = _next.Ticket = _renewal.Ticket = null;
            _current.Requesting = _next.Requesting = _renewal.Requesting = false;
            _current.Token++;
            _next.Token++;
            _renewal.Token++;
            _generation++;
            _idleSince = -1f;
            _key = "";
        }
    }
}
