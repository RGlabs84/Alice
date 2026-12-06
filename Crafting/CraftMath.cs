using System;
using System.Collections.Generic;
using UnityEngine;

namespace Alice.Crafting
{
    /// <summary>The bits of vanilla's requirement handling that crafting and building share exactly, read off the game's own objects.</summary>
    internal static class CraftMath
    {
        /// <summary>Vanilla's row filter (Player.HaveRequirementItems / ConsumeResources): which requirement rows this station uses.</summary>
        public static bool Applies(CraftingStation? station, Piece.Requirement req)
        {
            if (req.m_resItem == null)
            {
                return false;
            }
            if (station != null && station.m_upgrader != req.m_upgraderResource)
            {
                return false;
            }
            return station != null || !req.m_upgraderResource;
        }

        public static string NameOf(Piece.Requirement req) => req.m_resItem.m_itemData.m_shared.m_name;

        /// <summary>What the bag holds of an item, by shared-name token - the figure vanilla's piece check (CanBuild) uses.</summary>
        public static Func<string, int> Bag(Player player)
        {
            Inventory inventory = player.GetInventory();
            return name => inventory.CountItems(name);
        }

        public static int Quality(ItemDrop.ItemData? upgradeItem) => upgradeItem == null ? 1 : upgradeItem.m_quality + 1;

        /// <summary>
        /// The requirement as vanilla's CONSUMPTION sees it: rows this station uses, amount scaled by quality and multiplier.
        /// (Crafting's check and ConsumeResources use this view; building's check uses PieceNeeds, which is the same in every ordinary case.)
        /// </summary>
        public static List<Need> RequiredNeeds(Player player, Piece.Requirement[] requirements, int quality, int multiplier)
        {
            CraftingStation? station = player.GetCurrentCraftingStation();
            List<Need> needs = new List<Need>();
            foreach (Piece.Requirement req in requirements)
            {
                if (!Applies(station, req))
                {
                    continue;
                }
                int amount = req.GetAmount(quality) * multiplier;
                if (amount > 0)
                {
                    needs.Add(new Need(NameOf(req), amount));
                }
            }
            return needs;
        }

        /// <summary>The requirement as vanilla's building CHECK sees it: every row with an item and an amount (Player.HaveRequirements, CanBuild).</summary>
        public static List<Need> PieceNeeds(Piece piece)
        {
            List<Need> needs = new List<Need>();
            foreach (Piece.Requirement req in piece.m_resources)
            {
                if (req.m_resItem != null && req.m_amount > 0)
                {
                    needs.Add(new Need(NameOf(req), req.m_amount));
                }
            }
            return needs;
        }

        /// <summary>Shared data of each material in a requirement set, by name - to know which are stackable (the only kind the server takes).</summary>
        public static Dictionary<string, ItemDrop.ItemData.SharedData> SharedByName(Piece.Requirement[] requirements)
        {
            Dictionary<string, ItemDrop.ItemData.SharedData> map = new Dictionary<string, ItemDrop.ItemData.SharedData>();
            foreach (Piece.Requirement req in requirements)
            {
                if (req.m_resItem != null)
                {
                    map[NameOf(req)] = req.m_resItem.m_itemData.m_shared;
                }
            }
            return map;
        }

        /// <summary>True when every missing material is a stackable one the nearby chests appear to hold enough of. Advisory: the server decides.</summary>
        public static bool ChestsAppearToCover(List<Need> lack, Piece.Requirement[] requirements, Vector3 center)
        {
            Dictionary<string, ItemDrop.ItemData.SharedData> shared = SharedByName(requirements);
            foreach (Need need in lack)
            {
                if (!shared.TryGetValue(need.Item, out ItemDrop.ItemData.SharedData data) || data.m_maxStackSize <= 1)
                {
                    return false;
                }
                if (ChestStock.Count(need.Item, center) < need.Amount)
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>Whether a material in this requirement set stacks (max stack above 1): the only kind the server takes from a chest.</summary>
        public static bool Stackable(Piece.Requirement[] requirements, string sharedName)
        {
            bool found = false;
            foreach (Piece.Requirement req in requirements)
            {
                if (req.m_resItem == null || NameOf(req) != sharedName)
                {
                    continue;
                }
                if (req.m_resItem.m_itemData.m_shared.m_maxStackSize <= 1)
                {
                    return false;
                }
                found = true;
            }
            return found;
        }

        /// <summary>
        /// For the craft button's availability and the recipe list, once vanilla has said the bag alone is not enough: true when the chests appear
        /// to hold exactly what is missing (MenuMath.Shows). ADVISORY: no item moves because of this answer - the server's reservation at press
        /// time is the authority.
        /// </summary>
        public static bool ChestsMakeUpTheDifference(Player player, Recipe recipe, int quality, int amount)
        {
            if (recipe.m_requireOnlyOneIngredient)
            {
                return false; // OnlyOne recipes stay vanilla: their requirement logic throws when nothing matches
            }
            Piece.Requirement[] rows = recipe.m_resources;
            Vector3 center = ChestStock.CenterFor(player, player.GetCurrentCraftingStation());
            return MenuMath.Shows(RequiredNeeds(player, rows, quality, amount), Bag(player), name => ChestStock.Count(name, center), name => Stackable(rows, name), AliceLink.CraftNeed.MaxLines);
        }

        /// <summary>
        /// For the build menu's icons, once vanilla has said the bag alone is not enough: true when the bag plus the chests near the player would
        /// pay for one placement. What the hammer's own reservations already hold counts as "in the chests" here (BuildSession.HeldTotal): it left
        /// the chests for the piece in hand and goes back the moment another piece is picked. ADVISORY and for drawing only: a placement itself
        /// needs a granted reservation (BuildSession.TryCover).
        /// </summary>
        public static bool ChestsWouldCoverPiece(Player player, Piece piece)
        {
            Piece.Requirement[] rows = piece.m_resources;
            if (rows == null)
            {
                return false;
            }
            Vector3 center = player.transform.position;
            return MenuMath.Shows(PieceNeeds(piece), Bag(player), name => ChestStock.Count(name, center) + BuildSession.HeldTotal(name), name => Stackable(rows, name), AliceLink.CraftNeed.MaxLines);
        }

        /// <summary>Cheat or world-modifier crafting that needs no materials at all: Alice has nothing to add.</summary>
        public static bool IsFree(Player player)
        {
            return player.NoCostCheat() || (ZoneSystem.instance != null && ZoneSystem.instance.GetGlobalKey(GlobalKeys.NoCraftCost));
        }

        /// <summary>Building that needs no materials: the cheat, or the world's free-build key for this piece.</summary>
        public static bool BuildIsFree(Player player, Piece piece)
        {
            return player.m_noPlacementCost || (ZoneSystem.instance != null && ZoneSystem.instance.GetGlobalKey(piece.FreeBuildKey()));
        }

        public static string Summarise(Dictionary<string, int> held)
        {
            List<string> parts = new List<string>();
            foreach (KeyValuePair<string, int> item in held)
            {
                parts.Add(item.Value + " " + Localization.instance.Localize(item.Key));
            }
            return string.Join(", ", parts);
        }
    }
}
