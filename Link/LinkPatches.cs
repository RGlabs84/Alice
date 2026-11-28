using HarmonyLib;

namespace Alice.Link
{
    /// <summary>
    /// The two hooks the link needs on the network layer. Everything else Alice does is reached through
    /// LinkClient.Active, so these are the only places a fresh game session is noticed or ended.
    /// </summary>
    internal static class ZNetPatches
    {
        /// <summary>A new ZNet means a new world session and a new ZRoutedRpc: reset, and register the handler on the new instance.</summary>
        [HarmonyPatch(typeof(ZNet), "Awake")]
        internal static class AwakePatch
        {
            [HarmonyPostfix]
            private static void Postfix(ZNet __instance)
            {
                AlicePlugin.Instance.Guard("ZNet.Awake", () => LinkClient.OnNetCreated(__instance));
            }
        }

        /// <summary>The only peer a client has is the server: when it is disconnected the link is over.</summary>
        [HarmonyPatch(typeof(ZNet), "Disconnect", typeof(ZNetPeer))]
        internal static class DisconnectPatch
        {
            [HarmonyPrefix]
            private static void Prefix(ZNet __instance)
            {
                if (!__instance.IsServer())
                {
                    AlicePlugin.Instance.Guard("ZNet.Disconnect", () => LinkClient.Reset("disconnected from the server"));
                }
            }
        }
    }
}
