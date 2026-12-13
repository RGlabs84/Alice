using System;
using System.Collections.Generic;
using AliceLink;
using Alice.Crafting;
using Alice.Link;
using HarmonyLib;
using UnityEngine;

namespace Alice.Production
{
    /// <summary>
    /// Shift+E on a smelter's ore or fuel slot, a kiln, a windmill, a spinning wheel, a refinery or a fire: fill it to the top in one
    /// press, from the bag first and then from the player-built chests around the player (the owner, 2026-12-03).
    ///
    /// How a unit gets there: the game's own RPC_AddOre / RPC_AddFuel to the station's owner - exactly what pressing E does - but in the
    /// opposite order to vanilla (which takes the item out of the bag and then sends the RPC, so an RPC that is dropped loses the item):
    /// Alice sends first, watches the station's own data until the units show up, and only then takes the bag's share out of the bag and
    /// commits the chest reservation (FillMath.Settle). The chest units come from the same server escrow as crafting from chests, so they
    /// are out of the chests and held by the server until the commit, and handed back if the commit never comes.
    ///
    /// Nothing on the wire is new: a CraftReserve with no station (centred on the player) and the CraftCommit / CraftCancel that follow.
    /// Without a Wonderland link Shift+E stays vanilla (one unit), like everything else Alice does.
    /// </summary>
    internal static class StationFill
    {
        /// <summary>How long Alice waits for another player's game to report the units. Our own station reports at once.</summary>
        private const float ConfirmSeconds = 5f;

        /// <summary>Smelter.UpdateSmelter stamps the station every 1 s, Fireplace.UpdateFireplace every 2 s, both only on the owner's game.</summary>
        private const double SmelterStampMaxAge = 4.0;
        private const double FireStampMaxAge = 6.0;

        internal static bool Patched;

        private enum Slot
        {
            Ore,
            SmelterFuel,
            FireFuel,
        }

        private sealed class Target
        {
            public ZNetView NView = null!;
            public Smelter? Smelter;
            public Fireplace? Fire;
            public Slot Slot;
            public string Name = "";
        }

        private sealed class Job
        {
            public Target Target = null!;
            public FillMath.Plan Plan = null!;
            public Dictionary<string, string> PrefabOf = new Dictionary<string, string>();
            public uint Ticket;
            public float TicketDeadline;
            public string Note = "";
            public bool Sent;
            public List<Need> ChestsSent = new List<Need>();
            public List<Need> BagSent = new List<Need>();
            public int SentChests;
            public int SentBag;
            public float Before;
            public float SentAt;
        }

        private static Job? _job;

        // ---- the key ---------------------------------------------------------------------------------------------------

        /// <summary>From the Player.Interact prefix. True = Alice handles this press and vanilla's one-unit add must not run.</summary>
        public static bool Intercepts(Player player, GameObject go, bool hold, bool alt)
        {
            if (!alt || go == null || player != Player.m_localPlayer || !AliceConfig.FillOnShiftUse.Value || !LinkClient.Active)
            {
                return false;
            }
            if (player.InAttack() || player.InDodge())
            {
                return false; // vanilla ignores the press too
            }
            Target? target = Resolve(go);
            if (target == null)
            {
                return false;
            }
            if (!hold)
            {
                Start(player, target);
            }
            return true; // holding Shift+E would otherwise add one unit every 0.2 s on top of the fill
        }

        private static Target? Resolve(GameObject go)
        {
            Interactable? interactable = go.GetComponentInParent<Interactable>();
            if (interactable is Switch sw)
            {
                Smelter? smelter = sw.GetComponentInParent<Smelter>();
                if (smelter == null || smelter.m_nview == null)
                {
                    return null;
                }
                Target t = new Target { NView = smelter.m_nview, Smelter = smelter, Name = Localization.instance.Localize(smelter.m_name) };
                if (sw == smelter.m_addOreSwitch && smelter.m_maxOre > 0 && smelter.m_conversion.Count > 0)
                {
                    t.Slot = Slot.Ore;
                    return t;
                }
                if (sw == smelter.m_addWoodSwitch && smelter.m_fuelItem != null && smelter.m_maxFuel > 0)
                {
                    t.Slot = Slot.SmelterFuel;
                    return t;
                }
                return null; // the "empty" switch, or a slot this station does not have
            }
            if (interactable is Fireplace fire)
            {
                if (fire.m_infiniteFuel || !fire.m_canRefill || fire.m_fuelItem == null || fire.m_nview == null)
                {
                    return null;
                }
                return new Target { NView = fire.m_nview, Fire = fire, Slot = Slot.FireFuel, Name = Localization.instance.Localize(fire.m_name) };
            }
            return null;
        }

        // ---- planning ----------------------------------------------------------------------------------------------------

        private static void Start(Player player, Target target)
        {
            if (_job != null)
            {
                Toast(AliceText.L("alice_fill_busy", target.Name));
                return;
            }
            if (!target.NView.IsValid())
            {
                return;
            }
            if (!target.NView.HasOwner())
            {
                target.NView.ClaimOwnership(); // what vanilla's fire does on E: a station nobody owns would drop every unit
            }
            if (!Reachable(target))
            {
                Toast(AliceText.L("alice_fill_handing_over", target.Name));
                return;
            }
            int room = Room(target);
            if (room <= 0)
            {
                Toast(AliceText.L("alice_fill_already_full", target.Name));
                return;
            }

            Dictionary<string, string> prefabOf = new Dictionary<string, string>();
            List<string> accepted = Accepted(target, prefabOf, out List<string> queued);
            List<string> order = FillMath.Order(queued, accepted);
            Inventory inventory = player.GetInventory();
            bool chests = AliceConfig.FillFromChests.Value && LinkClient.Has(Feature.CraftFromChests) && !Escrow.Disabled;
            Vector3 centre = player.transform.position; // a reservation without a station is centred on the player, here as on the server
            FillMath.Plan plan = FillMath.Make(room, order, item => inventory.CountItems(item), item => chests ? ChestStock.Count(item, centre) : 0);
            if (plan.Total == 0)
            {
                Toast(AliceText.L(chests ? "alice_fill_none_anywhere" : "alice_fill_none_bag", target.Name, Names(order)));
                return;
            }

            Job job = new Job { Target = target, Plan = plan, PrefabOf = prefabOf };
            _job = job;
            LinkClient.Verbose($"[fill] {target.Name} {target.Slot}: room {room}, bag {plan.Bag}, chests {plan.Chests}.");
            if (plan.Chests == 0)
            {
                Send(job);
                return;
            }
            bool asked = Escrow.Reserve(CraftPurpose.Craft, default(ZdoRef), new List<Need>(plan.FromChests), (reply, status) => OnReserved(job, reply, status));
            if (!asked)
            {
                job.Note = AliceText.L("alice_fill_chests_wait");
                job.Plan.FromChests.Clear();
                Send(job);
            }
        }

        /// <summary>The station's accepted items (shared-name tokens), and what it is working through right now.</summary>
        private static List<string> Accepted(Target target, Dictionary<string, string> prefabOf, out List<string> queued)
        {
            List<string> accepted = new List<string>();
            queued = new List<string>();
            if (target.Slot == Slot.Ore && target.Smelter != null)
            {
                Dictionary<string, string> tokenOfPrefab = new Dictionary<string, string>();
                foreach (Smelter.ItemConversion conversion in target.Smelter.m_conversion)
                {
                    if (conversion == null || conversion.m_from == null || conversion.m_from.m_itemData?.m_shared == null)
                    {
                        continue;
                    }
                    string token = conversion.m_from.m_itemData.m_shared.m_name;
                    string prefab = conversion.m_from.gameObject.name;
                    if (!prefabOf.ContainsKey(token))
                    {
                        prefabOf[token] = prefab;
                        accepted.Add(token);
                    }
                    tokenOfPrefab[prefab] = token;
                }
                ZDO zdo = target.NView.GetZDO();
                int count = Math.Min(zdo.GetInt(ZDOVars.s_queued), FillMath.MaxUnits);
                for (int i = 0; i < count; i++)
                {
                    if (tokenOfPrefab.TryGetValue(zdo.GetString("item" + i), out string token))
                    {
                        queued.Add(token);
                    }
                }
                return accepted;
            }
            ItemDrop? fuel = target.Smelter != null ? target.Smelter.m_fuelItem : target.Fire?.m_fuelItem;
            if (fuel != null && fuel.m_itemData?.m_shared != null)
            {
                accepted.Add(fuel.m_itemData.m_shared.m_name);
                prefabOf[fuel.m_itemData.m_shared.m_name] = fuel.gameObject.name;
            }
            return accepted;
        }

        private static void OnReserved(Job job, CraftReserveReply? reply, Status status)
        {
            if (_job != job || job.Sent)
            {
                if (reply != null)
                {
                    Escrow.Cancel(reply.Id); // the fill was abandoned while the server was reserving: hand it straight back
                }
                return;
            }
            if (status == Status.Ok && reply != null)
            {
                job.Ticket = reply.Id;
                job.TicketDeadline = Time.unscaledTime + Math.Max(1f, reply.ExpiresSeconds - Escrow.ExpiryMarginSeconds);
            }
            else
            {
                job.Note = ChestWhy(status);
                job.Plan.FromChests.Clear();
            }
            Send(job);
        }

        // ---- sending -----------------------------------------------------------------------------------------------------

        private static void Send(Job job)
        {
            Target target = job.Target;
            Player? player = Player.m_localPlayer;
            if (player == null || !target.NView.IsValid() || !Reachable(target))
            {
                Finish(job, AliceText.L("alice_fill_unreachable", target.Name));
                return;
            }

            bool chests = FillMath.Fit(job.Plan, Room(target), out List<Need> bagToSend);
            if (!chests && job.Ticket != 0)
            {
                Escrow.Cancel(job.Ticket); // the station filled up meanwhile: the reserved units go back to their chests
                job.Ticket = 0;
            }

            job.Before = Reading(target);
            // Chest units first: Settle relies on it (a fill that stops part-way has delivered the chest units before any bag unit).
            if (chests)
            {
                foreach (Need need in job.Plan.FromChests)
                {
                    string prefab = job.PrefabOf.TryGetValue(need.Item, out string p) ? p : "";
                    for (int i = 0; i < need.Amount; i++)
                    {
                        Rpc(target, prefab, cheated: false);
                    }
                    job.SentChests += need.Amount;
                }
                job.ChestsSent = new List<Need>(job.Plan.FromChests);
            }
            Inventory inventory = player.GetInventory();
            foreach (Need need in bagToSend)
            {
                string prefab = job.PrefabOf.TryGetValue(need.Item, out string p) ? p : "";
                List<bool> cheated = CheatMarks(inventory, need.Item, need.Amount);
                for (int i = 0; i < need.Amount; i++)
                {
                    Rpc(target, prefab, i < cheated.Count && cheated[i]);
                }
                job.SentBag += need.Amount;
            }
            job.BagSent = bagToSend;
            job.SentAt = Time.unscaledTime;
            job.Sent = true;
            LinkClient.Verbose($"[fill] {target.Name}: sent {job.SentChests} from chests and {job.SentBag} from the bag (owner here: {target.NView.IsOwner()}).");
            Check(job); // our own station has already applied them (a routed RPC to ourselves runs at once)
        }

        private static void Rpc(Target target, string prefab, bool cheated)
        {
            if (target.Slot == Slot.Ore)
            {
                target.NView.InvokeRPC("RPC_AddOre", prefab, cheated);
            }
            else
            {
                target.NView.InvokeRPC("RPC_AddFuel");
            }
        }

        /// <summary>The cheat mark of each of the first <paramref name="units"/> units, in the order Inventory.RemoveItem(name, n) takes them - what vanilla's E would pass.</summary>
        private static List<bool> CheatMarks(Inventory inventory, string item, int units)
        {
            List<bool> marks = new List<bool>(units);
            foreach (ItemDrop.ItemData stack in inventory.GetAllItems())
            {
                if (marks.Count >= units)
                {
                    break;
                }
                if (stack.m_shared.m_name != item || stack.m_worldLevel < Game.m_worldLevel)
                {
                    continue;
                }
                for (int i = 0; i < stack.m_stack && marks.Count < units; i++)
                {
                    marks.Add(stack.m_cheated);
                }
            }
            return marks;
        }

        // ---- confirming and paying ---------------------------------------------------------------------------------------

        public static void Update()
        {
            Job? job = _job;
            if (job == null || !job.Sent)
            {
                return;
            }
            Check(job);
        }

        private static void Check(Job job)
        {
            Target target = job.Target;
            int sent = job.SentChests + job.SentBag;
            if (sent == 0)
            {
                Finish(job, job.Note.Length > 0 ? AliceText.L("alice_fill_nothing_because", target.Name, job.Note) : AliceText.L("alice_fill_already_full", target.Name));
                return;
            }
            bool valid = target.NView != null && target.NView.IsValid();
            int landed = valid ? Landed(job) : 0;
            bool waiting = landed < sent && valid && LinkClient.Active && Time.unscaledTime - job.SentAt < ConfirmSeconds;
            if (waiting)
            {
                return;
            }

            FillMath.Settle(job.SentChests, job.SentBag, landed, out bool allChestUnitsArrived, out int removeFromBag);
            bool commit = false;
            if (job.Ticket != 0)
            {
                if (allChestUnitsArrived && Time.unscaledTime < job.TicketDeadline)
                {
                    Escrow.Commit(job.Ticket);
                    commit = true;
                }
                else
                {
                    Escrow.Cancel(job.Ticket); // not all of them arrived (or too late): the server hands the reservation back
                }
                job.Ticket = 0;
            }
            // No ticket left (the link ended): the server hands the reservation back on disconnect, so the chests paid nothing.
            int removed = RemoveFromBag(job.BagSent, removeFromBag);

            int fromChests = commit ? job.SentChests : 0;
            List<(string, int)> items = new List<(string, int)>();
            AddNames(items, commit ? job.ChestsSent : new List<Need>());
            AddNames(items, FillMath.FirstUnits(job.BagSent, removed));
            string text = FillMath.Added(target.Name, items, removed, fromChests, valid && Room(target) == 0);
            if (landed < sent)
            {
                AlicePlugin.Log.LogInfo($"[fill] {target.Name}: {Math.Max(0, landed)} of {sent} units showed up in time; paid for {fromChests + removed} (chests {(commit ? "committed" : "handed back")}, {removed} from the bag).");
                text += landed <= 0
                    ? " " + AliceText.L("alice_fill_not_taken")
                    : " " + AliceText.L("alice_fill_partial", landed, sent);
            }
            else if (job.Note.Length > 0)
            {
                text += " (" + job.Note + ")";
            }
            Finish(job, text);
        }

        private static int Landed(Job job)
        {
            float now = Reading(job.Target);
            return job.Target.Slot == Slot.Ore ? FillMath.LandedOre((int)job.Before, (int)now) : FillMath.LandedFuel(job.Before, now);
        }

        /// <summary>Takes the first <paramref name="units"/> sent bag units out of the bag, in the order they were sent. Returns how many it could take.</summary>
        private static int RemoveFromBag(List<Need> sent, int units)
        {
            Player? player = Player.m_localPlayer;
            if (units <= 0 || player == null)
            {
                return 0;
            }
            Inventory inventory = player.GetInventory();
            int removed = 0;
            foreach (Need need in FillMath.FirstUnits(sent, units))
            {
                int have = inventory.CountItems(need.Item);
                int n = Math.Min(have, need.Amount);
                if (n > 0)
                {
                    inventory.RemoveItem(need.Item, n);
                    removed += n;
                }
                if (n < need.Amount)
                {
                    AlicePlugin.Log.LogInfo($"[fill] {need.Amount - n} {need.Item} had left the bag before the station confirmed them; they stay wherever they went.");
                }
            }
            return removed;
        }

        private static void AddNames(List<(string, int)> into, List<Need> needs)
        {
            foreach (Need need in needs)
            {
                string name = Localization.instance.Localize(need.Item);
                int at = into.FindIndex(e => e.Item1 == name);
                if (at >= 0)
                {
                    into[at] = (name, into[at].Item2 + need.Amount);
                }
                else
                {
                    into.Add((name, need.Amount));
                }
            }
        }

        private static void Finish(Job job, string text)
        {
            if (job.Ticket != 0)
            {
                Escrow.Cancel(job.Ticket);
                job.Ticket = 0;
            }
            if (_job == job)
            {
                _job = null;
            }
            Toast(text);
        }

        /// <summary>The link ended: a reservation is the server's to hand back (it does on disconnect). What the bag sent is settled on the next frame as usual.</summary>
        public static void OnLinkLost()
        {
            Job? job = _job;
            if (job == null)
            {
                return;
            }
            job.Ticket = 0;
            if (!job.Sent)
            {
                _job = null;
            }
        }

        // ---- the station's own data ------------------------------------------------------------------------------------

        private static int Room(Target target)
        {
            ZDO zdo = target.NView.GetZDO();
            switch (target.Slot)
            {
                case Slot.Ore:
                    return FillMath.OreRoom(zdo.GetInt(ZDOVars.s_queued), target.Smelter!.m_maxOre);
                case Slot.SmelterFuel:
                    return FillMath.SmelterFuelRoom(zdo.GetFloat(ZDOVars.s_fuel), target.Smelter!.m_maxFuel);
                default:
                    return FillMath.FireplaceFuelRoom(zdo.GetFloat(ZDOVars.s_fuel), target.Fire!.m_maxFuel);
            }
        }

        private static float Reading(Target target)
        {
            ZDO zdo = target.NView.GetZDO();
            return target.Slot == Slot.Ore ? zdo.GetInt(ZDOVars.s_queued) : zdo.GetFloat(ZDOVars.s_fuel);
        }

        /// <summary>Our own station, or one whose owner's game is ticking it right now (and will therefore take what is sent).</summary>
        private static bool Reachable(Target target)
        {
            if (target.NView.IsOwner())
            {
                return true;
            }
            if (!target.NView.HasOwner() || ZNet.instance == null)
            {
                return false;
            }
            ZDO zdo = target.NView.GetZDO();
            bool fire = target.Fire != null;
            long stamp = zdo.GetLong(fire ? ZDOVars.s_lastTime : ZDOVars.s_startTime, 0L);
            return FillMath.OwnerTicking(stamp, ZNet.instance.GetTime().Ticks, fire ? FireStampMaxAge : SmelterStampMaxAge);
        }

        private static string Names(List<string> tokens)
        {
            List<string> names = new List<string>();
            foreach (string token in tokens)
            {
                names.Add(Localization.instance.Localize(token));
                if (names.Count == 3)
                {
                    break;
                }
            }
            return names.Count == 0 ? AliceText.L("alice_fill_fuel") : string.Join(" / ", names);
        }

        private static string ChestWhy(Status status)
        {
            switch (status)
            {
                case Status.Insufficient:
                    return AliceText.L("alice_fill_insufficient");
                case Status.Busy:
                    return AliceText.L("alice_fill_busy_chest");
                case Status.Disabled:
                    return AliceText.L("alice_fill_disabled");
                case Status.RateLimited:
                    return AliceText.L("alice_fill_slow");
                default:
                    return AliceText.L("alice_fill_no_answer");
            }
        }

        private static void Toast(string text) => Toasts.Show(text);
    }

    /// <summary>Shift+E reaches a station through Player.Interact(go, hold, alt); Alice takes the press only when StationFill says it is a fill.</summary>
    internal static class StationFillPatches
    {
        [HarmonyPatch(typeof(Player), nameof(Player.Interact), new[] { typeof(GameObject), typeof(bool), typeof(bool) })]
        internal static class PlayerInteract
        {
            [HarmonyPrefix]
            private static bool Prefix(Player __instance, GameObject go, bool hold, bool alt)
            {
                try
                {
                    return !StationFill.Intercepts(__instance, go, hold, alt);
                }
                catch (Exception ex)
                {
                    AlicePlugin.Instance.Report("fill", ex);
                    return true;
                }
            }
        }
    }
}
