using System.Collections.Generic;
using AliceLink;
using Alice.Containers;
using Alice.Link;
using UnityEngine;

namespace Alice.Crafting
{
    /// <summary>
    /// What the chests around the player appear to hold, for the crafting window to show and for Alice to decide
    /// what to ask the server for. ADVISORY ONLY: the server takes the materials out of the chests and is the
    /// authority on whether it can. A wrong guess here costs a polite "not enough in the chests" and nothing else -
    /// no item ever moves because of a number in this class.
    ///
    /// The eligibility rules mirror the contract (Protocol/LinkProtocol.cs, above enum Op) so the two sides agree:
    /// player-built containers the server lists in its size table, that the player may open, that nobody has open,
    /// and only stackable materials (max stack above 1) of quality 1 with no crafter, no custom data and no cheat
    /// mark, at the game's world level or higher. A rule missing here would promise materials the server then refuses.
    /// </summary>
    internal static class ChestStock
    {
        private const float RefreshSeconds = 0.75f;
        private const float MovedRefreshMetres = 2f;
        private const float DefaultCraftRange = 20f;

        private static readonly Dictionary<string, int> Totals = new Dictionary<string, int>();
        private static float _refreshedAt = -999f;
        private static Vector3 _center;

        public static float Range => LinkClient.Params.GetF32(ParamKey.CraftRange, DefaultCraftRange);

        public static void Clear()
        {
            Totals.Clear();
            _refreshedAt = -999f;
        }

        /// <summary>The player's own position, or the crafting station's when the recipe has one - where the server also centres its search.</summary>
        public static Vector3 CenterFor(Player player, CraftingStation? station)
        {
            return station != null ? station.transform.position : player.transform.position;
        }

        /// <summary>How many of this item (by shared-name token) the chests near <paramref name="center"/> appear to hold.</summary>
        public static int Count(string sharedName, Vector3 center)
        {
            Refresh(center);
            return Totals.TryGetValue(sharedName, out int n) ? n : 0;
        }

        private static void Refresh(Vector3 center)
        {
            float now = Time.unscaledTime;
            if (now - _refreshedAt < RefreshSeconds && (center - _center).sqrMagnitude < MovedRefreshMetres * MovedRefreshMetres)
            {
                return;
            }
            _refreshedAt = now;
            _center = center;
            Totals.Clear();

            if (Game.instance == null)
            {
                return;
            }
            float range = Range;
            long playerId = Game.instance.GetPlayerProfile().GetPlayerID();
            foreach (Container container in Object.FindObjectsByType<Container>(FindObjectsSortMode.None))
            {
                if (!Usable(container, center, range, playerId))
                {
                    continue;
                }
                Inventory? inventory = container.GetInventory();
                if (inventory == null)
                {
                    continue;
                }
                foreach (ItemDrop.ItemData item in inventory.GetAllItems())
                {
                    if (!Eligible(item))
                    {
                        continue;
                    }
                    string name = item.m_shared.m_name;
                    Totals.TryGetValue(name, out int have);
                    Totals[name] = have + item.m_stack;
                }
            }
        }

        /// <summary>A stack the server will take (its CompanionCrafting.Eligible): stackable material, quality 1, made by nobody, carrying no custom
        /// data, and not from a lower world level than this game's. Crafted arrows or mead in a chest are not materials. Cheated stacks are COUNTED
        /// (0.13.2): whether the server takes them is its setting (Wonderland 1.12.2+ AliceLinkCraftCheated); a server that refuses answers the
        /// reservation with Insufficient, and nothing moves. ADVISORY like everything in this class.</summary>
        internal static bool Eligible(ItemDrop.ItemData item)
        {
            return item.m_shared != null
                && item.m_shared.m_maxStackSize > 1
                && item.m_quality == 1
                && item.m_crafterID == 0L
                && item.m_worldLevel >= Game.m_worldLevel
                && (item.m_customData == null || item.m_customData.Count == 0)
                && item.m_stack > 0;
        }

        internal static bool Usable(Container container, Vector3 center, float range, long playerId)
        {
            if (container == null || !ContainerSpecs.IsListed(container))
            {
                return false; // not a player-built container the server knows (dungeon chests, tombstones, ...)
            }
            if (container.m_rootObjectOverride != null || container.m_wagon != null)
            {
                return false; // ship holds and carts are left to the vanilla flow for now
            }
            if ((container.transform.position - center).sqrMagnitude > range * range)
            {
                return false;
            }
            if (container.IsInUse())
            {
                return false;
            }
            ZNetView? nview = container.GetComponent<ZNetView>();
            ZDO? zdo = nview != null ? nview.GetZDO() : null;
            if (zdo == null || zdo.GetInt(ZDOVars.s_inUse) == 1)
            {
                return false; // somebody (maybe a server engine's player) has it open: its contents are in flux
            }
            if (!container.CheckAccess(playerId))
            {
                return false;
            }
            if (container.m_checkGuardStone && !PrivateArea.CheckAccess(container.transform.position, 0f, flash: false))
            {
                return false;
            }
            return true;
        }
    }
}
