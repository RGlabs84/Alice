using System;
using System.Collections.Generic;
using AliceLink;
using Alice.Link;
using Alice.Production;
using UnityEngine;

namespace Alice.Crafting
{
    /// <summary>
    /// Crafting and upgrading from chests, client end. ZERO ITEM LOSS and NO TOP-UP: the server takes the missing materials out of the
    /// chests when the craft starts and holds them in escrow; nothing is ever put in the bag. At the end of vanilla's craft timer the
    /// re-check counts bag + escrow, and when vanilla consumes, Escrow.BeforeConsume removes only the bag's share and Commits the rest.
    ///
    /// Every way out ends with each item in a chest or consumed for a finished craft:
    ///   - the craft is cancelled, the window closed, the reservation runs out, the bag no longer covers its share, the link drops,
    ///     anything throws, or vanilla stops before it consumes: the ticket is CANCELLED and the server refunds the chests;
    ///   - only a craft that really consumed the bag's share Commits, and only then are the escrowed items gone;
    ///   - Commit / Cancel are retried until answered. The one residue is a DUPLICATE (a craft finished and the connection died before
    ///     the Commit arrived, so the server refunded), never a loss.
    /// And nothing is free: with no ticket, vanilla's re-check inside DoCrafting counts the bag alone, so a craft that the chests were only
    /// "going to" cover simply does not happen.
    /// </summary>
    internal static class CraftSession
    {
        private enum Phase
        {
            None,
            Requesting,
            Held,
        }

        private sealed class OwnerImpl : ITicketOwner
        {
            public void Settle(Ticket ticket, bool consumed) => CraftSession.Settle(ticket, consumed);
        }

        private static readonly OwnerImpl Owner = new OwnerImpl();

        /// <summary>A backstop only: LinkClient gives up on a request after 6 s and the reply handler then ends the craft.</summary>
        private const float RequestPatienceSeconds = 10f;

        /// <summary>Slack between the end of vanilla's timer and the point Alice stops trusting the reservation.</summary>
        private const float FinishMarginSeconds = 1f;

        private static Phase _phase;
        private static int _generation;
        private static Ticket? _ticket;
        private static float _startedAt;
        private static bool _inDoCrafting;

        /// <summary>The reservation held for the craft in progress, once the server has granted it.</summary>
        public static Ticket? Active => _phase == Phase.Held && _ticket != null && !_ticket.Settled ? _ticket : null;

        /// <summary>True between the DoCrafting prefix and its finalizer: vanilla's own re-check is running and must see bag + escrow only.</summary>
        public static bool InDoCrafting => _inDoCrafting;

        private static bool Live() => LinkClient.Has(Feature.CraftFromChests) && AliceConfig.CraftFromChests.Value && !Escrow.Disabled;

        // ---- press: reserve ------------------------------------------------------------------------------------

        /// <summary>Postfix of InventoryGui.OnCraftPressed. Vanilla has just started the timer; if the bag lacks materials the chests cover, reserve them.</summary>
        public static void OnCraftPressed(InventoryGui gui)
        {
            if (_phase != Phase.None)
            {
                Abort("another craft was started");
            }
            if (!Live() || gui.m_craftTimer < 0f)
            {
                return; // off, or vanilla refused the craft (inventory full): nothing started
            }
            Player? player = Player.m_localPlayer;
            Recipe? recipe = gui.m_craftRecipe;
            if (player == null || recipe == null || recipe.m_requireOnlyOneIngredient || CraftMath.IsFree(player))
            {
                return;
            }

            CraftingStation? station = player.GetCurrentCraftingStation();
            int quality = CraftMath.Quality(gui.m_craftUpgradeItem);
            int multiplier = gui.m_multiCrafting ? gui.m_multiCraftAmount : 1;
            Piece.Requirement[] source = recipe.m_resources;
            int units = AaaCompat.BatchUnits(gui); // AAA_Crafting's amount box; 1 without it

            List<Need> lack = EscrowMath.Shortfall(EscrowMath.Times(CraftMath.RequiredNeeds(player, source, quality, multiplier), units), CraftMath.Bag(player));
            if (lack.Count == 0 || lack.Count > CraftNeed.MaxLines)
            {
                return; // the bag has everything: pure vanilla
            }
            if (!CraftMath.ChestsAppearToCover(lack, source, ChestStock.CenterFor(player, station)))
            {
                // The craft button was live because the chests appeared to cover the difference a moment ago, and they no longer do (the
                // figures are a fraction of a second old). Nothing is reserved. If vanilla itself cannot pay from the bag, its timer would run to
                // the end and then do nothing silently, so end it now and say why; if the bag can pay after all, stay out of it.
                if (!player.HaveRequirements(recipe, false, quality, multiplier))
                {
                    gui.m_craftTimer = -1f;
                    Toasts.Show("Not enough materials in your inventory or the nearby chests");
                }
                return;
            }

            if (units > 1 && !RoomForBatch(gui, player, recipe, station, multiplier, units))
            {
                // Every craft of a batch must be able to finish, or the reservation would be left part-used (see FinishBatch). Vanilla's own
                // per-craft check is "room for this one, bonus included", so ask for room for all of them, each with its largest bonus.
                gui.m_craftTimer = -1f;
                Toasts.Show($"Make room in your inventory for {units} of these first");
                return;
            }

            CraftPurpose purpose = gui.m_craftUpgradeItem != null ? CraftPurpose.Upgrade : CraftPurpose.Craft;
            int generation = ++_generation;
            _phase = Phase.Requesting;
            _ticket = null;
            _startedAt = Time.unscaledTime;
            if (!Escrow.Reserve(purpose, StationRef(station), lack, (reply, status) => OnReserveReply(generation, purpose, lack, source, quality, multiplier, units, reply, status)))
            {
                _phase = Phase.None; // nothing was sent, so nothing was taken
                gui.m_craftTimer = -1f;
                Toasts.Show("Wonderland: one moment, then try again");
            }
        }

        /// <summary>
        /// Room for a whole batch: each craft adds the recipe's amount (times the station multiplier) plus, on a skill station, up to the craft
        /// bonus per multiplier - DoCrafting's own arithmetic, at its largest. Conservative on purpose: materials leaving the bag free slots too.
        /// </summary>
        private static bool RoomForBatch(InventoryGui gui, Player player, Recipe recipe, CraftingStation? station, int multiplier, int units)
        {
            if (recipe.m_item == null)
            {
                return false;
            }
            int perCraft = recipe.m_amount * multiplier;
            if (station != null && station.m_craftingSkill != Skills.SkillType.None && recipe.m_item.m_itemData.m_shared.m_maxStackSize > 1)
            {
                perCraft += multiplier * gui.m_craftBonusAmount;
            }
            return player.GetInventory().CanAddItem(recipe.m_item.gameObject, perCraft * units);
        }

        private static void OnReserveReply(int generation, CraftPurpose purpose, List<Need> lack, Piece.Requirement[] source, int quality, int multiplier, int units, CraftReserveReply? reply, Status status)
        {
            if (generation != _generation || _phase != Phase.Requesting)
            {
                // The craft ended while the request was in flight. If the server took materials, give them back now.
                if (reply != null)
                {
                    Escrow.Cancel(reply.Id);
                }
                return;
            }
            if (reply == null)
            {
                Fail(Why(status));
                return;
            }
            _ticket = Escrow.MakeTicket(reply, purpose, lack, source, quality, multiplier, "", Owner);
            _ticket.Units = Math.Max(1, units);
            _ticket.Remaining = new Dictionary<string, int>(_ticket.Held);

            // A reservation is held for seconds (the server's AliceLinkEscrowSeconds). If this craft cannot finish inside what is left of it,
            // the server would hand the materials back before the timer ends and the player would wait for nothing: say so now.
            InventoryGui? gui = InventoryGui.instance;
            if (gui != null && gui.m_craftTimer >= 0f)
            {
                float remaining = CraftSeconds(gui, quality) - gui.m_craftTimer;
                float held = _ticket.Deadline - Time.unscaledTime;
                if (remaining + FinishMarginSeconds > held)
                {
                    Abort("the craft outlasts the reservation");
                    gui.m_craftTimer = -1f;
                    Toasts.Show($"This craft takes {remaining:0} s but the server holds chest materials for only {held:0} s");
                    return;
                }
            }
            _phase = Phase.Held; // the clamp lifts and the craft timer starts running
        }

        /// <summary>How long vanilla's progress bar will run for this craft: InventoryGui.UpdateRecipe's own formula, read off the same fields.</summary>
        private static float CraftSeconds(InventoryGui gui, int quality)
        {
            Player? player = Player.m_localPlayer;
            CraftingStation? station = player != null ? player.GetCurrentCraftingStation() : null;
            bool upgrader = station != null && station.m_upgrader;
            float seconds = upgrader ? gui.m_upgraderDuration + quality * gui.m_upgraderDurationPerLevel : (gui.m_multiCrafting ? gui.m_multiCraftDuration : gui.m_craftDuration);
            if (player != null && station != null && station.m_craftingSkill != Skills.SkillType.None)
            {
                seconds *= 1f - player.GetSkillFactor(station.m_craftingSkill) * gui.m_craftDurationSkillMaxDecrease;
            }
            return seconds;
        }

        /// <summary>Postfix of InventoryGui.UpdateRecipe: keep the craft timer at zero until the server has answered.</summary>
        public static void ClampTimer(InventoryGui gui)
        {
            if (_phase == Phase.Requesting && gui.m_craftTimer > 0f)
            {
                gui.m_craftTimer = 0f;
            }
        }

        // ---- timer end ---------------------------------------------------------------------------------------------

        /// <summary>
        /// Prefix of InventoryGui.DoCrafting. Returns false to skip vanilla's craft. While it runs, vanilla's own re-check counts bag + escrow
        /// (CraftPatches.CountPatch), and ConsumeResources is bent by Escrow.BeforeConsume.
        /// </summary>
        public static bool BeforeDoCrafting(InventoryGui gui, Player player)
        {
            _inDoCrafting = true;
            try
            {
                return Before(gui, player);
            }
            catch (Exception ex)
            {
                AlicePlugin.Instance.Report("DoCrafting prefix", ex);
                Abort("an error before the craft"); // refund; vanilla then counts the bag alone and does what it can
                return true;
            }
        }

        private static bool Before(InventoryGui gui, Player player)
        {
            if (!Live())
            {
                return true;
            }
            Recipe? recipe = gui.m_craftRecipe;
            if (recipe == null)
            {
                Abort("no recipe");
                return true;
            }
            if (_phase == Phase.Requesting)
            {
                // The clamp makes this impossible; if it happens the materials are not secured, so there is nothing to craft with.
                Abort("the craft timer ended before the server answered");
                Toasts.Show("Wonderland: the chests did not answer in time - nothing was used");
                return false;
            }
            Ticket? ticket = Active;
            if (ticket == null)
            {
                return true; // no escrow: vanilla's re-check counts the bag alone
            }

            int quality = CraftMath.Quality(gui.m_craftUpgradeItem);
            int multiplier = gui.m_multiCrafting ? gui.m_multiCraftAmount : 1;
            if (Time.unscaledTime > ticket.Deadline)
            {
                Abort("the reservation ran out");
                Toasts.Show("The chest reservation ran out - nothing was used");
                return false;
            }
            if (!ReferenceEquals(recipe.m_resources, ticket.Source) || quality != ticket.Quality || multiplier != ticket.Multiplier)
            {
                Abort("the recipe changed");
                return false;
            }
            List<Need> required = CraftMath.RequiredNeeds(player, ticket.Source, quality, multiplier);
            if (ticket.IsBatch)
            {
                // One craft of a batch: it needs bag + what the reservation still holds to cover ONE unit. If not, skip just this craft; the
                // batch is settled at the end of the frame (FinishBatch).
                ticket.BatchStarted = true;
                return EscrowMath.Covers(required, ticket.Remaining, CraftMath.Bag(player));
            }
            // The bag must still be able to give its share, or vanilla's consumption would take less than the recipe costs.
            if (!EscrowMath.BagShare(required, ticket.Held, CraftMath.Bag(player), out _))
            {
                Abort("the bag no longer covers its share");
                Toasts.Show("Your inventory changed - nothing was used");
                return false;
            }
            return true;
        }

        /// <summary>Finalizer of InventoryGui.DoCrafting: runs even if vanilla threw or the prefix skipped it. A ticket that was not consumed goes back.</summary>
        public static void AfterDoCrafting()
        {
            _inDoCrafting = false;
            if (_phase == Phase.Held && _ticket != null && !_ticket.Settled && !_ticket.IsBatch)
            {
                Abort("vanilla stopped before it consumed the materials");
            }
            // A batch ticket stays open across AAA's N crafts (same frame) and is settled by Update on the next frame (FinishBatch).
        }

        /// <summary>Called by Escrow.BeforeConsume.</summary>
        private static void Settle(Ticket ticket, bool consumed)
        {
            if (ticket.Settled)
            {
                return;
            }
            ticket.Settled = true;
            _inDoCrafting = false; // vanilla's re-check is over; what it does next (rebuilding the recipe list) should count the chests again
            if (consumed)
            {
                Escrow.Commit(ticket.Id);
                ProfileSaver.Request(); // the chests are final now; make the character final soon too (see ProfileSaver)
                Toasts.Show("From chests: " + CraftMath.Summarise(ticket.Held));
            }
            else
            {
                Escrow.Cancel(ticket.Id);
            }
            if (ReferenceEquals(_ticket, ticket))
            {
                _phase = Phase.None;
                _ticket = null;
                _generation++;
            }
        }

        // ---- per frame ------------------------------------------------------------------------------------------------

        public static void Update()
        {
            if (_phase == Phase.None)
            {
                return;
            }
            if (_phase == Phase.Held && _ticket != null && !_ticket.Settled && _ticket.IsBatch && _ticket.BatchStarted)
            {
                FinishBatch(_ticket);
                return;
            }
            InventoryGui? gui = InventoryGui.instance;
            float now = Time.unscaledTime;
            if (gui == null || gui.m_craftTimer < 0f)
            {
                Abort("the craft was cancelled"); // cancel button, window closed, walked away from the station
                return;
            }
            if (!LinkClient.Active)
            {
                OnLinkLost();
                gui.m_craftTimer = -1f;
                return;
            }
            if (_phase == Phase.Requesting && now - _startedAt > RequestPatienceSeconds)
            {
                Abort("the server did not answer");
                gui.m_craftTimer = -1f;
                Toasts.Show("Wonderland: the chests did not answer - nothing was used");
            }
            else if (_phase == Phase.Held && _ticket != null && now > _ticket.Deadline)
            {
                Abort("the reservation ran out");
                gui.m_craftTimer = -1f;
                Toasts.Show("The chest reservation ran out - nothing was used");
            }
        }

        /// <summary>
        /// The frame after a batch's crafts ran. Normally the reservation was used up by its crafts and committed already. If it was not (a craft the
        /// game refused despite the checks), the rest cannot be committed (that would destroy it) and Commit/Cancel act on the whole ticket, so it is
        /// CANCELLED: the chests get everything back, including what the finished crafts used - a duplicate, never a loss, the side this design
        /// always errs toward. Loudly, because RoomForBatch and the per-craft check exist to make it not happen.
        /// </summary>
        private static void FinishBatch(Ticket ticket)
        {
            if (EscrowMath.Exhausted(ticket.Remaining))
            {
                Settle(ticket, true);
                return;
            }
            bool usedAny = false;
            foreach (KeyValuePair<string, int> h in ticket.Held)
            {
                usedAny |= ticket.Remaining.TryGetValue(h.Key, out int left) && left < h.Value;
            }
            if (usedAny)
            {
                AlicePlugin.Log.LogWarning($"[escrow] ticket {ticket.Id}: a batch of {ticket.Units} ended with part of its reservation unused ({CraftMath.Summarise(ticket.Remaining)} left of {CraftMath.Summarise(ticket.Held)}); it was handed back whole, so what the finished crafts took from the chests was duplicated, nothing was lost.");
            }
            Settle(ticket, false);
        }

        /// <summary>Drops a session without a link. The server refunds an uncommitted reservation when the player disconnects.</summary>
        public static void OnLinkLost()
        {
            _phase = Phase.None;
            _ticket = null;
            _generation++;
            _inDoCrafting = false;
        }

        /// <summary>Gives back whatever is reserved and forgets the session. A reply still in flight is refunded when it arrives.</summary>
        internal static void Abort(string reason)
        {
            if (_phase != Phase.None)
            {
                LinkClient.Verbose("chest reservation dropped: " + reason);
            }
            if (_ticket != null && !_ticket.Settled)
            {
                _ticket.Settled = true;
                Escrow.Cancel(_ticket.Id);
            }
            _phase = Phase.None;
            _ticket = null;
            _generation++;
        }

        private static void Fail(string text)
        {
            _phase = Phase.None;
            _ticket = null;
            InventoryGui? gui = InventoryGui.instance;
            if (gui != null)
            {
                gui.m_craftTimer = -1f;
            }
            Toasts.Show(text);
        }

        private static string Why(Status status)
        {
            switch (status)
            {
                case Status.Insufficient:
                    return "Not enough of that in the nearby chests any more";
                case Status.Busy:
                    return "A chest is open - try again in a moment";
                case Status.OutOfRange:
                    return "The chests are too far from the crafting station";
                case Status.Denied:
                    return "Not allowed to use the chests here";
                case Status.Disabled:
                    return "This server has crafting from chests off";
                case Status.RateLimited:
                    return "Slow down a moment";
                case LinkClient.TimedOut:
                    return "Wonderland did not answer - nothing was used";
                default:
                    return "Crafting from chests failed (" + status + ") - nothing was used";
            }
        }

        private static ZdoRef StationRef(CraftingStation? station)
        {
            if (station == null)
            {
                return default;
            }
            return StationHover.IdOf(station.GetComponentInParent<ZNetView>()) ?? default;
        }
    }
}
