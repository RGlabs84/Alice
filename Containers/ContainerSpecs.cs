using System.Collections.Generic;
using AliceLink;
using Alice.Link;
using HarmonyLib;
using UnityEngine;

namespace Alice.Containers
{
    /// <summary>
    /// The server's container size table: for every player-built container prefab, the grid it should have.
    ///
    /// Why this exists. Wonderland grows chests for vanilla clients by parking a stack in the bottom row - a vanilla
    /// client only learns a chest is taller once an item sits in a row beyond its prefab height (Container.UpdateRows),
    /// so a freshly built or half-emptied chest looks vanilla-sized until the server's sweep reaches it. An Alice
    /// player is simply told the size: Container.Awake builds its Inventory from m_height, and UpdateRows never
    /// shrinks below it, so setting m_height before Awake runs gives the full grid from the first frame, empty or not.
    ///
    /// Heights only ever GROW. Width is never touched (a vanilla client drops items in columns beyond the prefab
    /// width on load, and Alice does not change that).
    /// </summary>
    internal static class ContainerSpecs
    {
        private static Dictionary<int, ContainerSpec> _byPrefabHash = new Dictionary<int, ContainerSpec>();

        public static int Count => _byPrefabHash.Count;

        /// <summary>New table from the server (Welcome or a Config push). Containers already in the scene are resized too.</summary>
        public static void Rebuild(ParamBag parameters)
        {
            Dictionary<int, ContainerSpec> map = new Dictionary<int, ContainerSpec>();
            foreach (ContainerSpec spec in parameters.GetSpecs())
            {
                map[spec.Prefab.GetStableHashCode()] = spec;
            }
            _byPrefabHash = map;
            LinkClient.Verbose($"container size table: {map.Count} prefab(s)");
            if (map.Count > 0 && LinkClient.Has(Feature.ContainerRows))
            {
                ApplyToLive();
            }
        }

        public static void Clear() => _byPrefabHash = new Dictionary<int, ContainerSpec>();

        /// <summary>The height the server wants this container to have, or 0 when the table has no entry for it.</summary>
        public static int HeightFor(Container container)
        {
            if (_byPrefabHash.Count == 0)
            {
                return 0;
            }
            // Ship cargo holds are a Container on a child object that points at the ship's own ZNetView.
            ZNetView? nview = container.m_rootObjectOverride != null
                ? container.m_rootObjectOverride.GetComponent<ZNetView>()
                : container.GetComponent<ZNetView>();
            ZDO? zdo = nview != null ? nview.GetZDO() : null;
            if (zdo == null)
            {
                return 0;
            }
            return _byPrefabHash.TryGetValue(zdo.GetPrefab(), out ContainerSpec spec) ? spec.Height : 0;
        }

        /// <summary>True when the server's table lists this container's prefab, i.e. the server treats it as a player-built container.</summary>
        public static bool IsListed(Container container) => HeightFor(container) > 0;

        /// <summary>Raises m_height if the table asks for more. Called before Awake builds the Inventory.</summary>
        public static void ApplyBeforeAwake(Container container)
        {
            int height = HeightFor(container);
            if (height > container.m_height)
            {
                container.m_height = height;
            }
        }

        private static void ApplyToLive()
        {
            int resized = 0;
            foreach (Container container in Object.FindObjectsByType<Container>(FindObjectsSortMode.None))
            {
                int height = HeightFor(container);
                if (height <= container.m_height)
                {
                    continue;
                }
                container.m_height = height;
                if (container.GetInventory() != null)
                {
                    container.UpdateRows(); // sets the Inventory height to max(m_height, lowest occupied row + 1)
                }
                resized++;
            }
            if (resized > 0)
            {
                LinkClient.Verbose($"resized {resized} container(s) already in the scene");
            }
        }
    }

    /// <summary>The one hook container sizing needs. Group name matters: the plugin applies the nested classes as one unit.</summary>
    internal static class ContainerRowPatches
    {
        [HarmonyPatch(typeof(Container), "Awake")]
        internal static class AwakePatch
        {
            [HarmonyPrefix]
            private static void Prefix(Container __instance)
            {
                if (!LinkClient.Has(Feature.ContainerRows))
                {
                    return;
                }
                try
                {
                    ContainerSpecs.ApplyBeforeAwake(__instance);
                }
                catch (System.Exception ex)
                {
                    AlicePlugin.Instance.Report("Container.Awake", ex);
                }
            }
        }
    }
}
