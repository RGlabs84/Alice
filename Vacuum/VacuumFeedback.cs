using System.Collections.Generic;
using AliceLink;
using Alice.Link;
using UnityEngine;

namespace Alice.Vacuum
{
    /// <summary>
    /// The toast for "the vacuum just moved items into a chest near you" (Push VacuumMoved). The server sends it only after a chest write that really happened and
    /// aggregates it over about a second per recipient, so this only words it in the player's language and keeps two toasts from stacking.
    /// </summary>
    internal static class VacuumFeedback
    {
        private const float MinGapSeconds = 0.5f;

        private static float _lastToast = -999f;
        private static ParamBag? _flagsFor;
        private static VacuumFlag _flags;

        /// <summary>What the server says it will do for vacuum clients. Read on hot paths (every hover frame), so decoded once per ParamBag - a Welcome or a Config push replaces the bag.</summary>
        public static VacuumFlag ServerFlags
        {
            get
            {
                ParamBag bag = LinkClient.Params;
                if (!ReferenceEquals(bag, _flagsFor))
                {
                    _flagsFor = bag;
                    _flags = (VacuumFlag)bag.GetU16(ParamKey.VacuumFlags, 0);
                }
                return _flags;
            }
        }

        public static void OnMoved(List<VacuumMovedEntry> moved)
        {
            if (!LinkClient.Has(Feature.VacuumCoop) || !AliceConfig.VacuumToasts.Value || (ServerFlags & VacuumFlag.Toasts) == 0)
            {
                return;
            }
            float now = Time.unscaledTime;
            if (now - _lastToast < MinGapSeconds)
            {
                return;
            }
            string text = VacuumText.Toast(moved, ItemName, ChestName);
            if (text.Length == 0)
            {
                return;
            }
            _lastToast = now;
            Toasts.Show(AliceText.L("alice_vac_toast", text));
        }

        private static string ItemName(string token) => Localization.instance.Localize(token);

        private static string ChestName(int prefabHash)
        {
            GameObject? prefab = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab(prefabHash) : null;
            // The prefab's own Container, or a child's (ship holds, Away from Home's Keeper Stone store): the root alone missed those.
            Container? container = prefab != null ? prefab.GetComponent<Container>() ?? prefab.GetComponentInChildren<Container>(true) : null;
            return container != null && !string.IsNullOrEmpty(container.m_name) ? Localization.instance.Localize(container.m_name) : AliceText.L("alice_vac_a_chest");
        }
    }
}
