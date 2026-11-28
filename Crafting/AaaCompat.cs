using System.Reflection;
using BepInEx.Bootstrap;
using HarmonyLib;

namespace Alice.Crafting
{
    /// <summary>
    /// Azumatt's AAA_Crafting (AzuAntiArthriticCrafting) and crafting from chests, together (the owner, 2026-11-28: "alice should allow both").
    ///
    /// How AAA crafts N (2.1.12, read from its DLL): the crafting window gets an amount box (InventoryGuiShowCraftingPanelPatch.CurrentCraftAmount).
    /// The craft timer runs once; when it ends, vanilla's DoCrafting makes one, and AAA's UpdateRecipe postfix then calls DoCrafting N-1 more times
    /// in the SAME frame, each one an ordinary single craft that checks and consumes on its own. AAA patches nothing Alice relies on for counting
    /// or consuming (no Player.HaveRequirementItems body, no ConsumeResources).
    ///
    /// So Alice reserves ONE ticket for the whole batch and lets each of the N crafts take its unit from it (CraftSession / Escrow, escrow first).
    /// Everything here fails safe to 1: AAA absent, its field renamed, a value that is not a number above 1, an upgrade (AAA's extra calls find the
    /// upgraded item gone and stop), or Jewelcrafting installed (AAA then skips its loop in one tab, which would leave a batch reservation part-used).
    /// With 1, Alice behaves exactly as before AAA existed, and AAA's extra crafts simply count the bag alone.
    /// </summary>
    internal static class AaaCompat
    {
        private const string AaaGuid = "Azumatt.AzuAntiArthriticCrafting";
        private const string JewelcraftingGuid = "org.bepinex.plugins.jewelcrafting";

        private static bool _looked;
        private static FieldInfo? _amount;

        public static bool Present => Chainloader.PluginInfos.ContainsKey(AaaGuid);

        /// <summary>How many crafts the next press will make: AAA's amount box, or 1.</summary>
        public static int BatchUnits(InventoryGui gui)
        {
            if (gui == null || gui.m_craftUpgradeItem != null || !Present || Chainloader.PluginInfos.ContainsKey(JewelcraftingGuid))
            {
                return 1;
            }
            if (!_looked)
            {
                _looked = true;
                System.Type? type = AccessTools.TypeByName("AzuAntiArthriticCrafting.Patches.InventoryGuiShowCraftingPanelPatch");
                _amount = type != null ? AccessTools.Field(type, "CurrentCraftAmount") : null;
                if (_amount == null || _amount.FieldType != typeof(int) || !_amount.IsStatic)
                {
                    _amount = null;
                    AlicePlugin.Log.LogWarning("AAA_Crafting is installed but its craft amount could not be read (a newer version?): crafting from chests covers one craft at a time.");
                }
            }
            if (_amount == null)
            {
                return 1;
            }
            object? value = _amount.GetValue(null);
            return value is int n && n > 1 && n <= 999 ? n : 1;
        }
    }
}
