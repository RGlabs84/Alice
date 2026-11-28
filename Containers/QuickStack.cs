using System;
using System.Collections.Generic;
using AliceLink;
using Alice.Crafting;
using Alice.Link;
using Alice.Production;
using HarmonyLib;
using UnityEngine;

namespace Alice.Containers
{
    /// <summary>
    /// The quick-stack key (default "."): every bag item that a nearby chest already holds goes into that chest.
    ///
    /// THE ONE PLACE ALICE MOVES ITEMS (the owner, 2026-11-28: "yes, for this key only"). It does so by running the game's OWN
    /// "place stacks" code, Inventory.StackAll, and only on a chest this client owns at that moment - exactly what the chest
    /// window's Place Stacks button does after Container.RPC_RequestStack hands the chest over. Nothing here writes an item
    /// count, creates or removes an ItemData: vanilla's AddItem/RemoveItem pair does, and a stack that does not fully fit
    /// stays in the bag with what is left (vanilla's own partial-add path).
    ///
    /// Getting the chest: vanilla's Container.StackAll() asks the chest's owner, who answers and hands it over. A chest owned
    /// by the dedicated server never answers (the server has no live Container), so after EscalateAfterSeconds with no answer
    /// Alice asks Wonderland to hand it over (the same OpenContainer request the reliable-open fix uses) and then stacks.
    ///
    /// What never moves: equipped gear (vanilla's own rule), the hotbar row (SkipHotbar, via the same IsItemEquiped trick
    /// QoLoLoL uses to protect its slots during StackAll), and anything in QoLoLoL ExtendedInventory's food / mead / arrow /
    /// custom slots (QoLoLoL's own StackAll patch). Chests: player-built containers the server lists, that the player may
    /// open and nobody has open - the same rule as ChestStock. Ship holds and carts are left alone, as for crafting.
    /// </summary>
    internal static class QuickStack
    {
        private const float EscalateAfterSeconds = 0.6f;
        private const float OwnerWaitSeconds = 3f;
        private const float StepGiveUpSeconds = 8f;
        private const float DefaultOpenRange = 8f;
        private const int MaxChestsPerPress = 24;

        private enum Phase
        {
            Start,        // nothing sent yet
            AskedOwner,   // vanilla RPC_RequestStack sent to the chest's owner
            AskedServer,  // OpenContainer sent to Wonderland
            WaitOwner,    // granted; waiting for the ownership to land here
            Done,
        }

        private sealed class Step
        {
            public Container Container = null!;
            public ZNetView NView = null!;
            public Phase Phase;
            public float Since;
            public bool RetriedVanilla;
        }

        /// <summary>True only while Inventory.StackAll runs for Alice: the hotbar filter keys off it.</summary>
        internal static bool Running;

        private static readonly List<Step> Queue = new List<Step>();
        private static Step? _current;
        private static float _startedAt;
        private static int _moved;
        private static int _chests;

        internal static bool Busy => _current != null || Queue.Count > 0;

        public static void Clear()
        {
            Queue.Clear();
            _current = null;
            Running = false;
        }

        public static void Update()
        {
            if (Busy)
            {
                Advance();
                return;
            }
            if (!AliceConfig.QuickStackEnabled.Value || !Hotkeys.IsDownExact(AliceConfig.QuickStackKey.Value) || !CanTakeKey())
            {
                return;
            }
            Begin();
        }

        /// <summary>Not while typing (chat, console, a sign), in the menu or on the big map. The inventory may be open.</summary>
        private static bool CanTakeKey()
        {
            Player? player = Player.m_localPlayer;
            if (player == null || player.IsDead() || Game.instance == null)
            {
                return false;
            }
            if ((Chat.instance != null && Chat.instance.HasFocus()) || global::Console.IsVisible() || TextInput.IsVisible() || Menu.IsVisible() || Minimap.IsOpen() || StoreGui.IsVisible())
            {
                return false;
            }
            return !Production.ProductionPanel.IsOpen && !ChestSettings.IsOpen && !Reporting.ConsentWindow.IsOpen;
        }

        private static void Begin()
        {
            Player player = Player.m_localPlayer;
            Inventory bag = player.GetInventory();
            HashSet<string> movable = new HashSet<string>();
            foreach (ItemDrop.ItemData item in bag.GetAllItems())
            {
                if (WouldMove(player, item))
                {
                    movable.Add(item.m_shared.m_name);
                }
            }
            if (movable.Count == 0)
            {
                StationControls.Toast("Nothing in your bag to stack");
                return;
            }

            float range = Mathf.Min(AliceConfig.QuickStackRange.Value, LinkClient.Params.GetF32(ParamKey.OpenRange, DefaultOpenRange));
            long playerId = Game.instance.GetPlayerProfile().GetPlayerID();
            Vector3 here = player.transform.position;
            List<(float, Container, ZNetView)> found = new List<(float, Container, ZNetView)>();
            foreach (Container container in UnityEngine.Object.FindObjectsByType<Container>(FindObjectsSortMode.None))
            {
                if (!ChestStock.Usable(container, here, range, playerId))
                {
                    continue;
                }
                ZNetView? nview = container.GetComponent<ZNetView>();
                Inventory? inventory = container.GetInventory();
                if (nview == null || !nview.IsValid() || inventory == null || !HoldsAny(inventory, movable))
                {
                    continue;
                }
                found.Add(((container.transform.position - here).sqrMagnitude, container, nview));
            }
            if (found.Count == 0)
            {
                StationControls.Toast("No nearby chest holds anything from your bag");
                return;
            }
            found.Sort((a, b) => a.Item1.CompareTo(b.Item1));
            for (int i = 0; i < found.Count && i < MaxChestsPerPress; i++)
            {
                Queue.Add(new Step { Container = found[i].Item2, NView = found[i].Item3, Phase = Phase.Start });
            }
            _moved = 0;
            _chests = 0;
            _startedAt = Time.unscaledTime;
            LinkClient.Verbose($"quick stack: {Queue.Count} chest(s) within {range:0.#} m hold something from the bag");
        }

        /// <summary>The items vanilla's StackAll may take, with Alice's hotbar rule on top (QoLoLoL's slots are filtered by QoLoLoL itself).</summary>
        private static bool WouldMove(Player player, ItemDrop.ItemData item)
        {
            if (item == null || item.m_shared == null || player.IsItemEquiped(item))
            {
                return false;
            }
            if (AliceConfig.QuickStackSkipHotbar.Value && item.m_gridPos.y == 0)
            {
                return false;
            }
            return item.m_gridPos.y < 100; // QoLoLoL ExtendedInventory keeps its slots at rows 100-102
        }

        private static bool HoldsAny(Inventory inventory, HashSet<string> names)
        {
            foreach (ItemDrop.ItemData item in inventory.GetAllItems())
            {
                if (item.m_shared != null && names.Contains(item.m_shared.m_name))
                {
                    return true;
                }
            }
            return false;
        }

        private static void Advance()
        {
            if (_current == null)
            {
                if (Queue.Count == 0)
                {
                    return;
                }
                _current = Queue[0];
                Queue.RemoveAt(0);
                _current.Since = Time.unscaledTime;
            }
            Step s = _current;
            float now = Time.unscaledTime;
            if (s.Container == null || s.NView == null || !s.NView.IsValid() || Player.m_localPlayer == null || now - s.Since > StepGiveUpSeconds)
            {
                Finish(s);
                return;
            }
            switch (s.Phase)
            {
                case Phase.Start:
                    if (s.NView.IsOwner())
                    {
                        StackInto(s); // already ours: no one to ask
                        return;
                    }
                    s.Phase = Phase.AskedOwner;
                    s.Since = now;
                    s.Container.StackAll(); // vanilla: RPC_RequestStack to the owner, answered by RPC_StackResponse (ResponsePatch)
                    return;

                case Phase.AskedOwner:
                    if (s.NView.IsOwner())
                    {
                        StackInto(s); // vanilla handed a server-owned chest to us in the meantime, or the answer is on its way
                        return;
                    }
                    if (now - s.Since >= EscalateAfterSeconds)
                    {
                        AskServer(s);
                    }
                    return;

                case Phase.AskedServer:
                    return; // the reply callback moves it on

                case Phase.WaitOwner:
                    if (s.NView.IsOwner())
                    {
                        StackInto(s);
                    }
                    else if (now - s.Since > OwnerWaitSeconds)
                    {
                        LinkClient.Verbose("quick stack: the chest was granted but its ownership never arrived; skipping it");
                        Finish(s);
                    }
                    return;
            }
        }

        private static void AskServer(Step s)
        {
            Player player = Player.m_localPlayer;
            float range = LinkClient.Params.GetF32(ParamKey.OpenRange, DefaultOpenRange);
            ZdoRef? id = StationHover.IdOf(s.NView);
            if (!LinkClient.Has(Feature.ReliableOpen) || id == null || Vector3.Distance(player.transform.position, s.Container.transform.position) > range)
            {
                Finish(s);
                return;
            }
            s.Phase = Phase.AskedServer;
            s.Since = Time.unscaledTime;
            OpenContainerReq request = new OpenContainerReq { Id = id.Value };
            bool sent = LinkClient.Request(Op.OpenContainer, request.Write, (status, body) =>
            {
                if (_current != s)
                {
                    return; // this step already ended (timeout or link loss)
                }
                if (status == Status.Ok)
                {
                    s.Phase = Phase.WaitOwner; // the server handed the chest to us
                    s.Since = Time.unscaledTime;
                }
                else if (status == Status.Stale && !s.RetriedVanilla)
                {
                    s.RetriedVanilla = true; // its owner can serve it after all: ask the owner once more
                    s.Phase = Phase.AskedOwner;
                    s.Since = Time.unscaledTime;
                    s.Container.StackAll();
                }
                else
                {
                    Finish(s);
                }
            });
            if (!sent)
            {
                Finish(s);
            }
        }

        /// <summary>vanilla's RPC_StackResponse for a chest Alice asked about: granted -> stack once the ownership is here; refused -> skip it.</summary>
        internal static bool OnResponse(Container container, bool granted)
        {
            Step? s = _current;
            if (s == null || s.Container != container || s.Phase != Phase.AskedOwner)
            {
                return false; // not ours: let vanilla handle it (somebody pressed Place Stacks)
            }
            if (!granted)
            {
                Finish(s);
                return true;
            }
            if (s.NView.IsOwner())
            {
                StackInto(s);
            }
            else
            {
                s.Phase = Phase.WaitOwner;
                s.Since = Time.unscaledTime;
            }
            return true;
        }

        /// <summary>The move itself: vanilla's Inventory.StackAll, on a chest this client owns, with the hotbar filter on.</summary>
        private static void StackInto(Step s)
        {
            Player? player = Player.m_localPlayer;
            Inventory? inventory = s.Container.GetInventory();
            if (player != null && inventory != null && s.NView.IsOwner() && !s.Container.IsInUse())
            {
                int n;
                Running = true;
                try
                {
                    n = inventory.StackAll(player.GetInventory(), message: false);
                }
                finally
                {
                    Running = false;
                }
                if (n > 0)
                {
                    _moved += n;
                    _chests++;
                    if (InventoryGui.instance != null)
                    {
                        InventoryGui.instance.m_moveItemEffects.Create(s.Container.transform.position, Quaternion.identity);
                    }
                }
            }
            Finish(s);
        }

        private static void Finish(Step s)
        {
            s.Phase = Phase.Done;
            if (_current == s)
            {
                _current = null;
            }
            if (_current == null && Queue.Count == 0)
            {
                StationControls.Toast(_moved > 0
                    ? $"Stacked {_moved} item{(_moved == 1 ? "" : "s")} into {_chests} chest{(_chests == 1 ? "" : "s")}"
                    : "Nothing could be stacked (the chests are full or in use)");
                LinkClient.Verbose($"quick stack done in {Time.unscaledTime - _startedAt:0.0} s: {_moved} item(s) into {_chests} chest(s)");
            }
        }
    }

    internal static class QuickStackPatches
    {
        /// <summary>Answers to Alice's own stack requests are handled by QuickStack; everyone else's go to vanilla untouched.</summary>
        [HarmonyPatch(typeof(Container), "RPC_StackResponse")]
        internal static class ResponsePatch
        {
            [HarmonyPrefix]
            private static bool Prefix(Container __instance, bool granted)
            {
                try
                {
                    return !QuickStack.OnResponse(__instance, granted);
                }
                catch (Exception ex)
                {
                    AlicePlugin.Instance.Report("quick stack response", ex);
                    return true;
                }
            }
        }

        /// <summary>While Alice's StackAll runs, the hotbar row counts as "equipped", which is the one thing vanilla's StackAll leaves in the bag.</summary>
        [HarmonyPatch(typeof(Humanoid), nameof(Humanoid.IsItemEquiped))]
        internal static class HotbarPatch
        {
            [HarmonyPostfix]
            private static void Postfix(Humanoid __instance, ItemDrop.ItemData item, ref bool __result)
            {
                if (__result || !QuickStack.Running || item == null || __instance != Player.m_localPlayer)
                {
                    return;
                }
                if (AliceConfig.QuickStackSkipHotbar.Value && item.m_gridPos.y == 0)
                {
                    __result = true;
                }
            }
        }
    }
}
