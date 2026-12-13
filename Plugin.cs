using System;
using System.Collections.Generic;
using AliceLink;
using Alice.Containers;
using Alice.Crafting;
using Alice.Link;
using Alice.Production;
using Alice.Reporting;
using Alice.UI;
using Alice.Vacuum;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace Alice
{
    /// <summary>
    /// Alice: the optional client companion for Wonderland servers (Alice in Wonderland - Alice is the client).
    ///
    /// The ground rule, set by the author: Wonderland works with AND without Alice. So everything here is
    /// dormant until a Wonderland server advertises the link; on a vanilla server, a Wonderland without its
    /// Alice section, in singleplayer or with Enabled = false, no patch body does anything and the game is
    /// vanilla. Alice never speaks first - Wonderland's vanilla-client enforcement kicks a client that sends
    /// a message it did not ask for - and uses no ServerSync / Jotunn, which that enforcement also kicks.
    /// </summary>
    [BepInPlugin(ModGuid, ModName, ModVersion)]
    public sealed class AlicePlugin : BaseUnityPlugin
    {
        public const string ModGuid = "wubarrk.alice";
        public const string ModName = "Alice";
        public const string ModVersion = "0.15.1";

        internal static AlicePlugin Instance { get; private set; } = null!;
        internal static ManualLogSource Log { get; private set; } = null!;

        private readonly Harmony _harmony = new Harmony(ModGuid);
        internal static bool QuickStackPatched;
        private readonly Dictionary<string, float> _lastError = new Dictionary<string, float>();

        private void Awake()
        {
            Instance = this;
            Log = Logger;
            AliceConfig.Bind(Config);

            Log.LogInfo($"Alice v{ModVersion} - client companion for Wonderland servers (built for Valheim 1.0, link protocol {LinkProtocol.Version}).");
            if (!AliceConfig.Enabled.Value)
            {
                Log.LogInfo("Disabled in the config (Enabled = false): the game stays vanilla.");
                return;
            }

            // 9L: Alice's words in the game's language (Localization/AliceLocalization.cs). Files are read once here; the language follows
            // the game's own SetupLanguage. If the hook fails, Alice speaks English: nothing else depends on it.
            AliceLocalization.Setup();
            SafePatch(typeof(LocalizationPatches));
            SafePatch(typeof(WirePatches)); // Wonderland's English toasts, banners and "[server]" whispers in the player's language

            // The link itself first: without it nothing else can ever activate.
            if (!SafePatch(typeof(ZNetPatches)))
            {
                Log.LogWarning("The link patches failed to apply - Alice will stay dormant.");
                return;
            }

            if (AliceConfig.ProductionEnabled.Value && SafePatch(typeof(StationHoverPatches)))
            {
                AliceFeatures.Applied |= Feature.Production;
            }
            // Shift+E fill needs no feature of its own on the wire: the game's own station RPCs, plus a CraftReserve for the chest part.
            StationFill.Patched = AliceConfig.FillOnShiftUse.Value && SafePatch(typeof(StationFillPatches));
            if (AliceConfig.GrowContainerRows.Value && SafePatch(typeof(ContainerRowPatches)))
            {
                AliceFeatures.Applied |= Feature.ContainerRows;
            }
            if (AliceConfig.ReliableOpen.Value && SafePatch(typeof(ContainerOpenPatches)))
            {
                AliceFeatures.Applied |= Feature.ReliableOpen;
            }
            // Looks only: if one fails, grown chests look as they did before.
            SafePatch(typeof(TidyChestPatches));
            SafePatch(typeof(ChestWindowPatches));
            AliceFeatures.Applied |= Feature.BagRows; // needs no patch: one call to the game's own Player.SetInventorySize
            // The quick-stack key needs no feature of its own on the wire: it uses vanilla's StackAll and, for server-owned chests, the ReliableOpen hand-over.
            QuickStackPatched = AliceConfig.QuickStackEnabled.Value && SafePatch(typeof(QuickStackPatches));
            // Crafting and building from chests share the consumption hook and the requirement numbers; each adds its own check.
            bool escrow = (AliceConfig.CraftFromChests.Value || AliceConfig.BuildFromChests.Value) && SafePatch(typeof(EscrowPatches));
            if (escrow && AliceConfig.CraftFromChests.Value && SafePatch(typeof(CraftPatches)))
            {
                AliceFeatures.Applied |= Feature.CraftFromChests;
                // The recipe list showing what the chests make possible: drawing only, so a failure here costs the list's colours and nothing else.
                if (AliceConfig.ShowChestsInMenus.Value && !SafePatch(typeof(CraftMenuPatches)))
                {
                    Log.LogWarning("The crafting list could not be hooked: recipes the chests would pay for stay greyed in the list. Crafting from chests itself is unaffected.");
                }
            }
            if (escrow && AliceConfig.BuildFromChests.Value && SafePatch(typeof(BuildPatches)))
            {
                AliceFeatures.Applied |= Feature.BuildFromChests;
                // The same for the build menu's icons; the old icon grid is hooked separately so that losing one does not lose the other.
                if (AliceConfig.ShowChestsInMenus.Value)
                {
                    bool menu = SafePatch(typeof(BuildMenuPatches));
                    bool grid = SafePatch(typeof(BuildListPatches));
                    if (!menu)
                    {
                        Log.LogWarning("The build menu could not be hooked: pieces the chests would pay for stay greyed in the menu. Building from chests itself is unaffected.");
                    }
                    else if (!grid && AliceConfig.VerboseLogging.Value)
                    {
                        Log.LogInfo("The HUD's old piece grid could not be hooked (the build menu itself is).");
                    }
                }
            }

            // Bees in the biomes the server unlocked: one postfix that only speaks while linked. If it fails, the feature is not offered and the server makes the honey instead.
            if (SafePatch(typeof(HivePatches)))
            {
                AliceFeatures.Applied |= Feature.BeesAnywhere;
            }

            // Alice's own windows (the production panel, the chest settings) need the shared UI plumbing that frees the cursor and stops the game reading input
            // while one is open. If it fails to apply no window ever opens; every other feature is untouched.
            if (AliceConfig.ProductionEnabled.Value || AliceConfig.VacuumCooperation.Value || AliceConfig.ShareStats.Value == ShareMode.Ask)
            {
                PanelKit.Available = SafePatch(typeof(SharedUI.UIFocus));
            }

            // Sharing a few statistics with a server's Discord bot (player-reported stats): offered unless the player said never - and offered even then if Alice has reported to
            // some server before, because withdrawing means asking exactly those servers to forget the player. Nothing is ever sent without the player's yes (ReportedStatsClient).
            if (AliceConfig.ShareStats.Value != ShareMode.Never || AliceConfig.ReportedStatsSent.Value.Length > 0)
            {
                AliceFeatures.Applied |= Feature.ReportedStats;
            }

            // Vacuum cooperation: answering the server's release offers needs no game patch at all (it is a message handler), so the feature is offered whenever it is wanted.
            if (AliceConfig.VacuumCooperation.Value)
            {
                AliceFeatures.Applied |= Feature.VacuumCoop;
                if (AliceConfig.VacuumNudge.Value)
                {
                    SafePatch(typeof(NudgePatches)); // optional: without it Alice simply never nudges
                }
                if (PanelKit.Available)
                {
                    SafePatch(typeof(ChestHoverPatches)); // optional: the hover line that names the key
                }
            }

            LinkClient.Activated += OnLinkActivated;
            LinkClient.ParamsChanged += OnParamsChanged;
            LinkClient.Deactivated += OnLinkDeactivated;
            Log.LogInfo("Ready. Waiting for a Wonderland server to advertise; nothing is sent until one does.");
        }

        /// <summary>
        /// Applies every [HarmonyPatch] class nested in <paramref name="container"/> (Harmony's PatchAll(Type) does not
        /// recurse into nested types). All-or-nothing per group: if any member fails, the ones already applied are
        /// unpatched again, so a feature is either fully hooked in or not at all - and Hello then never offers it.
        /// </summary>
        private bool SafePatch(Type container)
        {
            List<Type> applied = new List<Type>();
            try
            {
                foreach (Type nested in container.GetNestedTypes(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic))
                {
                    if (nested.GetCustomAttributes(typeof(HarmonyPatch), false).Length == 0)
                    {
                        continue;
                    }
                    applied.Add(nested); // before patching: if PatchAll throws part-way, this class's half-applied patches are rolled back too
                    _harmony.PatchAll(nested);
                }
                if (applied.Count == 0)
                {
                    Log.LogWarning($"Patch group '{container.Name}' contains no patches.");
                    return false;
                }
                if (AliceConfig.VerboseLogging.Value)
                {
                    Log.LogInfo($"Applied Harmony patch group {container.Name} ({applied.Count} patch class(es)).");
                }
                return true;
            }
            catch (Exception ex)
            {
                Log.LogWarning($"Failed to apply Harmony patch group '{container.Name}': {ex.GetType().Name}: {ex.Message}");
                foreach (Type t in applied)
                {
                    try
                    {
                        // Unpatch what this class patched (best effort) so the group is not half-applied.
                        foreach (var m in _harmony.GetPatchedMethods())
                        {
                            HarmonyLib.Patches info = Harmony.GetPatchInfo(m);
                            if (info == null) continue;
                            foreach (var p in info.Prefixes) if (p.owner == ModGuid && p.PatchMethod.DeclaringType == t) _harmony.Unpatch(m, p.PatchMethod);
                            foreach (var p in info.Postfixes) if (p.owner == ModGuid && p.PatchMethod.DeclaringType == t) _harmony.Unpatch(m, p.PatchMethod);
                            foreach (var p in info.Finalizers) if (p.owner == ModGuid && p.PatchMethod.DeclaringType == t) _harmony.Unpatch(m, p.PatchMethod);
                            foreach (var p in info.Transpilers) if (p.owner == ModGuid && p.PatchMethod.DeclaringType == t) _harmony.Unpatch(m, p.PatchMethod);
                        }
                    }
                    catch
                    {
                        // best effort
                    }
                }
                return false;
            }
        }

        private void Update()
        {
            if (!AliceConfig.Enabled.Value)
            {
                return;
            }
            Guard("link", () => LinkClient.Update(Time.unscaledDeltaTime));
            Guard("craft", CraftSession.Update); // also runs without a link: it cancels a session whose link was lost
            Guard("build", BuildSession.Update);
            Guard("fill", StationFill.Update); // also runs without a link: a fill already sent is settled from the station's own data
            Guard("escrow", Escrow.Update);
            Guard("save", ProfileSaver.Update); // a save already requested still happens if the link drops in the meantime
            if (LinkClient.Active)
            {
                Guard("stations", StationControls.Update);
                Guard("open", OpenWatch.Update);
                Guard("nudge", Nudge.Update);
                Guard("bag rows", BagRows.Update);
                if (QuickStackPatched)
                {
                    Guard("quick stack", QuickStack.Update);
                }
            }
            // The windows run without a link too: that is how they notice it is gone and close. UIFocus tokens are raised here, in Update, never in OnGUI.
            Guard("production panel", ProductionPanel.Tick);
            Guard("chest settings", ChestSettings.Tick);
            Guard("reported stats", ReportedStatsClient.Update);
            Guard("sharing window", ConsentWindow.Tick);
        }

        /// <summary>IMGUI: only the open windows draw, and only after the Updates above have claimed the cursor and the input for them.</summary>
        private void OnGUI()
        {
            if (!AliceConfig.Enabled.Value)
            {
                return;
            }
            if (ProductionPanel.IsOpen)
            {
                Guard("production panel gui", ProductionPanel.OnGUI);
            }
            if (ChestSettings.IsOpen)
            {
                Guard("chest settings gui", ChestSettings.OnGUI);
            }
            if (ConsentWindow.IsOpen)
            {
                Guard("sharing window gui", ConsentWindow.OnGUI);
            }
        }

        private void OnLinkActivated()
        {
            Log.LogInfo($"Linked to Wonderland {LinkClient.ServerVersion} (protocol {LinkClient.Proto}); features: {LinkClient.Features}.");
            Guard("specs", () => ContainerSpecs.Rebuild(LinkClient.Params));
        }

        private void OnParamsChanged()
        {
            Guard("specs", () => ContainerSpecs.Rebuild(LinkClient.Params));
        }

        private void OnLinkDeactivated()
        {
            Log.LogInfo("Link to the server ended; back to vanilla behaviour.");
            Guard("clear", () =>
            {
                ContainerSpecs.Clear();
                StationCache.Clear();
                OpenWatch.Clear();
                QuickStack.Clear();
                StationFill.OnLinkLost();
                CraftSession.OnLinkLost();
                BuildSession.OnLinkLost();
                Escrow.OnLinkLost();
                ChestStock.Clear();
                ProductionPanel.Clear();
                ChestSettings.Clear();
                Nudge.Clear();
                ConsentWindow.Clear();
                ReportedStatsClient.OnLinkDeactivated();
            });
        }

        /// <summary>Runs one piece of per-frame work so that a bug in it can never break the frame, and logs a given failure at most once a minute.</summary>
        internal void Guard(string what, Action work)
        {
            try
            {
                work();
            }
            catch (Exception ex)
            {
                Report(what, ex);
            }
        }

        /// <summary>Logs a failure from patch or per-frame code, at most once a minute per source - a bug that fires every frame must not flood the log.</summary>
        internal void Report(string what, Exception ex)
        {
            float now = Time.unscaledTime;
            if (_lastError.TryGetValue(what, out float last) && now - last <= 60f)
            {
                return;
            }
            _lastError[what] = now;
            Log.LogWarning($"[{what}] {ex.GetType().Name}: {ex.Message}");
            if (AliceConfig.VerboseLogging.Value)
            {
                Log.LogWarning(ex.StackTrace);
            }
        }

        private void OnDestroy()
        {
            _harmony.UnpatchSelf();
        }
    }

    /// <summary>What this build has actually managed to patch in. Hello offers only these, so the server never enables a feature Alice cannot deliver.</summary>
    internal static class AliceFeatures
    {
        public static Feature Applied;

        public static Feature Offered() => Applied;
    }
}
