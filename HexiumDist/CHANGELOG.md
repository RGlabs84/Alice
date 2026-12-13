# Changelog

## [0.15.1] - What the chests hold

Ships with Wonderland 1.13.1; all of it needs that server. With an older Wonderland the menus count your nails and the server still says no.

### Fixed
- **Bronze nails, bronze, cauldron food and anything else you made at a station now count from chests.** The game marks who made a
  stack, and Alice and the server left every such stack out. Weapons, armour and upgraded items still never come out of a chest.
- **The menus only promise what the server will take.** The server now tells Alice its rules: whether it takes stacks spawned with
  cheats (`AliceLinkCraftCheated`, on by default from Wonderland 1.13.1), and which containers it takes from, carts and moored ship holds
  included. Alice follows whatever the server sends. With it on, what you craft from a cheated chest stack is not marked cheated.
  Until now Alice counted cheated stacks the server then refused, without saying why.
- **When the server still says no, its count wins.** A refused craft corrects the numbers in the menus for a few seconds, so a recipe
  stops looking makeable when it is not.
- **Alice names the chests she counted** when she asks, and the server reads those first. It reads at most 48 chests per request, so
  in a base full of chests the right ones are no longer left out.
- **Chest settings and the vacuum message find a container kept inside a piece**, like the store of Away from Home's Keeper Stone.
- **A closed window's tooltip no longer shows up in the next window.** With the mouse left still, the tip of a button in the window
  you just closed could appear over the next one. Each of Alice's windows now draws only its own tips.

### Added
- **Alice speaks your game's language**: English, German, French, Spanish, Portuguese (Brazil), Russian, Polish, Chinese (Simplified),
  Korean and Japanese, following the language the game is set to. The nine besides English are **machine translations** until a native
  speaker corrects them. Fix a word or add a language with a file in `BepInEx/config/Alice/Translations/<Language>/`; the current English
  is in `TEMPLATE-English.json` there. Setting names, their descriptions and the log stay English.
- **Wonderland's own messages in your language too**: its supply-switch and item-cache messages and the guards' default warnings arrive
  in English (every player gets them, with or without Alice) and Alice shows them in yours. A message the server owner wrote is shown as written.

## [0.15.0] - More room, less mess

Everything here needs a server running Wonderland 1.13.0. On any other server nothing changes.

### Added
- **A taller chest window** (`TallChestWindow`, on). A chest with extra rows opens a window as tall as your screen has room for. It is
  put back when you close the chest, and a window another mod sizes itself is left alone.
- **Tidy chests** (`TidyChests`, on). New items fill a grown chest from the top; the game starts at the bottom row. Empty rows between
  your items close up when you open the chest. Only positions change: nothing is created, merged, split or lost.
- **More rows in your own bag**, if the server gives them (Wonderland's `PlayerBagRows`, up to 9 rows). It is the game's own bag size,
  the one traders sell rows for, saved with your character. It only ever grows: rows you bought stay, and you keep them elsewhere.
  If another mod already sizes the bag, Alice leaves it alone. VikingOS works together with it.
- **Beehives work in the biomes your server unlocked** (Wonderland's `BeehivesAnywhere`). The hive has its bees, makes honey and says so,
  as in the Meadows. Open space, wards, speed and the cap stay the game's.

## [0.14.1] - The menus know

### Fixed
- **The crafting list and the build menu now show what your chests make possible.** Until now a recipe or piece that your bag could
  not pay for was greyed out in the list even when the chests near you covered the rest: it worked when you clicked it, but nothing
  told you so.
  - **Crafting list:** a recipe your bag plus the nearby chests can pay for is listed as craftable, up among the craftable ones, with
    its name in the blue of the requirement numbers. Upgrades too.
  - **Build menu:** a piece your bag plus the nearby chests can pay for has a lit icon instead of a greyed one.
  - A hovered piece's numbers now count everything the hammer has set aside, so a lit icon and its blue numbers always agree.
  - After a craft paid from your bag, the list no longer forgets the chests until you switch tabs.
- A menu entry is a picture, not a promise: nothing is set aside until you pick the piece or press craft. If the chests changed in
  between, Alice says so and nothing is used, as before.
- `ShowChestsInMenus` (on by default) switches it off; the lists then show what your bag alone covers. Crafting and building from
  chests work the same either way.

## [0.14.0] - Fill it up

### Added
- **Shift+E fills a station to the top in one press.** Look at a smelter's ore or coal slot, a kiln, a windmill, a spinning wheel,
  an eitr refinery or a fire and press Shift+E: it takes what fits from your bag first, then from the player-built chests near you
  (the same chests and range as crafting from chests). A short message says what went in and from where.
  - It fills the slot you are looking at: a smelter's ore slot with ore, its coal slot with coal. A smelter already working through
    copper is topped up with copper first.
  - **Nothing is lost if something goes wrong.** Alice sends the items, waits until the station shows them, and only then takes them
    out of your bag; the chest items are held by the server until then and go back to their chest if the station does not take them.
  - A station another player is tending works too, as long as their game is running it; otherwise Alice says so and nothing moves.
  - Chests need the server's craft-from-chests feature and `FillFromChests`; without them the fill uses your bag only.
  - `FillOnShiftUse` (on by default) switches it off; Shift+E then adds one item, as in the game.

## [0.13.2] - Every stack counts

### Changed
- **Chest stacks the game has marked as cheated now count for crafting and building from chests.** The game marks loot from creatures hit
  with cheated gear, and any stack such loot merges into; until now those stacks never turned blue. Whether the server actually uses them
  is its own setting (Wonderland 1.12.2: `AliceLinkCraftCheated`, off by default). If it does not, the reservation is refused and nothing moves.

## [0.13.1] - Craft N from chests

### Changed
- **Crafting from chests now works together with AAA_Crafting**, batches included. Type 20 in AAA's amount box and Alice reserves the
  materials for all 20 from your chests at once; each of AAA's crafts takes its share. (0.13.0 left the crafting window to AAA alone.)
  - The reservation is used up by the first crafts and committed the moment it is; the rest come from your bag as usual.
  - Alice checks first that your inventory has room for the whole batch, the crafting bonus included, so a batch never stops halfway
    with chest materials still set aside. If there is no room, it says so and nothing is taken.
  - Upgrades still go one at a time. With Jewelcrafting installed, crafting from chests covers one craft at a time too.

## [0.13.0] - Quick stack

### Added
- **Quick stack: press `.`** and everything in your bag that a nearby chest already holds goes into that chest - the game's own
  *Place Stacks*, done for every chest within 8 m at once (`QuickStackRange`, capped by the server's chest hand-over range).
  Works with the inventory open or closed, never while you are typing. A short message says how many items went into how many chests.
  - **Never moved:** equipped gear, the hotbar (`QuickStackSkipHotbar`, on by default), and QoLoLoL ExtendedInventory's food, mead,
    arrow and custom slots.
  - Only chests you may open and nobody has open; ship holds and carts are left alone. A chest the server owns is handed to you
    first, the same way a chest that will not open is.
  - The move itself is the game's own code, on a chest you own at that moment; a stack that does not fully fit keeps the rest in your bag.

### Changed
- **Works alongside AAA_Crafting.** With Azumatt's AAA_Crafting installed, it handles the crafting window and Alice no longer
  offers crafting from chests there; **building from chests carries on**. Without AAA nothing changes. (Superseded by 0.13.1.)
- Ships its debug symbols (`Alice.pdb`) beside the DLL, for clearer error reports.

## [0.12.2] - Store page

- Store page only: the README was rewritten to the new layout and is now the same on every store, and the website link now goes to https://ravenirongames.com/.
- No change to the mod: `Alice.dll` is the same file as in 0.12.1.

## [0.12.1] - Valheim 1.0.21

- Rebuilt and checked against Valheim 1.0.21 (network version 41). No behaviour change; every game hook Alice uses still resolves.
- Website link moved to https://www.rossgilsonlabs.dev.
- Needs BepInExPack Valheim 5.4.2360.

## [0.12.0] - Initial public release

Alice is the optional PC companion for servers running Wonderland. Everything it does is something the server already
does for every player; Alice lets the players who install it see and steer it. Nobody is required to install it, and
a player without it keeps exactly the experience they have today. The version number follows Wonderland's: Alice 0.12
is built for Wonderland 1.12.

### Added
- **The link.** Alice talks to Wonderland through two messages the server itself registers, and only after the server has
  spoken to it first: the server advertises, Alice answers, the server switches the features on. On a server that is not
  running Wonderland with its Alice link on, in singleplayer, or with `Enabled = false`, Alice does nothing at all and
  the game is vanilla. Only the server is believed (a message from anyone else is dropped), every message is parsed
  defensively, and Alice uses no ServerSync or Jotunn, so Wonderland's vanilla-client enforcement lets it through.
- **Production.** Look at a fireplace, smelter or kiln and the hover text gains a line: whether the server's auto-supply is
  feeding it, which half (fuel, ore) is on, and what it last did - fed, full, no fuel in reach, no ore in reach. `H` switches
  the whole station, `Shift+H` its fuel only, `Ctrl+H` its ore only (all rebindable). A key press means "make it the opposite
  of what I am looking at" and is applied as a set, so two players pressing together, or a slightly stale hover, still end
  where they meant; switching the station back on keeps your fuel and ore choices. A kiln takes only wood and a fire only fuel, so each shows (and answers to) only the half it has. `Ctrl+Shift+H` switches every station within 20 m off at once and `Ctrl+Shift+J` back on (`BulkRadius`, capped by the server).
- **Chests.** Player-built chests and ship cargo holds have their full grown size from the first frame, empty or not, instead
  of waiting for the server to park a stack in the bottom row (heights only ever grow; widths are never touched). A chest that
  does not answer within 0.6 s of pressing E is handed to you by the server and opened.
- **Crafting and building from chests** (switches on when a Wonderland that offers them connects). Crafting, upgrading and placing
  pieces count the materials in player-built chests near you; requirement numbers that will come from chests are drawn in blue. **Nothing is ever
  added to your inventory**: the server holds the missing materials for you, and when the game takes its materials Alice takes only your inventory's
  share and lets the server use the rest. Crafting reserves when you press craft; building keeps one placement's materials held while a piece is
  selected, so placing stays instant (a piece must stay selected for half a second first, so scrolling through the hammer menu costs nothing). If a craft is
  cancelled, the window closed, the piece changed, the hammer put away, the reservation runs out or the
  connection drops, the materials go back to the chests. **Alice never destroys an item.**
  - **Safety nets.** A craft that would take longer than the server holds the materials (a high-quality upgrade on a short hold) is declined up front, with the
    numbers, instead of running out at the end. A reply that arrives after Alice stopped waiting is handed straight back. Alice checks that the materials the
    game takes are exactly the cost, and if a game update ever changes how the game takes them, Alice switches crafting and building from chests off for that
    session and says so in the log, rather than let anything come out wrong.
  - **Saving.** The chests change the moment you craft, but your character is only written to disk when the game autosaves (every 30 minutes), so a game crash in
    between would leave the chests short while your character forgets the craft - the same exposure as carrying the items out of the chest by hand. After a craft that used chest
    materials Alice asks the game to save your character a few seconds later (never more than once every 20 s). `SaveAfterChestCraft = false` turns that off.

- **The production panel.** `Ctrl+P` (`ProductionPanelKey`) opens a window listing every fireplace, smelter and kiln within `PanelRadius` (32 m, capped by the server) with its name, distance,
  state and the server's last note, three switches per station (station / fuel / ore: the very same idempotent sets the hover keys send) and All off / All on / Kilns off / Kilns on for the list.
  It reads the list with `QueryStations` every 2 s while open; stations beyond the server's `StationRange` are shown but not switchable. Built in the shared gilt-frame IMGUI theme (`libs-Tools/SharedUI`), modal like the
  inventory (cursor free, game input stopped through `UIFocus`), closed by the same key, by the game menu or when the link ends. `PanelScale` sizes it.
- **Vacuum cooperation** (switches on when a Wonderland that offers it connects; `VacuumCooperation`). Link protocol additions (still version 1): ops 48-51, push events 3-5, param keys 7-9, layouts in `docs/M3-VACUUM-WIRE.md`.
  - **Hand-over.** The server offers a ground stack this client owns (`Push ReleaseOffer`, up to 16 per message); Alice judges each stack in the frame the push is handled and answers once (`ReleaseAnswer`).
    **Release** = `ZDO.SetOwner(server)` + `ForceSendZDO`, then both revisions read back for the server's proof; nothing else is touched. Refused with a reason: `PlayerOnIt` (the stack is within the auto-pickup range
    plus a 0.75 m collider margin of the player and `Player.AutoPickup` would claim it - it asks for ownership back BEFORE it looks at bag room, so releasing there only starts a tug of war - or the player pressed E
    and is waiting for it), `Gone`, `NotOwner`, `Busy` (no loaded object, no player, dead, teleporting, link not ready). If an answer cannot be sent Alice judges nothing. The decision is a pure function
    (`Vacuum/ReleaseRules.cs`) swept over every combination in the tests.
  - **Nudge.** A postfix on `ItemDrop.Awake` notes ground items this client owns and created in the last 2 s; ids are batched (<= 16, one request per 250 ms, fire and forget) into `VacuumNudge`. `VacuumNudge = false` turns it off.
  - **Messages.** `Push VacuumMoved` (sent only after a real chest write) becomes `Vacuum: +12 Wood, +5 Stone -> Chest` (grouped by chest, at most one toast per half second). `VacuumToasts = false` turns it off.
  - **Chest settings** (`ChestSettingsKey`, `Ctrl+K`, looking at a chest or with its window open): collect on/off, mode (only what it already holds / chosen list / everything nobody else wants), the chest's reach, and the list with
    "Learn from contents". Read with `QueryContainerPrefs` when the window opens; each change is one `SetContainerPrefs` with a field mask, and the window shows what the server answers it stored. A hover line names the key. Settings live on the server, never in the chest.

- **Sharing a few numbers with the server's Discord bot** (`ShareStats`, section `7 - Sharing`; switches on only when a Wonderland that offers it connects, and never sends anything without the player's yes).
  Link protocol additions (still version 1): ops 64-65, param key 10, layouts in `docs/R2-REPORTED-STATS-WIRE.md`. The first time such a server welcomes Alice a small window asks once (Share on this server /
  Not on this server / Never share; closing it without an answer asks again next session); the answer is kept per server in the config (`ReportedStatsServers`, plain text the player can edit). Reported: DELTAS of the game's own raw per-character
  counters since a baseline taken when the link came up (crafts and upgrades, pieces placed, trees felled, boss last hits, creatures killed, bosses defeated - kills are reported because a server cannot count them: the creature's owner registers its own player's kill locally) plus the best skill (spaced name, floored level) and the sum of all skill levels,
  at most once per the server's `ReportMinSeconds` (60 s; never faster than 30 s) and only when something changed. An acknowledged report moves the baseline by exactly what it carried; a counter that goes down rebaselines silently; no single delta exceeds the
  server's ceiling of 1,000,000. A crash loses at most one interval. Withdrawing (a server's answer set to `no`, or `ShareStats = Never`) sends `ClearReportedStats` once to each server Alice has reported to (`ReportedStatsSent`). Read-only on the game's side.

### Changed
- `SaveAfterChestCraft` now skips the save when the game's own free-disk-space check says there is not enough room, exactly as the game's autosave does.
- `Enabled` is documented as read once at start-up (a restart is needed to change it).

### Compatibility
- Valheim 1.0 on PC. Wonderland 1.12.0 or newer with `AliceLinkEnabled` on (config section `20 - Alice Link`, off by default).
- Needs BepInExPack Valheim 5.4.2351.
