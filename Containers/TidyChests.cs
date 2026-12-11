using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using AliceLink;
using Alice.Link;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace Alice.Containers
{
    /// <summary>
    /// Grown chests without the hole in the middle. The game puts materials in the BOTTOM row first and a server without Alice parks a stack there to
    /// make vanilla games draw the extra rows, so a 12-row chest shows tools on top, emptiness, and a stray stack at the end. Here a grown chest fills
    /// from the top, and empty rows are closed when it is opened. Positions only: no stack is created, merged, split or resized.
    /// </summary>
    internal static class TidyChests
    {
        private static readonly ConditionalWeakTable<Inventory, Container> Owners = new ConditionalWeakTable<Inventory, Container>();

        private static bool On => LinkClient.Has(Feature.ContainerRows) && AliceConfig.TidyChests.Value;

        internal static void Remember(Container container)
        {
            Inventory inventory = container.GetInventory();
            if (inventory != null && !Owners.TryGetValue(inventory, out _))
            {
                Owners.Add(inventory, container);
            }
        }

        internal static bool IsGrown(Inventory inventory) =>
            On && Owners.TryGetValue(inventory, out Container container) && container != null && ContainerSpecs.IsListed(container);

        /// <summary>The chest has just opened for this player. Only its owner may write it, and the save goes through the game's own Changed -> Container.Save.</summary>
        internal static void CloseGaps(Container container)
        {
            if (!On || container == null || !container.IsOwner() || !ContainerSpecs.IsListed(container))
            {
                return;
            }
            Inventory inventory = container.GetInventory();
            List<ItemDrop.ItemData> items = inventory.GetAllItems();
            Dictionary<int, int>? map = RowMath.CloseGaps(items.Select(i => i.m_gridPos.y));
            if (map == null)
            {
                return;
            }
            foreach (ItemDrop.ItemData item in items)
            {
                item.m_gridPos = new Vector2i(item.m_gridPos.x, map[item.m_gridPos.y]);
            }
            inventory.Changed(false, false);
        }
    }

    internal static class TidyChestPatches
    {
        [HarmonyPatch(typeof(Container), "Awake")]
        internal static class AwakePatch
        {
            private static void Postfix(Container __instance) => TidyChests.Remember(__instance);
        }

        [HarmonyPatch(typeof(Inventory), "TopFirst")]
        internal static class TopFirstPatch
        {
            private static void Postfix(Inventory __instance, ref bool __result)
            {
                if (!__result && TidyChests.IsGrown(__instance))
                {
                    __result = true;
                }
            }
        }

        [HarmonyPatch(typeof(InventoryGui), "Show")]
        internal static class ShowPatch
        {
            private static void Postfix(Container container) => AlicePlugin.Instance.Guard("tidy chest", () => TidyChests.CloseGaps(container));
        }
    }

    /// <summary>
    /// The chest window grows downward to show as many rows as the screen has room for; the rest scrolls as before. The layout is put back when the
    /// chest closes. Another mod that sizes the window itself (Corewood Fortified's large storage) is left in charge: the window is only touched while
    /// it has the size the game gave it, and let go the moment somebody else changes it.
    /// </summary>
    internal static class ChestWindow
    {
        private struct Saved
        {
            public RectTransform Rect;
            public Vector2 Min;
            public Vector2 Max;
        }

        /// <summary>Kept free under the window: other mods hang a button there (Recycle N Reclaim) and draw a frame around it (VikingOS). Seen on screen 2026-12-11: 20 was too little.</summary>
        private const float Margin = 64f;
        private static readonly Vector3[] Corners = new Vector3[4];
        private static readonly List<Saved> Layout = new List<Saved>();
        private static InventoryGui? _gui;
        private static Vector2 _gameMin, _gameMax, _setMin;
        private static int _rows;
        private static float _room, _extra;

        internal static bool Stretched => Layout.Count > 0;

        internal static void Tick(InventoryGui gui)
        {
            if (!ReferenceEquals(gui, _gui))
            {
                _gui = gui; // a new session has a new window
                Layout.Clear();
                _gameMin = gui.m_container.offsetMin;
                _gameMax = gui.m_container.offsetMax;
            }
            Container open = gui.m_currentContainer;
            if (open == null || !gui.m_container.gameObject.activeSelf || !LinkClient.Has(Feature.ContainerRows) || !AliceConfig.TallChestWindow.Value)
            {
                Restore();
                return;
            }
            int rows = open.GetInventory().GetHeight();
            if (Stretched)
            {
                if (gui.m_container.offsetMin != _setMin)
                {
                    Layout.Clear(); // somebody else resized it: theirs now
                    return;
                }
                // The window slides in when it opens, and a bag may grow above it: the room is measured every frame, not once.
                if (rows == _rows && Mathf.Abs(RoomBelow(gui.m_container) + _extra - _room) < 1f)
                {
                    return;
                }
                Restore();
            }
            if (gui.m_container.offsetMin != _gameMin || gui.m_container.offsetMax != _gameMax)
            {
                return;
            }
            _rows = rows;
            Stretch(gui, rows);
        }

        private static void Stretch(InventoryGui gui, int rows)
        {
            RectTransform panel = gui.m_container;
            RectTransform grid = (RectTransform)gui.m_containerGrid.transform;
            Scrollbar? bar = gui.m_containerGrid.m_scrollbar;
            float room = RoomBelow(panel);
            float extra = RowMath.Extra(rows, gui.m_containerGrid.m_elementSpace, grid.rect.height, room);
            if (extra <= 0f)
            {
                return;
            }
            float gridTop = Edge(panel, grid, 1);
            List<RectTransform> children = panel.Cast<Transform>().OfType<RectTransform>().ToList();
            List<bool> below = children.Select(c => (Edge(panel, c, 1) + Edge(panel, c, 0)) / 2f > gridTop).ToList();
            foreach (RectTransform r in children)
            {
                Layout.Add(new Saved { Rect = r, Min = r.offsetMin, Max = r.offsetMax });
            }
            Layout.Add(new Saved { Rect = panel, Min = panel.offsetMin, Max = panel.offsetMax });

            panel.offsetMin += Vector2.down * extra;
            for (int i = 0; i < children.Count; i++)
            {
                RectTransform r = children[i];
                bool grows = r == grid || (bar != null && r == bar.transform);
                if (!grows && !Mathf.Approximately(r.anchorMin.y, r.anchorMax.y))
                {
                    continue; // a background: it follows the panel by itself
                }
                float top = grows || !below[i] ? 0f : extra;
                float bottom = grows || below[i] ? extra : 0f;
                r.offsetMax += Vector2.up * ((1f - r.anchorMax.y) * extra - top);
                r.offsetMin += Vector2.up * ((1f - r.anchorMin.y) * extra - bottom);
            }
            _setMin = panel.offsetMin;
            _room = room;
            _extra = extra;
            gui.m_containerGrid.ResetView();
        }

        internal static void Restore()
        {
            foreach (Saved s in Layout)
            {
                if (s.Rect != null)
                {
                    s.Rect.offsetMin = s.Min;
                    s.Rect.offsetMax = s.Max;
                }
            }
            Layout.Clear();
        }

        /// <summary>Distance from the panel's top down to a child's top (1) or bottom (0) edge.</summary>
        private static float Edge(RectTransform panel, RectTransform child, int corner)
        {
            child.GetWorldCorners(Corners);
            return panel.rect.yMax - panel.InverseTransformPoint(Corners[corner]).y;
        }

        private static float RoomBelow(RectTransform panel)
        {
            Canvas canvas = panel.GetComponentInParent<Canvas>();
            if (canvas == null || panel.lossyScale.y <= 0f)
            {
                return 0f;
            }
            panel.GetWorldCorners(Corners);
            float bottom = Corners[0].y;
            ((RectTransform)canvas.rootCanvas.transform).GetWorldCorners(Corners);
            return (bottom - Corners[0].y) / panel.lossyScale.y - Margin;
        }
    }

    internal static class ChestWindowPatches
    {
        [HarmonyPatch(typeof(InventoryGui), "UpdateContainer")]
        internal static class UpdatePatch
        {
            [HarmonyPriority(Priority.Last)]
            private static void Postfix(InventoryGui __instance) => AlicePlugin.Instance.Guard("chest window", () => ChestWindow.Tick(__instance));
        }

        [HarmonyPatch(typeof(InventoryGui), "Hide")]
        internal static class HidePatch
        {
            private static void Postfix() => ChestWindow.Restore();
        }
    }

    /// <summary>
    /// Extra rows in the player's own bag, set by the server. The game has this built in (Player.SetInventorySize, the "invrows" key saved with the
    /// character, which traders raise too), so everything after the one call is the game's own: saving, dying, the gravestone.
    /// </summary>
    internal static class BagRows
    {
        private const string VikingOs = "wubarrk.VikingOS";
        private static float _next;
        private static bool _told;

        internal static void Update()
        {
            if (Time.unscaledTime < _next || !LinkClient.Has(Feature.BagRows))
            {
                return;
            }
            _next = Time.unscaledTime + 1f;
            Player me = Player.m_localPlayer;
            if (me == null || me.IsDead() || me.IsTeleporting() || InventoryGui.instance == null || InventoryGui.IsVisible())
            {
                return;
            }
            me.TryGetUniqueKeyValue(Player.InventoryRowsKey, out string stored);
            int target = BagMath.Target(stored, LinkClient.Params.GetU16(ParamKey.BagRows, 0));
            if (target > 0)
            {
                // A bag taller than its stored count belongs to a mod that adds rows of its own. Setting the size would cut those off and the game would DROP
                // what is in them. VikingOS is the exception: it keeps its gear rows below the bag and moves them itself when the size is set.
                int have = int.TryParse(stored, out int n) ? n : BagMath.Vanilla;
                if (me.GetInventory().GetHeight() > have && !BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey(VikingOs))
                {
                    if (!_told)
                    {
                        _told = true;
                        AlicePlugin.Log.LogInfo($"The server gives everyone at least {target} bag rows, but another mod already sizes this bag: left alone.");
                    }
                    return;
                }
                me.SetInventorySize(target);
                AlicePlugin.Log.LogInfo($"The server gives everyone at least {target} bag rows: yours went from {stored} to {target}.");
            }
        }
    }
}
