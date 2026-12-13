<!-- README schema v4.1 -->
<!--
  SOURCE of the store README (README schema v4.1, pictures recorded in screenshots/shots.json). Edit THIS file, then run:
    python -X utf8 tools/fold.py
  (it forges the page before it packs). Never edit HexiumDist/README.md by hand.
  Numbers that live in code come from readme_gen.py; every Alice setting name goes through {{key ...}}. Wonderland's own
  setting names (AliceLinkEnabled and friends) are the server's, so they are plain backticks.
  Converted 2026-11-28 from the 0.12.1 store page (pre-schema) for 0.13.0.
-->
# 🐇 Alice

{{rune ᚱ | ALICE | THE CLIENT IN WONDERLAND | 0891b2}}
{{badge VERSION | {{version}} | 8b1e1e}}
{{badge PC CLIENT | OPTIONAL | 1f4e79}}

| 🧩 **Optional** | 🔥 **H** | 📦 **.** | 🔨 **From chests** |
|:-:|:-:|:-:|:-:|
| nobody has to install it | switch any fire or smelter | stack your bag into chests | build with what's stored |

> *The rabbit ran past with a pocket watch and a ward stone, muttering that the smelter had been empty since breakfast. The Viking followed it down a hole that, by rights, should have been a troll's latrine, and came out the other side able to see which kiln the gods were feeding. Curiouser and curiouser, said the Viking, and went back for more coal.*

### See what Wonderland is doing, and steer it.

Wonderland already runs a server for everyone with nothing installed: it feeds your fires and smelters, grows your chests and pulls loose items home. **Alice is the optional PC half.** Install it and you see why that smelter is not being fed, switch stations with a key, stack your bag into your chests with one press, and build with the materials in them.

Install it or don't: **the world behaves the same either way**, and every player on Steam, Xbox, PlayStation or Switch keeps exactly what they have today. On a server that isn't running Wonderland with its Alice link on, Alice does nothing at all.

**A tidy chest is the first thing you notice:**

{{shot screenshots/01-hero-tidy-chest.jpg | A tall reinforced chest open in game, filled from the top row, most of its rows in view | A 12-row chest with Alice: what is in it sits at the top, and most of its rows are in view.}}

---

{{rune ᛞ | NEW IN {{version}} | WHAT THE CHESTS HOLD | 8b1e1e}}

**Everything in your chests that the server will take now counts, and nothing it won't take is promised.** Needs a server running **Wonderland 1.13.1**.

| You | It |
|---|---|
| 🔩 **craft with bronze nails, bronze or cauldron food from a chest** | they count now: things made at a station used to be left out |
| 🛒 **keep materials in a cart or a moored ship's hold** | they count too, the same as the server takes them |
| ⚖️ **have stacks the server won't take** (spawned with cheats, on a server that refuses them) | the menus no longer show them as yours to use, and a refused craft corrects the numbers at once |
| 🪨 **look at an Away from Home Keeper Stone** | {{key ChestSettingsKey}} opens its vacuum settings, like any chest |
| 🌐 **play in another language** | Alice's windows, messages and hover lines follow your game's language, and so do Wonderland's own messages to you: 10 languages, the nine besides English machine-translated |

**From 0.15.0: tall chests look right, your bag can have more rows, and bees can settle where they used to refuse.**

| You | It |
|---|---|
| 📦 **open a big chest** | the window is **as tall as your screen has room for** ({{key TallChestWindow}}); things you put in go to the **top**, and empty rows between your items close up ({{key TidyChests}}) |
| 🎒 **join a server that gives bigger bags** | your bag grows to the server's number of rows, up to **9**; it never shrinks, and rows you bought stay |
| 🐝 **build a hive in the Swamp or on a Mountain** | if the server allows it, the bees move in, make honey and say so |

{{shot screenshots/02-chest-before-after.jpg | The same 12-row chest twice: a short window with an empty stretch, and a tall window with the items together | The same chest. Left without Alice's tidying, right with it.}}

{{shot screenshots/03-bigger-bag.jpg | The player inventory in game with six rows of slots instead of four | A bag with 6 rows, set by the server.}}

{{shot screenshots/04-bees-on-a-mountain.jpg | A beehive on a snowy mountain slope with the message The bees are happy | A hive on a Mountain, where the game says no. Brightness lowered; the snow was glaring.}}

🔹 Still here: the crafting list and the build menu show what your chests make possible · 🔹 **Shift+E** fills a station to the top · 🔹 Press **`.`** to stack your bag into nearby chests

---

{{rune ᚾ | BEFORE YOU INSTALL | READ THIS | b8860b}}

| | If… | Then… |
|---|---|---|
| 🌐 | the server **isn't running Wonderland** | Alice does nothing. It never sends a message until the server speaks to it first. |
| 🔌 | the server runs **Wonderland 1.12.0 or newer** | its owner must switch the link on: `20 - Alice Link` → `AliceLinkEnabled` (off by default). |
| 🎮 | you're on **console** | nothing changes for you; Wonderland serves you exactly as before. |
| 🔨 | you run **another crafting mod** | don't run Alice with a mod that changes how crafting counts materials. **AAA_Crafting is fine**: Alice reserves for its whole batch. |
| 🎒 | the server gives you **more bag rows** | they are the game's own and are saved with your character: **you keep them** on other servers and without Alice. If another mod already sizes your bag, Alice leaves it alone (**VikingOS** works together with it). |
| 🛡️ | the server **enforces vanilla clients** | Alice gets through: it uses no ServerSync or Jotunn. Your *other* mods that do are still refused. |

---

{{rune ᚲ | I | THE FIRES | 0891b2}}

**Look at a fireplace, smelter or kiln and you see what the server is doing with it.**

> **Auto-supply ON** · fed 12 s ago  
> `[H] switch  [Shift+H] fuel  [Ctrl+H] ore`

| Key | Does |
|---|---|
| **H** ({{key ToggleStationKey}}) | switches the station's auto-supply on or off, like `/nonono` and `/thumbsup` |
| **Shift+H** ({{key ToggleFuelKey}}) | its fuel only: hand-feed something precious while the fuel stays automatic |
| **Ctrl+H** ({{key ToggleOreKey}}) | its ore only (a kiln's wood) |
| **Ctrl+Shift+H** · **Ctrl+Shift+J** | every station within **{{gen bulk_radius}}** off · on ({{key BulkRadius}}) |
| **Ctrl+P** ({{key ProductionPanelKey}}) | **the production panel**: every station within **{{gen panel_radius}}**, what it last did, and a switch for each half, plus All off / All on / Kilns off / Kilns on |
| **Shift+E** ({{key FillOnShiftUse}}) | **fill the slot you look at to the top**: your bag first, then nearby chests ({{key FillFromChests}}) |

{{shot screenshots/05-production-panel.jpg | The production panel: three stations with their state and switches for fuel, wood and ore | The production panel: a campfire, a kiln and a smelter, what each one needs, and its switches.}}

<details>
<summary>📖 <b>Read the saga</b> — what the hover line tells you</summary>

The line says whether the server's auto-supply is feeding that station, which half (fuel, ore) is on, and what it last did: fed, full, no fuel in reach, no ore in reach, waiting for its owner. A kiln takes only wood, so it has just its wood switch, and a fire only its fuel.

A key press means **"make it the opposite of what I am looking at"** and is sent as a set, so two players pressing together, or a slightly stale hover, still end where they meant. Switching a station back on keeps your fuel and ore choices; the area *on* key, like `/thumbsup`, resets them to automatic.

**Shift+E** sends the items the game's own way, as if you pressed E once per item, then waits until the station shows them before it takes anything from your bag; the chest share is held by the server meanwhile, the same as crafting from chests, and goes back to its chest if the station does not take it. On a station another player is tending, it works while their game is running it, and otherwise tells you so and moves nothing.

The production panel ({{key PanelRadius}}) refreshes itself, frees your cursor while it is open, and closes with the same key, with Esc, or when you leave the server. A station further than the server lets you reach is listed but not switchable until you walk closer.

</details>

---

{{rune ᛜ | II | THE CHESTS | 0891b2}}

**Wonderland grows your chests; Alice makes them behave.**

| You | It |
|---|---|
| 📦 **open a grown chest** | its full size is there from the first frame, empty or not ({{key GrowContainerRows}}) |
| 🪟 **open a chest with many rows** | a taller window, as far as your screen has room ({{key TallChestWindow}}) |
| 🧹 **store things** | the chest fills from the top, and empty rows close up when you open it ({{key TidyChests}}) |
| 🚪 **press E and nothing happens** | Alice asks the server to hand you the chest and opens it ({{key ReliableOpen}}) |
| ⏺️ **press `.`** | quick stack: your bag into every nearby chest that already holds the same items ({{key QuickStackKey}}) |

<details>
<summary>📖 <b>Read the saga</b> — why chests need help, and how quick stack gets its chests</summary>

**A vanilla game only learns a chest is taller once a stack sits in its bottom row**, so Wonderland keeps one parked there. Alice is told every chest's real size by the server and builds the whole grid at once. Heights only ever grow; widths are never touched.

**Why a tall chest used to look half empty.** The game itself puts materials into the bottom row first, and the parked stack sits there too, so a 12-row chest showed a few things on top, a hole, and a stray stack at the end. With Alice a grown chest fills from the top, and when you open it the empty rows between your items close up. Only positions change: no stack is made, merged or split, and items in the same row stay side by side. While a player without Alice is near, the server still parks a stack, because their game needs it.

**The window** grows downward and is put back when you close the chest. The more rows your bag has, the less room is left for it. If another mod sizes that window itself, as Corewood Fortified does for its large storage, Alice leaves it alone.

**"Press E twice" is a real thing.** The game asks a chest's *owner* to open it. When the owner is the server, which has no chest of its own to answer with, or a player who has wandered off, the request is dropped without a word. Alice waits 0.6 s, then asks Wonderland to hand the chest to you, and opens it.

**Quick stack uses that same hand-over.** For each chest nearby that holds something from your bag, Alice asks the chest's owner for it the game's own way; if nobody answers, Wonderland hands it over. Then the game's own *Place Stacks* moves the items, on a chest that is yours at that moment. Only chests you may open and nobody has open are touched; ship holds and carts are left alone. At most 24 chests a press, nearest first.

</details>

---

{{rune ᛒ | III | BUILD FROM CHESTS | 0891b2}}

**The materials in your chests count when you build.** A requirement that will come from chests is drawn **in blue**, with the chest count in its tooltip.

| You | It |
|---|---|
| 📜 **open the build menu or a crafting list** | what your bag plus the chests can pay for is shown as makeable ({{key ShowChestsInMenus}}) |
| 🔨 **hold a piece with the hammer** | the server sets aside one placement's missing materials, so placing stays instant |
| 🔁 **change piece or put the hammer away** | they go straight back to the chests |
| 🧰 **craft at a workbench** ({{key CraftFromChests}}) | the same for crafting and upgrading, when the server offers it, AAA_Crafting batches included |
| 💾 **craft with chest materials** | your character is saved a few seconds later ({{key SaveAfterChestCraft}}) |

<details>
<summary>📖 <b>Read the saga</b> — nothing is added to your bag, ever</summary>

**Nothing is added to your inventory.** While you hold a piece, or when you start a craft, the server holds the missing materials for you. When the game takes the materials, Alice takes only your bag's share; the rest is settled with the server. Cancel, change piece, close the window or lose the connection, and they go back to the chests. A placement or craft only goes ahead if your bag plus what the server holds really covers the cost.

**The menus show it, the server decides it.** A lit icon or a blue recipe name means "your bag plus the chests near you appear to cover this" at the moment the menu was drawn: when you opened it, changed tab, or finished a craft. A chest that is open, yours or anyone's, is not counted until it is closed. Nothing is set aside for a menu entry; the materials are only held once you pick the piece or press craft, and if someone emptied the chest in between, Alice says so and nothing is used.

**How long the server holds a craft's materials is the server's setting** (`AliceLinkEscrowSeconds`). A craft that would take longer, such as a high-quality upgrade, is declined up front with the numbers.

**Why the save.** The chests change the moment you craft, but your character is only written to disk at the game's 30-minute autosave, so a crash in between would leave the chests short while your character forgets the craft. Alice asks for one ordinary save a few seconds later, never more often than every 20 seconds.

**If a game update ever changes how materials are taken**, Alice switches building and crafting from chests off for that session, says so in the log, and hands everything back.

**With AAA_Crafting**, a press crafts its amount box's worth in one go, so Alice reserves for the whole batch: the chest materials are used by the first crafts and committed the moment they are gone, then your bag pays for the rest. Alice first checks your inventory has room for the whole batch (the crafting bonus included), so a batch never stops halfway with chest materials still set aside. Upgrades go one at a time; with Jewelcrafting installed, so does crafting from chests.

</details>

---

{{rune ᚺ | IV | THE VACUUM | 0891b2}}

**Wonderland's vacuum pulls loose items into the chests that want them. With Alice it listens.**

| You | It |
|---|---|
| ⛏️ **mine, chop or drop something** | the stack is handed to the chest at once, not after the server's settling pause ({{key VacuumCooperation}}) |
| 👀 **wonder where it went** | `Vacuum: +12 Wood, +5 Stone -> Chest` ({{key VacuumToasts}}) |
| ⚙️ **press Ctrl+K at a chest** ({{key ChestSettingsKey}}) | that chest's vacuum: on or off, what it collects, how far it reaches |

{{shot screenshots/06-chest-settings.jpg | The chest settings window: collect from the ground, what it collects and its reach | Chest settings, opened with Ctrl+K at a chest.}}

<details>
<summary>📖 <b>Read the saga</b> — the hand-over, and the per-chest settings</summary>

**Without Alice** the server has to take a stack you are standing next to and hold it a second before it dares move it, because your game could pick it up in that moment. **With Alice** the server asks, your game says yes, or "that one is mine", and the stack goes straight in. Anything within about 3 m that your own auto-pickup would take stays yours. Alice only hands the server *ownership* of the stack; the server moves it once it can see it owns it, and if anything is unclear the stack stays where it is.

**The vacuum looks at what you just made.** Mining, chopping, kills and drops tell the server at once, at most four times a second, instead of waiting for its next pass ({{key VacuumNudge}}).

**Per-chest settings:** *collect from the ground* on or off; *what it collects*: only what it already holds, a list of chosen items (it keeps collecting them after it runs empty; "Learn from contents" fills the list), or everything nobody else wants (a sink chest, always ranked below a chest that matches); and its own reach. The server stores them, not the chest, and only players who may open the chest can change them.

</details>

---

{{rune ᚨ | V | SHARING | 0891b2}}

**Some Wonderland servers show *who crafts the most* through a Discord bot. A few numbers only your game knows, so Alice asks you once.**

| Shared, if you say **Share** | Never shared |
|---|---|
| things crafted and built, creatures and bosses killed, trees felled, boss last hits, your best skill and skill total | where you are, what you carry, anything else |

{{shot screenshots/07-sharing-window.jpg | The Share with Discord window with three answers: share, not on this server, never | The one question Alice asks, once per server.}}

<details>
<summary>📖 <b>Read the saga</b> — changing your mind</summary>

Only how those counters rose since you joined is sent, about once a minute. Kills are on the list because only your own game counts all of them; a server cannot.

{{key ShareStats}}: `Ask` (once per server), `Always`, or `Never`. {{key ReportedStatsServers}} keeps your answer per server as `address=yes;address=no`, and you may edit it: a `no` for a server you shared with makes Alice ask that server to forget your numbers the next time you join. {{key ReportedStatsSent}} is Alice's own list of where it has reported; leave it alone.

</details>

---

{{rune ᚠ | THE TOOLBOX | KEYS · FIRST STEPS | 1b1b1b | 8b1e1e | e8c35a}}

**First ten minutes:** install with a mod manager → join a Wonderland server with the link on (the log says `Linked to Wonderland ...`) → look at a smelter → press **H** → walk past your chests and press **.** → hold a piece with the hammer and watch the blue numbers.

| Key | Does |
|---|---|
| **H** · **Shift+H** · **Ctrl+H** | the station you look at: all · fuel · ore |
| **Ctrl+Shift+H** · **Ctrl+Shift+J** | every station around you off · on |
| **Ctrl+P** | the production panel |
| **Shift+E** | fill the station you look at, from your bag and nearby chests |
| **.** | quick stack into nearby chests |
| **Ctrl+K** | the chest you look at: its vacuum settings |

---

{{rune ᚷ | MULTIPLAYER | WITH AND WITHOUT ALICE | 1f4e79}}

| Without Alice (everyone, every platform) | Decided by the server | With Alice (PC) |
|---|---|---|
| fires and smelters fed, chests grown, items vacuumed, `/nonono` and `/thumbsup` | which Alice features are on, their ranges and hold times (Wonderland `20 - Alice Link`) | see, switch and fill stations, full-size and tidy chests, chests that open first time, a bigger bag, bees in more biomes, quick stack, build from chests, the vacuum hand-over |

> ⚠️ **Nothing in the left column ever depends on the right one.** Alice's version doesn't have to match anyone's: it works with Wonderland 1.12.0 or newer, and players with and without it share the same world.

---

{{rune ᛗ | COMPATIBILITY | PLAYS WELL WITH OTHERS | 2e5e3a}}

| Mod | |
|---|---|
| ⚠️ **AzuCraftyBoxes** and other craft-from-container mods | don't run both: two mods counting materials disagree |
| ✅ **VikingOS** | its gear rows move down when the bag grows, and its frame fits round the taller chest |
| ✅ **Corewood Fortified** | its large storage keeps its own window; only the empty rows close up |
| ✅ **AAA_Crafting** | detected: its amount box crafts from chests too, the whole batch reserved at once |
| ✅ **QoLoLoL ExtendedInventory** | its food, mead, arrow and custom slots are never quick-stacked |
| 🛡️ **ServerSync / Jotunn mods** | Alice uses neither; a server enforcing vanilla clients refuses *those* mods, not Alice |

---

{{rune ᛚ | SETTINGS | BepInEx/config/wubarrk.alice.cfg | b8860b}}

Everything here is **yours alone**; nothing changes what the server does. What is switched on, and every range and hold time, is the server's (Wonderland `20 - Alice Link`) and reaches Alice when it connects.

<details>
<summary>🖥️ <b>Local to your game</b> — yours alone</summary>

| Section | Setting | What it does |
|---|---|---|
| 1 - General | {{key Enabled}} | master switch; off = the game is vanilla (read at start-up) |
| 1 - General | {{key VerboseLogging}} | log every link message and decision, for bug reports |
| 2 - Production | {{key ProductionEnabled}} · {{key ShowStationStatus}} | the hover line and its keys |
| 2 - Production | {{key ToggleStationKey}} · {{key ToggleFuelKey}} · {{key ToggleOreKey}} | `H` · `Shift+H` · `Ctrl+H` |
| 2 - Production | {{key AllOffKey}} · {{key AllOnKey}} · {{key BulkRadius}} | every station around you, **{{gen bulk_radius}}** |
| 2 - Production | {{key ProductionPanelKey}} · {{key PanelRadius}} | the production panel, **{{gen panel_radius}}** |
| 2 - Production | {{key FillOnShiftUse}} · {{key FillFromChests}} | Shift+E fills a station; from chests too |
| 3 - Containers | {{key GrowContainerRows}} · {{key ReliableOpen}} | full-size chests; the open fallback |
| 3 - Containers | {{key TidyChests}} · {{key TallChestWindow}} | fill from the top and close empty rows; the taller window |
| 3 - Containers | {{key QuickStackEnabled}} · {{key QuickStackKey}} · {{key QuickStackRange}} · {{key QuickStackSkipHotbar}} | quick stack: on, `.`, **{{gen stack_range}}** (capped by the server), hotbar left alone |
| 4 - Crafting & Building | {{key CraftFromChests}} · {{key BuildFromChests}} | use materials from nearby chests, when the server offers it |
| 4 - Crafting & Building | {{key ShowChestsInMenus}} | the crafting list and the build menu show what the chests make possible |
| 4 - Crafting & Building | {{key SaveAfterChestCraft}} | save after a craft that used chest materials |
| 5 - Interface | {{key PanelScale}} | the size of Alice's windows |
| 6 - Vacuum | {{key VacuumCooperation}} · {{key VacuumNudge}} · {{key VacuumToasts}} | the hand-over, the nudge, the "+12 Wood" message |
| 6 - Vacuum | {{key ChestSettingsKey}} | `Ctrl+K`: a chest's vacuum settings |
| 7 - Sharing | {{key ShareStats}} · {{key ReportedStatsServers}} · {{key ReportedStatsSent}} | sharing with a server's bot |

</details>

**Alice speaks your game's language** (new in 0.15.1): English, German, French, Spanish, Portuguese (Brazil), Russian, Polish, Chinese (Simplified), Korean and Japanese. **The nine translations are machine translations** until a native speaker corrects them.

<details>
<summary>🌐 <b>Fix a word, or add your language</b></summary>

Put a JSON file of the words you want in `BepInEx/config/Alice/Translations/<Language>/` (the game's own language names: `German`, `Portuguese_Brazilian`, `Chinese` ...). It wins over the built-in words key by key; a key you leave out stays as it was, and a broken file is skipped with a warning in the log. `TEMPLATE-English.json` beside those folders always holds the current English, with every key. **What stays English:** the setting names and their descriptions in the config (they are the file's keys), the log, and key names such as `Shift+`.

</details>

---

{{rune ᛟ | CREDITS | THANK YOU | 1b1b1b | c9a227 | 1b1b1b}}

**Needs:** **BepInExPack Valheim** `5.4.2360`, and a server running **Wonderland 1.12.0 or newer** with its Alice link on. Install with a mod manager, or drop `Alice.dll` into `BepInEx/plugins`.

- The gilt-frame window theme is the author's own shared UI, compiled in.

> 🔗 Also by me: **Wonderland**, the server half · **VikingOS** · **Fatty** · **TortalPortal** · **LetItGrow** · **StackIT** · **Njord**

*Alice in Wonderland: Alice is the client, Wonderland is the server. Made by Wubarrk, [ravenirongames.com](https://ravenirongames.com/). Bug reports wanted on [Discord](https://discord.gg/GTTCnGS6Ym).*

<details>
<summary>ᛟ <b>The runes on this page</b> — every banner is sealed with one</summary>

{{runes}}

</details>
