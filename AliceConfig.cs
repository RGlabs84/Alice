using Alice.Reporting;
using BepInEx.Configuration;
using UnityEngine;

namespace Alice
{
    /// <summary>
    /// Alice's own, client-local settings. Nothing here changes what the server does: gameplay settings live
    /// on the server and reach Alice in the handshake (Protocol ParamBag), never through ServerSync - a
    /// Wonderland server with vanilla-client enforcement on kicks a client that speaks ServerSync.
    /// </summary>
    internal static class AliceConfig
    {
        public static ConfigEntry<bool> Enabled = null!;
        public static ConfigEntry<bool> VerboseLogging = null!;

        public static ConfigEntry<bool> ProductionEnabled = null!;
        public static ConfigEntry<bool> ShowStationStatus = null!;
        public static ConfigEntry<KeyboardShortcut> ToggleStationKey = null!;
        public static ConfigEntry<KeyboardShortcut> ToggleFuelKey = null!;
        public static ConfigEntry<KeyboardShortcut> ToggleOreKey = null!;
        public static ConfigEntry<KeyboardShortcut> AllOffKey = null!;
        public static ConfigEntry<KeyboardShortcut> AllOnKey = null!;
        public static ConfigEntry<float> BulkRadius = null!;
        public static ConfigEntry<bool> FillOnShiftUse = null!;
        public static ConfigEntry<bool> FillFromChests = null!;

        public static ConfigEntry<bool> GrowContainerRows = null!;
        public static ConfigEntry<bool> ReliableOpen = null!;
        public static ConfigEntry<bool> TidyChests = null!;
        public static ConfigEntry<bool> TallChestWindow = null!;
        public static ConfigEntry<bool> QuickStackEnabled = null!;
        public static ConfigEntry<KeyboardShortcut> QuickStackKey = null!;
        public static ConfigEntry<float> QuickStackRange = null!;
        public static ConfigEntry<bool> QuickStackSkipHotbar = null!;

        public static ConfigEntry<bool> CraftFromChests = null!;
        public static ConfigEntry<bool> BuildFromChests = null!;
        public static ConfigEntry<bool> ShowChestsInMenus = null!;
        public static ConfigEntry<bool> SaveAfterChestCraft = null!;

        public static ConfigEntry<KeyboardShortcut> ProductionPanelKey = null!;
        public static ConfigEntry<float> PanelRadius = null!;
        public static ConfigEntry<float> PanelScale = null!;

        public static ConfigEntry<bool> VacuumCooperation = null!;
        public static ConfigEntry<bool> VacuumNudge = null!;
        public static ConfigEntry<bool> VacuumToasts = null!;
        public static ConfigEntry<KeyboardShortcut> ChestSettingsKey = null!;

        public static ConfigEntry<ShareMode> ShareStats = null!;
        public static ConfigEntry<string> ReportedStatsServers = null!;
        public static ConfigEntry<string> ReportedStatsSent = null!;

        public static void Bind(ConfigFile cfg)
        {
            Enabled = cfg.Bind("1 - General", "Enabled", true,
                "Master switch. Off = Alice does nothing at all and the game behaves exactly as vanilla. Read once at start-up: changing it needs a restart of the game. Alice also does nothing on a server that is not running Wonderland with its Alice link on, whatever this says.");
            VerboseLogging = cfg.Bind("1 - General", "VerboseLogging", false,
                "Log every link message and decision to the BepInEx log. Off by default; turn it on when reporting a problem.");

            ProductionEnabled = cfg.Bind("2 - Production", "ProductionEnabled", true,
                "Show the auto-supply status of fireplaces, smelters and kilns when you look at them, and let you switch them with the keys below.");
            ShowStationStatus = cfg.Bind("2 - Production", "ShowStationStatus", true,
                "Add a line to a station's hover text saying whether the server's auto-supply is on and what it last did.");
            ToggleStationKey = cfg.Bind("2 - Production", "ToggleStationKey", new KeyboardShortcut(KeyCode.H),
                "While looking at a station: switch its whole auto-supply on or off (the same switch as the /nonono and /thumbsup emotes).");
            ToggleFuelKey = cfg.Bind("2 - Production", "ToggleFuelKey", new KeyboardShortcut(KeyCode.H, KeyCode.LeftShift),
                "While looking at a station: stop or resume auto-feeding its FUEL only.");
            ToggleOreKey = cfg.Bind("2 - Production", "ToggleOreKey", new KeyboardShortcut(KeyCode.H, KeyCode.LeftControl),
                "While looking at a smelter or kiln: stop or resume auto-feeding its ORE / process material only.");

            AllOffKey = cfg.Bind("2 - Production", "AllOffKey", new KeyboardShortcut(KeyCode.H, KeyCode.LeftControl, KeyCode.LeftShift),
                "Switch the auto-supply OFF for every fireplace, smelter and kiln within BulkRadius of you (each keeps any fuel/ore choice you made). Switch them back on with AllOnKey.");
            AllOnKey = cfg.Bind("2 - Production", "AllOnKey", new KeyboardShortcut(KeyCode.J, KeyCode.LeftControl, KeyCode.LeftShift),
                "Switch the auto-supply back ON for every station within BulkRadius of you. Like the /thumbsup emote this also resets any fuel/ore-by-hand choices to automatic.");
            BulkRadius = cfg.Bind("2 - Production", "BulkRadius", 20f,
                new ConfigDescription("Metres around you that AllOffKey / AllOnKey reach. The server caps it at its own limit.", new AcceptableValueRange<float>(2f, 100f)));
            FillOnShiftUse = cfg.Bind("2 - Production", "FillOnShiftUse", true,
                "Shift+E (the game's Use key with its alternate-place key held) on a smelter's ore or fuel slot, a kiln, windmill, spinning wheel, refinery or fire fills it to the top in one press: from your bag first, then from the chests near you (FillFromChests). Nothing leaves your bag or a chest until the station shows it arrived. Off = Shift+E adds one, as in vanilla. Read at start-up.");
            FillFromChests = cfg.Bind("2 - Production", "FillFromChests", true,
                "Let FillOnShiftUse top up from player-built chests near you when your bag runs out. Uses the server's craft-from-chests feature (and Alice's CraftFromChests setting); without it the fill uses your bag only.");

            GrowContainerRows = cfg.Bind("3 - Containers", "GrowContainerRows", true,
                "Size player-built chests and ship cargo holds to the server's row count the moment they load, instead of waiting for the server to park a stack in the bottom row. Needs the server's Container Rows feature.");
            TidyChests = cfg.Bind("3 - Containers", "TidyChests", true,
                "Keep the server's taller chests tidy: new items fill a chest from the top instead of the bottom row, and empty rows between items are closed up when you open it. Only positions change. Off = the game's own placing, gaps included.");
            TallChestWindow = cfg.Bind("3 - Containers", "TallChestWindow", true,
                "Make the chest window taller while a chest with extra rows is open, as far as your screen has room, so there is less to scroll. A window another mod resizes is left alone.");
            ReliableOpen = cfg.Bind("3 - Containers", "ReliableOpen", true,
                "If a chest does not open within a moment of pressing E (a lost request, 'press E twice'), ask the server to hand the chest to you and open it.");
            QuickStackEnabled = cfg.Bind("3 - Containers", "QuickStackEnabled", true,
                "Let QuickStackKey put everything in your bag that a nearby chest already holds into that chest - the game's own Place Stacks, done for every chest around you at once. Equipped gear never moves.");
            QuickStackKey = cfg.Bind("3 - Containers", "QuickStackKey", new KeyboardShortcut(KeyCode.Period),
                "Press to stack your bag into the nearby chests that already hold the same items. Works with the inventory open or closed, never while you are typing.");
            QuickStackRange = cfg.Bind("3 - Containers", "QuickStackRange", 10f,
                new ConfigDescription("Metres around you that QuickStackKey reaches. The server caps it at its own chest-hand-over range (8 m by default).", new AcceptableValueRange<float>(2f, 30f)));
            QuickStackSkipHotbar = cfg.Bind("3 - Containers", "QuickStackSkipHotbar", true,
                "Leave the hotbar (the top row of your bag, keys 1-8) alone when stacking. Off = the hotbar is stacked like the rest of the bag.");

            CraftFromChests = cfg.Bind("4 - Crafting & Building", "CraftFromChests", true,
                "Let crafting and upgrading use materials from player-built chests near the crafting station. The server holds the materials for you while the craft runs and gives them back if it does not finish; nothing is ever added to your inventory. Needs the server's craft-from-chests feature. Blue requirement numbers mean 'will come from chests'.");
            BuildFromChests = cfg.Bind("4 - Crafting & Building", "BuildFromChests", true,
                "Let building use materials from player-built chests near you. While a piece is selected the server holds one placement's missing materials for you, so placing stays instant; nothing is ever added to your inventory, and the hold is returned when you change piece or put the hammer away. Needs the server's build-from-chests feature.");
            ShowChestsInMenus = cfg.Bind("4 - Crafting & Building", "ShowChestsInMenus", true,
                "Show in the menus what your chests make possible. In the crafting list, a recipe your bag cannot pay for but your bag plus the nearby chests can is listed as craftable (among the craftable ones, its name in blue) instead of greyed out; in the build menu such a piece's icon is drawn as buildable. Display only: what you can actually craft and build from chests is the same either way. Off = the lists show what your bag alone covers. Read at start-up.");
            SaveAfterChestCraft = cfg.Bind("4 - Crafting & Building", "SaveAfterChestCraft", true,
                "After a craft that used chest materials, ask Valheim to save your character a few seconds later (never more often than every 20 seconds). The chests change the moment you craft, but your character is only written to disk when the game autosaves (every 30 minutes); without this, a game crash in between would leave the chests short while your character forgets the craft. Costs one ordinary save - the same one the game's autosave makes. Turn it off if you would rather not.");

            ProductionPanelKey = cfg.Bind("2 - Production", "ProductionPanelKey", new KeyboardShortcut(KeyCode.P, KeyCode.LeftControl),
                "Open or close the production panel: every fireplace, smelter and kiln around you, what the server's auto-supply last did for each, and a switch for it. The game menu (Esc) closes it too.");
            PanelRadius = cfg.Bind("2 - Production", "PanelRadius", 32f,
                new ConfigDescription("Metres around you that the production panel lists and its area buttons switch. The server caps it at its own limit.", new AcceptableValueRange<float>(2f, 100f)));

            PanelScale = cfg.Bind("5 - Interface", "PanelScale", 1f,
                new ConfigDescription("Text and window size of Alice's panels (the production panel and the chest settings). Raise it on a high-resolution screen.", new AcceptableValueRange<float>(0.7f, 2f)));

            VacuumCooperation = cfg.Bind("6 - Vacuum", "VacuumCooperation", true,
                "Let the server's vacuum cooperate with you. When it wants a stack of items you dropped or mined, it asks you to hand the stack over instead of grabbing it and making you wait a second; Alice says yes unless you are about to pick the stack up yourself (anything within about 3 metres that your own auto-pickup would take stays yours). Also switches on the chest settings below. Needs the server's vacuum feature.");
            VacuumNudge = cfg.Bind("6 - Vacuum", "VacuumNudge", true,
                "Tell the server the moment you create ground items (mining, chopping, kills, drops) so the vacuum looks at them at once instead of on its next pass. Sends one tiny message per quarter second at most; items are never touched.");
            VacuumToasts = cfg.Bind("6 - Vacuum", "VacuumToasts", true,
                "Show a short message when the vacuum moves items into a chest near you (\"+12 Wood -> Chest\").");
            ChestSettingsKey = cfg.Bind("6 - Vacuum", "ChestSettingsKey", new KeyboardShortcut(KeyCode.K, KeyCode.LeftControl),
                "While looking at a chest, or with its window open: open the chest's vacuum settings (collect on or off, only what it already holds / chosen items / everything left over, its own reach). Needs the server's vacuum feature.");

            ShareStats = cfg.Bind("7 - Sharing", "ShareStats", ShareMode.Ask,
                "Whether Alice shares a few of your numbers with a server's Discord bot - only on a server whose owner has switched that on, and never without your yes. Ask: you are asked once per server. Always: share with every such server except the ones you said no to. Never: share with nobody. What is shared: how many things you crafted and built, trees you felled, boss last hits, and your best skill. Never where you are, what you carry, or anything else.");
            ReportedStatsServers = cfg.Bind("7 - Sharing", "ReportedStatsServers", "",
                "Your answer per server, kept by Alice as 'address=yes;address=no'. Edit it to change your mind. A 'no' for a server you shared with before makes Alice ask that server to forget your numbers the next time you join it.");
            ReportedStatsSent = cfg.Bind("7 - Sharing", "ReportedStatsSent", "",
                "The servers Alice has sent your numbers to (managed by Alice, so it can ask exactly those servers to forget you when you withdraw). Leave it alone.");
        }
    }
}
