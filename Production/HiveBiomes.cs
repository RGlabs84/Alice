using AliceLink;
using Alice.Link;
using HarmonyLib;

namespace Alice.Production
{
    /// <summary>
    /// Bees in every biome the server unlocked (Feature.BeesAnywhere). Beehive.CheckBiome is the one test behind the bees, the
    /// honey and the "don't like this biome" message, so answering it is the whole feature. It only ever turns a no into a yes,
    /// and only while linked; every other rule of the hive (open space, daylight, wards, rate, cap) stays the game's.
    /// </summary>
    internal static class HiveBiomes
    {
        /// <summary>The unlocked biomes as Heightmap.Biome bits; 0 without the feature.</summary>
        internal static int Unlocked => LinkClient.Has(Feature.BeesAnywhere) ? LinkClient.Params.GetI32(ParamKey.HiveBiomes, 0) : 0;
    }

    internal static class HivePatches
    {
        [HarmonyPatch(typeof(Beehive), "CheckBiome")]
        internal static class CheckBiomePatch
        {
            private static void Postfix(Beehive __instance, ref bool __result)
            {
                if (__result)
                {
                    return;
                }
                int unlocked = HiveBiomes.Unlocked;
                if (unlocked != 0 && __instance.m_honeyItem != null && __instance.m_honeyItem.gameObject.name == HiveRules.HoneyPrefab)
                {
                    __result = HiveRules.Allows(unlocked, (int)Heightmap.FindBiome(__instance.transform.position));
                }
            }
        }
    }
}
