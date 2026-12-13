#nullable enable

namespace AliceLink
{
    /// <summary>
    /// Which chest stacks crafting and building may take, as ONE rule compiled into both halves (Alice counts with it, Wonderland's
    /// CompanionCrafting takes with it), so the menu and the server cannot drift apart again (0.15.1 / 1.13.1). Plain values only, no game
    /// types, so tests/LinkTests runs it.
    ///
    /// Who crafted a stack is NOT part of the rule. The game stamps the crafter on everything a player makes at a crafting station
    /// (InventoryGui.DoCrafting: bronze, nails, cauldron food, mead bases), so none of those counted while it was; vanilla's own count
    /// (Inventory.CountItems) ignores the crafter. Gear stays out through "stackable" and "quality 1".
    /// </summary>
    public static class CraftRuleMath
    {
        /// <summary>Container.PrivacySetting as the game numbers it (Private, Group, Public).</summary>
        public const int PrivacyPrivate = 0;
        public const int PrivacyGroup = 1;
        public const int PrivacyPublic = 2;

        /// <summary>Why a stack of the right item is not taken, or null when it is. The words feed the server's Insufficient log line.</summary>
        public static string? Refusal(int stack, int maxStack, int quality, bool cheated, bool cheatedCounts, int worldLevel, int gameWorldLevel, int customDataCount)
        {
            if (stack <= 0)
            {
                return "empty";
            }
            if (maxStack <= 1)
            {
                return "not stackable";
            }
            if (quality != 1)
            {
                return "quality " + quality;
            }
            if (cheated && !cheatedCounts)
            {
                return "cheated";
            }
            if (worldLevel < gameWorldLevel)
            {
                return "world level " + worldLevel;
            }
            if (customDataCount > 0)
            {
                return "custom data";
            }
            return null;
        }

        public static bool Takes(int stack, int maxStack, int quality, bool cheated, bool cheatedCounts, int worldLevel, int gameWorldLevel, int customDataCount)
        {
            return Refusal(stack, maxStack, quality, cheated, cheatedCounts, worldLevel, gameWorldLevel, customDataCount) == null;
        }

        /// <summary>The server's container privacy rule (Wonderland ContainerAccess): public, or private and built by this player. A group
        /// chest is never a source (the server cannot tell who is in the group).</summary>
        public static bool PrivacyAllows(int privacy, long creator, long playerId)
        {
            switch (privacy)
            {
                case PrivacyPublic:
                    return true;
                case PrivacyPrivate:
                    return playerId != 0L && creator == playerId;
                default:
                    return false;
            }
        }
    }
}
