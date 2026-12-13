using System;
using System.Text;
using AliceLink;
using Alice.Link;
using HarmonyLib;

namespace Alice.Production
{
    /// <summary>
    /// The line Alice adds under a fireplace's, smelter's or kiln's own hover text: whether the server's
    /// auto-supply is on for it, which half (fuel, ore) is on, what it last did, and the keys that switch it.
    /// Plain text with rich-text colour - the vanilla hover text around it is already localised; this line is English for now.
    /// </summary>
    internal static class StationHover
    {
        public static ZdoRef? IdOf(ZNetView? nview)
        {
            if (nview == null || !nview.IsValid())
            {
                return null;
            }
            ZDO zdo = nview.GetZDO();
            return zdo == null ? (ZdoRef?)null : new ZdoRef(zdo.m_uid.UserID, zdo.m_uid.ID);
        }

        public static void Append(ZNetView? nview, ref string text)
        {
            if (!LinkClient.Has(Feature.Production) || !AliceConfig.ShowStationStatus.Value || string.IsNullOrEmpty(text))
            {
                return; // not linked, switched off, or the station has no hover text of its own (an infinite-fuel torch)
            }
            ZdoRef? id = IdOf(nview);
            if (id == null)
            {
                return;
            }

            StationStatus? status = StationCache.Get(id.Value);
            StationCache.Refresh(id.Value);
            if (status == null && StationCache.IsNotTracked(id.Value))
            {
                return; // the server does not feed this one: no line rather than a permanent "checking"
            }

            text += status == null
                ? "\n<color=#9a9a9a>" + AliceText.L("alice_st_checking") + "</color>"
                : "\n" + Describe(status) + "\n<color=#9a9a9a>" + Hints(status) + "</color>";
        }

        internal static string Describe(StationStatus s)
        {
            if (!StationLogic.EffectivelyOn(s))
            {
                return "<color=#ff7a7a>" + AliceText.L("alice_st_supply_off") + "</color>";
            }

            StringBuilder sb = new StringBuilder("<color=#8fd48f>" + AliceText.L("alice_st_supply_on") + "</color>");
            if (StationLogic.HasFuelHalf(s.Kind) && !s.FuelOn)
            {
                sb.Append("  <color=#e0c060>").Append(AliceText.L("alice_st_fuel_hand")).Append("</color>");
            }
            if (StationLogic.HasOreHalf(s.Kind) && !s.OreOn)
            {
                sb.Append("  <color=#e0c060>").Append(AliceText.L("alice_st_ore_hand", StationText.OreWord(s.Kind))).Append("</color>");
            }
            string why = StationText.Reason(s);
            if (why.Length > 0)
            {
                sb.Append("  <color=#b5b5b5>").Append(why).Append("</color>");
            }
            return sb.ToString();
        }

        private static string Hints(StationStatus s)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append(AliceText.L("alice_st_key_switch", Name(AliceConfig.ToggleStationKey.Value)));
            if (StationLogic.HasFuelHalf(s.Kind))
            {
                sb.Append("  ").Append(AliceText.L("alice_st_key_fuel", Name(AliceConfig.ToggleFuelKey.Value)));
            }
            if (StationLogic.HasOreHalf(s.Kind))
            {
                sb.Append("  ").Append(AliceText.L("alice_st_key_ore", Name(AliceConfig.ToggleOreKey.Value), StationText.OreWord(s.Kind)));
            }
            if (StationFill.Patched)
            {
                sb.Append("  ").Append(AliceText.L("alice_st_key_fill"));
            }
            return sb.ToString();
        }

        private static string Name(BepInEx.Configuration.KeyboardShortcut shortcut) => Hotkeys.Describe(shortcut);
    }

    /// <summary>The hover callbacks of the station types the server's auto-supply feeds: Fireplace has a public GetHoverText; a Smelter hands three private callbacks to its Switch components.</summary>
    internal static class StationHoverPatches
    {
        private static void Run(string what, ZNetView? nview, ref string text)
        {
            try
            {
                StationHover.Append(nview, ref text);
            }
            catch (Exception ex)
            {
                AlicePlugin.Instance.Report(what, ex);
            }
        }

        [HarmonyPatch(typeof(Fireplace), nameof(Fireplace.GetHoverText))]
        internal static class FireplaceHover
        {
            [HarmonyPostfix]
            private static void Postfix(Fireplace __instance, ref string __result) => Run("Fireplace hover", __instance.m_nview, ref __result);
        }

        [HarmonyPatch(typeof(Smelter), "OnHoverAddFuel")]
        internal static class SmelterFuelHover
        {
            [HarmonyPostfix]
            private static void Postfix(Smelter __instance, ref string __result) => Run("Smelter hover", __instance.m_nview, ref __result);
        }

        [HarmonyPatch(typeof(Smelter), "OnHoverAddOre")]
        internal static class SmelterOreHover
        {
            [HarmonyPostfix]
            private static void Postfix(Smelter __instance, ref string __result) => Run("Smelter hover", __instance.m_nview, ref __result);
        }

        [HarmonyPatch(typeof(Smelter), "OnHoverEmptyOre")]
        internal static class SmelterEmptyHover
        {
            [HarmonyPostfix]
            private static void Postfix(Smelter __instance, ref string __result) => Run("Smelter hover", __instance.m_nview, ref __result);
        }
    }
}
