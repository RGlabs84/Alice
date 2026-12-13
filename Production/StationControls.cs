using System.Collections.Generic;
using AliceLink;
using Alice.Link;
using UnityEngine;

namespace Alice.Production
{
    /// <summary>
    /// The hotkeys that switch the station the player is looking at. The key press asks the server to TOGGLE a bit
    /// (not to set it to the opposite of what this client last saw), so a stale hover cache or two players pressing at
    /// once can never leave the station in a state nobody asked for. The server decides, validates the distance from
    /// the player's own character, and answers with the station's new status.
    /// </summary>
    internal static class StationControls
    {
        public static void Update()
        {
            if (!LinkClient.Has(Feature.Production) || !AliceConfig.ProductionEnabled.Value)
            {
                return;
            }
            Player? player = Player.m_localPlayer;
            if (player == null || !player.TakeInput())
            {
                return; // chat, a menu, the inventory or a loading screen has the keyboard
            }

            if (Hotkeys.IsDownExact(AliceConfig.AllOffKey.Value))
            {
                SwitchArea(AreaAction.AllOff);
                return;
            }
            if (Hotkeys.IsDownExact(AliceConfig.AllOnKey.Value))
            {
                SwitchArea(AreaAction.AllOn);
                return;
            }

            StationFlags mask;
            if (Hotkeys.IsDownExact(AliceConfig.ToggleOreKey.Value))
            {
                mask = StationFlags.OreOn;
            }
            else if (Hotkeys.IsDownExact(AliceConfig.ToggleFuelKey.Value))
            {
                mask = StationFlags.FuelOn;
            }
            else if (Hotkeys.IsDownExact(AliceConfig.ToggleStationKey.Value))
            {
                mask = StationFlags.Enabled;
            }
            else
            {
                return;
            }

            ZNetView? nview = HoveredStation(player, out string name, out bool isFireplace, out bool takesFuel);
            ZdoRef? id = StationHover.IdOf(nview);
            if (id == null)
            {
                return; // not looking at a station: the key is not ours to act on
            }
            if (isFireplace && mask == StationFlags.OreOn)
            {
                Toast(AliceText.L("alice_st_fire_no_ore", name));
                return;
            }
            if (!takesFuel && mask == StationFlags.FuelOn)
            {
                Toast(AliceText.L("alice_st_kiln_no_fuel", name)); // a kiln: the server never feeds fuel to a station without a fuel item
                return;
            }

            SetStationPrefsReq request = StationLogic.Decide(id.Value, mask, StationCache.Get(id.Value));
            if (!LinkClient.Request(Op.SetStationPrefs, request.Write, (status, body) => OnReply(name, mask, status, body)))
            {
                Toast(AliceText.L("alice_wl_one_moment"));
            }
        }

        /// <summary>Every station within BulkRadius of the player, switched at once. The server centres the area on the player's own position and caps the radius.</summary>
        private static void SwitchArea(AreaAction action)
        {
            float radius = Mathf.Min(AliceConfig.BulkRadius.Value, LinkClient.Params.GetF32(ParamKey.AreaRadiusMax, 32f));
            SetStationsInAreaReq request = new SetStationsInAreaReq { Action = action, Radius = radius };
            if (!LinkClient.Request(Op.SetStationsInArea, request.Write, (status, body) => OnAreaReply(action, radius, status, body)))
            {
                Toast(AliceText.L("alice_wl_one_moment"));
            }
        }

        private static void OnAreaReply(AreaAction action, float radius, Status status, LinkReader? body)
        {
            if (status != Status.Ok || body == null)
            {
                Toast(AliceText.L("alice_st_stations_why", Why(status)));
                return;
            }
            List<StationStatus> changed = StationStatus.ReadList(body);
            foreach (StationStatus s in changed)
            {
                StationCache.Put(s);
            }
            string what = action == AreaAction.AllOff || action == AreaAction.KilnsOff ? "off" : "on";
            Toast(changed.Count == 0
                ? AliceText.L(what == "off" ? "alice_st_area_none_off" : "alice_st_area_none_on", radius.ToString("0"))
                : AliceText.L(what == "off" ? "alice_st_area_off" : "alice_st_area_on", changed.Count, radius.ToString("0")));
        }

        private static void OnReply(string name, StationFlags mask, Status status, LinkReader? body)
        {
            if (status == Status.Ok && body != null)
            {
                // The reply is a one-entry station list: the station as it is after the change.
                List<StationStatus> list = StationStatus.ReadList(body);
                if (list.Count > 0)
                {
                    StationCache.Put(list[0]);
                    Toast(name + ": " + Verb(mask, list[0]));
                    return;
                }
            }
            Toast(name + ": " + Why(status));
        }

        private static string Verb(StationFlags mask, StationStatus s)
        {
            switch (mask)
            {
                case StationFlags.Enabled:
                    return s.Enabled ? AliceText.L("alice_st_verb_on") : AliceText.L("alice_st_verb_off");
                case StationFlags.FuelOn:
                    return s.FuelOn ? AliceText.L("alice_st_verb_fuel_auto") : AliceText.L("alice_st_verb_fuel_hand");
                case StationFlags.OreOn:
                    return s.OreOn ? AliceText.L("alice_st_verb_ore_auto") : AliceText.L("alice_st_verb_ore_hand");
                default:
                    return AliceText.L("alice_st_verb_updated");
            }
        }

        private static string Why(Status status) => StationText.Why(status);

        private static ZNetView? HoveredStation(Player player, out string name, out bool isFireplace, out bool takesFuel)
        {
            name = "";
            isFireplace = false;
            takesFuel = true;
            GameObject? hovered = player.GetHoverObject();
            if (hovered == null)
            {
                return null;
            }
            Smelter? smelter = hovered.GetComponentInParent<Smelter>();
            if (smelter != null)
            {
                name = Localization.instance.Localize(smelter.m_name);
                takesFuel = smelter.m_fuelItem != null;
                return smelter.m_nview;
            }
            Fireplace? fireplace = hovered.GetComponentInParent<Fireplace>();
            if (fireplace != null && !fireplace.m_infiniteFuel)
            {
                name = Localization.instance.Localize(fireplace.m_name);
                isFireplace = true;
                return fireplace.m_nview;
            }
            return null;
        }

        internal static void Toast(string text) => Toasts.Show(text);
    }
}
