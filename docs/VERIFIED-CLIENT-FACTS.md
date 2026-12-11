# Verified client facts (Valheim 1.0.17)

What Alice relies on in the **client** code, read from the 1.0.17 decompile on 2026-10-10 by direct reading and three
read-only verification passes. `[C]` = confirmed from code; `[I]` = inferred, not provable from the C# alone.
Paths are in `libs-Tools/OLD/Decompiled_1.0.17/assembly_valheim/` unless noted (the whole-assembly files under
`libs-Tools/1.0/DECOMPILED/` were spot-checked and agree). Re-verify against `libs-Tools/CURRENT-GAME-VERSION.md`
before trusting any of this on a newer build.

---

## 1. Networking - the link (`ZRoutedRpc.cs`, `ZNet.cs`)

- A global routed RPC (target ZDO none) whose hash nobody registered is **silently ignored**: `HandleRoutedRPC`
  does `m_functions.TryGetValue(...)` and falls through. So a vanilla client, console included, shrugs off an
  Advertise. [C] (`ZRoutedRpc.cs` HandleRoutedRPC)
- `Register<T>` is `m_functions.Add` - a second registration of the same name on one instance **throws**. Every
  world join builds a new `ZNet` and so a new `ZRoutedRpc` (`ZNet.cs:335`, `SetUID` at `:382`), so Alice registers once
  per instance. [C]
- `RPC_RoutedRPC` deserialises the packet and handles/relays it; it **never checks `m_senderPeerID` against the
  connection the packet arrived on**, and on the server a target of `0` (Everybody) is relayed to every other peer.
  A client can therefore forge a sender id, and forge a message "from the server" to other players. This is why
  Wonderland intercepts ALICE traffic at `RPC_RoutedRPC` (where the real `ZRpc` is known) and never relays it, and
  why Alice also checks `sender == ZNet.GetServerPeer().m_uid`. [C]
- On the server, `ZNet.RPC_PeerInfo` calls `m_routedRpc.AddPeer(peer)` itself (`ZNet.cs:1167`), so by the time a
  Harmony postfix on it runs the peer is routable. The server's PeerInfo reaches the client before anything the
  postfix sends, over one ordered connection, so an Advertise cannot arrive before the client can handle routed RPCs. [C]
- `ZNet.GetServerPeer()` (`:2862`) returns the first ready peer on a client; `ZNetPeer.IsReady()` is `m_uid != 0`;
  `ZRoutedRpc.GetServerPeerID` is private and is just `m_peers[0].m_uid`. A `ZPackage` argument is serialised as
  `int length + bytes` (`ZRpc.Serialize`), read with `ReadPackage()`; `new ZPackage(bytes)` / `GetArray()` round-trip. [C]
- `ZRoutedRpc.Everybody` is a `const` since 1.0: never reference a pre-1.0 compiled ServerSync (refcheck reports it).

## 2. Containers (`Container.cs`, `Inventory.cs`, `InventoryGui.cs`, `InventoryGrid.cs`)

- `Container.Awake` (`Container.cs:64`) builds `m_inventory = new Inventory(m_name, m_bkg, m_width, m_height)` from the
  **public** `m_width`/`m_height` fields. `UpdateRows()` (`:188`) sets the height to `max(m_height, lowest occupied row
  + 1)` after every `Load()` - it never shrinks below `m_height`. **Setting `m_height` in an Awake prefix therefore
  gives the full grown grid from the first frame**, empty or not. This is what Alice's `ContainerSpecs` does. [C]
- `Inventory.Load` (`Inventory.cs:868`) -> private `AddItem(int prefabHash, ...)` (`:1051`): `Clear()` first; unknown
  prefab dropped (`:1058`); position test `:43-46` - `x >= m_width` dropped, `y >= m_height` kept because Load passes
  `skipValidPositionCheck = true`; stack clamped to `m_maxStackSize` (`:1073`); an occupied cell merges and the remainder is
  lost (`:52-65`); `ResetVariantIfInvalid()` (`:1078`). `m_width` is private, set only at `:31`/`:1093`. [C]
- **Write-back**: `Container.OnContainerChanged` -> `Save()` writes the whole in-memory inventory whenever
  `!m_loading && IsOwner()` (`Container.cs:462-477`). Triggers: GUI moves, both StackAll/TakeAll responses (they end in
  `Changed()` even when nothing moved), `OnDestroyed`. **Owning or opening alone never writes the blob** (open writes only
  `s_inUse`). So a vanilla client that has truncated/clamped an enlarged chest in memory loses the excess only when
  something then changes the chest. [C]
- Open handshake (`Container.cs:310-333`): `Interact` -> `InvokeRPC("RPC_RequestOpen", playerID)` to the ZDO's **owner**
  (`ZNetView.InvokeRPC` targets `m_zdo.GetOwner()`). The owner: not owner => nothing at all; in use => `OpenResponse(false)`;
  `!CheckAccess` => false; else `ForceSendZDO(uid, id)` **then** `SetOwner(uid)`, `OpenResponse(true)`. The requester's
  `RPC_OpenResponse` calls `InventoryGui.Show`. A request aimed at an owner with no live instance is dropped silently:
  the "press E twice" case. [C]
- Registered container RPC names (`:75-81`): `RPC_RequestOpen`, `RPC_OpenResponse`, `RPC_RequestStack`, `RPC_StackResponse`,
  `RPC_RequestTakeAll`, `RPC_TakeAllResponse`, `RPC_Discovered`. "Take all" is only called from `TombStone.cs`; **1.0.17 has no
  stack-to-nearby-containers feature** (only hold-Use `StackAll` on one container). For an "enhanced chest" veto only
  `RPC_RequestOpen` and `RPC_RequestStack` matter. [C]
- Privacy is **prefab data**: `m_privacy` (Public/Private/Group) and `m_checkGuardStone` on the prefab's `Container`
  (`:26,28`). `CheckAccess` (`:266`): Public => true; Private => ZDO long `creator` == player id; Group => false for
  everyone. Wards are only consulted when `m_checkGuardStone`, **client-side**, and not re-checked in RPC handlers. [C]
- `InventoryGui` shows the container panel only while the client is the **owner** (`:708`). The grid (`InventoryGrid.UpdateGui`
  `:245`) rebuilds when width/height change, laid out centred in its own rect (overflow is symmetric), element index
  `y*width + x`. No hard-coded 8 anywhere; only height drives the rect (`:405`). A wider-than-prefab container overflows
  both sides - cosmetic, per-prefab. A container that opens at 4x4 and never gets set to its size has no cells. [C]/[I]
- **Stack limits**: `m_maxStackSize` is read directly in `Inventory.cs` at 56, 99, 106, 116/168, 539, 541, 551, 975, 993,
  1073 and a handful of `ItemDrop`/`InventoryGui` places. Scoping a larger limit to one `Inventory` instance is feasible
  with patches on private `AddItem(ItemData,int,int,int,bool)` (`:40`), `FindFreeStackItem` (`:547`), `FindFreeStackSpace`
  (`:534`), `CanAddItem(ItemData,int)` (`:93`) and the loader `AddItem(int,int,float,...)` (`:1051`). `m_shared` is shared by
  every inventory (a class reference copied by `Clone`), so the limit must key on `this`. An oversize stack moved into an
  empty slot is copied unclamped (`:67-75,130-137`) and re-clamped on the player's next `Load`. [C]/[I]

## 3. Crafting, upgrading, building (`InventoryGui.cs`, `Player.cs`, `Recipe.cs`)

- **Craft**: `UpdateRecipe` (`InventoryGui.cs:594`) each frame -> `player.HaveRequirements(recipe, discover:false, quality, mult)`
  (`:1564`) -> `m_craftButton.interactable`. `OnCraftPressed` (`:2055`) consumes **nothing**: it caches
  `m_craftRecipe`/`m_craftUpgradeItem`/`m_multiCrafting`, checks `CanAddItem` and upgrader slots, sets `m_craftTimer = 0`.
  The timer (`:1634`) ends in `DoCrafting` (`:1782`), which **re-checks** `HaveRequirements` (`:1799`, a silent `return` when
  short), adds the result (`:1864/1892/1897`), and only then consumes: `RemoveItem(singleReqItem...)` (`:1906`, OnlyOne
  recipes) or `player.ConsumeResources(m_craftRecipe.m_resources, quality, -1, multiplier)` (`:1910`). Cancel (`:2014`),
  `Hide()` (`:1067`) and leaving station range reset the timer at no cost. [C]
- Signatures: `bool Player.HaveRequirements(Recipe, bool discover, int qualityLevel, int amount = 1)` (`Player.cs:2719`) ->
  private `HaveRequirementItems(Recipe piece, bool discover, int qualityLevel, int amount = 1)` (`:2743`);
  `bool HaveRequirements(Piece, RequirementMode)` (`:2827`); `void ConsumeResources(Piece.Requirement[], int qualityLevel,
  int itemQuality = -1, int multiplier = 1)` (`:2883`, callers `InventoryGui.cs:1910` and `Player.cs:1396` only);
  `GetFirstRequiredItem` (`:2801`, sole caller `Recipe.GetAmount` `Recipe.cs:47`). Counting uses
  `Inventory.CountItems(name, quality = -1, matchWorldLevel = true)` (`:419`): world-level and quality semantics must be
  mirrored (`Inventory.cs:376,424`; `Player.cs:2774-2781`). [C]
- Display: `public static bool InventoryGui.SetupRequirement(Transform, Piece.Requirement, Player, bool craft, int quality,
  int craftMultiplier = 1)` (`:1736`) rewrites `res_amount` (the **needed** amount only), name and tooltip every call and runs
  every frame (`:1682`, `Hud.cs:1539` for build). A postfix can append "(+N in chests)" and recolour. [C]
- Upgrade: quality = `m_craftUpgradeItem.m_quality + 1` (`:1504,1788,2067`); multiplier 1. Row/consume filter is identical at
  `InventoryGui.cs:1655/1666` and `Player.cs:2749/2807/2888`: a row counts iff `(station == null || station.m_upgrader ==
  req.m_upgraderResource) && (station != null || !req.m_upgraderResource)`. [C]
- Build: `UpdatePlacement` (`Player.cs:1259`) -> `if (m_noPlacementCost || HaveRequirements(piece, CanBuild))` (`:1388`) ->
  `TryPlacePiece` -> `PlacePiece` -> **after** placing, `ConsumeResources(piece.m_resources, 0)` (`:1394-1396`) unless the free-build
  key is set. Placement is instant, so a server round trip cannot sit inside it: building from chests must **fetch ahead**.
  The CanBuild test uses `requirement.m_amount` via `CountItems` (`:2873`). [C]
- Pitfalls: do not patch `Inventory.CountItems/HaveItem/RemoveItem` (smelters, fireplaces, doors, stores, offering bowl, cooking
  share them). `HaveRequirements(Recipe, discover:true)` runs per unknown recipe on **every inventory change**
  (`Player.cs:5338`): skip `discover`, cache chest totals. Every player-inventory Add/Remove fires `OnInventoryChanged`
  (recipe rescan, ghost rebuild, pickup stats): batch moves. `OnlyOne` recipes throw a `NullReferenceException` in
  `Recipe.GetAmount` when nothing matches (`Recipe.cs:55`). [C]

## 4. Ground-item ownership and pickup (`ItemDrop.cs`, `Humanoid.cs`, `ZDO.cs`, `ZDOMan.cs`)

- `Humanoid.Pickup` (`:608-668`): `CanPickup` -> add to inventory -> `ZNetScene.Destroy` (queued DestroyZDO). The server learns of a pickup
  one trip late and cannot veto it. `CanPickup` is `m_nview.IsOwner()` after a 0.5 s spawn delay. [C]
- A client can hand an item it owns to the server: `ZDO.SetOwner(long)` is public and unchecked; on a client it calls
  `ZDOMan.ClientChanged`, queueing the ZDO for the next send (`ZDO.cs:1373-1380`, `588-596`). The server applies an owner
  field from a packet whose DataRevision is newer, unconditionally (`ZDOMan.cs:1172-1197`). The server id is
  `ZNet.instance.GetServerPeer().m_uid`. A non-owner client does not simulate the item. [C]
- It will **not stay** with the server for long: the dedicated server's reference position is far away, so `ReleaseNearbyZDOS` hands a
  persistent ZDO near a player back to that player within ~2 s (`ZDOMan.cs:967-992`). Fine for a move the server makes in the
  same frame; not a parking place. [I]

## 5. Statistics and skills

- Per-character, across **all worlds**: `PlayerProfile.m_playerStats` (`PlayerProfile.cs:31-86`), bucket 0 = raw, indexed by `PlayerStatType`
  (205 values, `PlayerStatType.cs`). So anything reported must be a delta from a baseline. Read with
  `Game.instance.GetPlayerProfile().GetStat(PlayerStatType)` (`Game.cs:955`), but `CanGetAchievements` is false on a modded
  client, so read the raw bucket `profile.m_playerStats[0][stat]`. [C]
- Useful stats: `EnemyKills`, `EnemyKillsLastHits`, `BossKills`, `BossLastHits`, `Crafts`, `Upgrades`, `CraftsOrUpgrades`, `Builds`,
  `BuiltPieces`, `TreeChops`, `Tree`, `Deaths`, `DistanceTraveled/Walk/Run/Sail`, `ItemsPickedUp`. `*LastHits` are raised in `Character.OnDeath` on the machine whose local
  player landed the last hit, owner or not (`Character.cs:2917-2923`; corrected 2026-10-11, this line used to say owner-only). `EnemyKills`/`BossKills` are raised by `RPC_RegisterKill` for
  EVERY attacker credited (`Game.cs:1082`). Stats are never sent to the server by the game. [C]
- Skills: `Player.m_localPlayer.GetSkills().GetSkillList()` -> `Skills.Skill` (`m_info.m_skill`, `m_level`); no built-in "top skill".
  Skills are not in any ZDO, so the server cannot read them. Do not call the private `GetSkill` for a type that is not present: it inserts an entry. [C]

## 6. Wards (`PrivateArea.cs`)

ZDO layout (all keys `GetStableHashCode`): int `enabled`; long `creator`; string `creatorName`; int `permitted` = N, then long `pu_id`+i and string
`pu_name`+i (id 0 skipped). Covered = `Utils.DistanceXZ(ward, point) < m_radius + radius` (XZ only, strict); `m_radius` is **prefab** data
(`ZNetScene.instance.GetPrefab(hash).GetComponent<PrivateArea>().m_radius`). Access (normal mode) = no *enabled* ward covers the point, or any
covering enabled ward has `creator == id` or `id` in its permitted list. A disabled ward protects nothing. A `m_enabledByDefault` ward only
writes `enabled` once an owner instantiates it, so a ZDO-only server also reads the prefab flag. Player id = the character ZDO's `playerID`
(`ZNetPeer.m_characterID` -> `GetLong(ZDOVars.s_playerID)`); `ZNetPeer.m_playerID` appears never to be filled. Enforcement is client-side. [C]/[I]

## 7. Boss defeat

`Character.OnDeath` (`Character.cs:2987`) calls `ZoneSystem.SetGlobalKey(m_defeatSetGlobalKey)` on the creature owner's client: a routed RPC `SetGlobalKey` to the
server (server handler `RPC_SetGlobalKey(long sender, string name)`), sent immediately, while the boss ZDO's destroy is only flushed at frame end on the same ordered
connection - so the server very likely still holds the boss ZDO (health 0, last synced position) when the key arrives. [C]/[I]
**Kills are NOT visible to the server** (corrected 2026-10-11; an earlier version of this note said they were): `Character.OnDeath` (`Character.cs:2938-2953`) runs on the
creature's owner; for the attacker who is the local player on that machine it calls `Game.instance.RPC_RegisterKill(0L, ...)` directly (`:2946`, no network), and only for every
OTHER attacker does it send the routed RPC `RPC_RegisterKill(enemyName, bossNumber, modifiers, attackers, cheatsUsed)` through the server (`:2951`, `Game.cs:1068`). `RPC_RegisterKill`
raises `PlayerStatType.EnemyKills` / `BossKills` for every attacker credited (`Game.cs:1082`) and `IncrementStatEnemy` per creature name. `EnemyKillsLastHits` / `BossLastHits` are
raised in `OnDeath` on whichever machine's local player landed the last hit (`:2922`). [C]

## 8. Hover, input, messages

`Fireplace.GetHoverText()` is public; a `Smelter` binds the private `OnHoverAddFuel`/`OnHoverAddOre`/`OnHoverEmptyOre` to its `Switch` components in `Awake`
(`Smelter.cs:100-113`, `:621-644`). `Player.GetHoverObject()` is public (`Player.cs:4395`). `Player.TakeInput()` (`:2667`, protected) is false in chat, console, any menu,
the inventory, a loading screen, dead or teleporting. `Character.Message(MessageHud.MessageType, string, int amount = 0, Sprite icon = null, bool log = false)`
(`Character.cs:3784`). `InventoryGui.IsContainerOpen()`, static `IsVisible()`, `Show(Container, int)`, `Hide()`. `Localization` is in `assembly_guiutils`. [C]

## 9. Observed in a running game (2026-10-11, the live-test rig `tests/e2e`; [L] = seen live, not read from code)

Alice 0.12.0 against a real Wonderland 1.12.0 dedicated server (Valheim 1.0.17, enforcement ON, the test character NOT an admin), one unattended headless client. Each line is
something the code reading did not (or could not) tell, or that turned out different. The full log of the runs is `HANDOFF.md` section 12.

- **The link comes up at once.** The server's Advertise reaches a joining client in the first moments; the Welcome was `Active` 0.0 s after the world scene settled, every offered feature
  granted, the container size table (18 prefabs) in the Welcome. Enforcement did not kick: Alice's two routed RPCs pass, and the driver plugin (no RPCs) is invisible to it. [L]
- **A new chest is full-sized from its first frame** (M1-5): `Container.Awake` runs after the ZDO exists, so the prefix's `HeightFor` finds the prefab hash; an empty `piece_chest_wood`
  is 4 rows (vanilla 2) before anything is put in it. [L]
- **Timings.** Vacuum hand-over (drop 7 m from the player, chest within 15 m, chest holds the item): in the chest after 0.9-1.2 s with one offer answered and one nudge sent;
  a pile of 20 stacks: 2.1-2.4 s (answers of 16 + 4); the server's own claim path for the same drop: 3.4 s with offers off, 10.6 s for a stack within 2.75 m of a player whose
  bag is full; a chest the SERVER owns opens 0.6-0.7 s after E through Alice's escalation; the whole link switched off and on again links by itself after 3.8 s;
  a craft from chests with the default timer takes about 2.0 s. [L]
- **Vanilla hands server-owned persistent ZDOs to the nearest player within about 2 s** (`ZDOMan.ReleaseNearbyZDOS`, every 2 s). For `OpenWatch` that means the chest can become the
  player's BETWEEN the lost press and Alice's 0.6 s check: the old code then gave up ("vanilla ran locally") and the player had to press E again. Fixed: when the chest is ours at that
  point and nobody has answered (an owner always answers), Alice repeats the vanilla request herself. The escalation is rate-limited per chest (5 s, by design; the log says when it holds back). [L]
- **A kiln has no fuel half.** `charcoal_kiln` is a `Smelter` with `m_fuelItem == null`: its hover callback `OnHoverAddFuel` would throw, the server's production supply never feeds it
  fuel, and its only input is wood (the "ore" switch). Alice used to show a fuel key, a fuel switch and "fuel: by hand" on kilns and count a kiln with its wood off but "fuel" on as ON.
  Fixed (`StationLogic.HasFuelHalf/HasOreHalf`). A fire (`fire_pit`) has no ore half. [L]
- **A workbench refuses use without a roof** (`CraftingStation.m_craftRequireRoof`, `CheckUsable`) and its use distance is measured to the station's ROOT position
  (`InUseDistance`: `< m_useDistance` = 2 m), not to its collider; a character standing against the bench's long side is pushed out of range by physics. [L]
- **`Inventory.AddItem(GameObject prefab, int amount)` adds at most ONE stack** (the amount is capped at `m_maxStackSize`): adding 60 wood in one call adds 50. [L]
- **`-nographics` clients never call `OnGUI`**: Alice's IMGUI windows (sharing, production panel, chest settings) cannot draw there; their logic (modality, requests, the input claim raised
  from `Update`) still runs and was exercised. Drawing needs a graphics client (`run-alice-e2e.sh --graphics`). [L]
- **Hover and input seams.** A key pressed in the same frame the hover target is set is read before the game's hover pipeline has updated (`Player.m_hovering`), and Alice rightly ignores it;
  the target must be taken first. Trivial getters (`Player.GetHoverObject`) are not patched in the rig: Mono may inline them. [L]
- **Server rate limits seen** (they answer `RateLimited`, shown as "slow down"): area switch 1 s, single station switch 0.1 s, station query 0.25 s, open-container 0.5 s,
  stats report 24 s with `BarrkBotReportMinSeconds = 30`. [L]
- **Stats.** `PlayerStatType.CraftsOrUpgrades` rose by exactly the crafts made and `Builds` by exactly the pieces placed; the server's `barrkbot_wonderland_reported.json` row
  matched both to the unit, carried the top skill ("Crafting 1"), and was gone ten seconds after the player's "no". [L]

## 10. What the menus ask before they draw (Valheim 1.0.32, read 2026-12-06 for Alice 0.14.1)

Paths are in `libs-Tools/Decompiled_1.0.32/assembly_valheim/`. Everything in this section is [C] from the C# decompile; none of it was seen in a running game.

- **The crafting list is drawn from one answer per recipe, taken when the list is built.** `InventoryGui.UpdateRecipeList` (`InventoryGui.cs:1166`) calls
  `Player.HaveRequirements(recipe, discover: false, 1)` per recipe on the craft tab (`:1181`) and `(..., tempItem.m_quality + 1)` per owned item on the upgrade tab (`:1222`), and
  passes it to `AddRecipeToList(player, recipe, item, canCraft)` (`:1352`). `canCraft == false` greys the icon (`new Color(1, 0, 1, 0)`, `:1360`) and the name
  (`0.66` grey, `:1368`); it is stored in the private struct `RecipeDataPair.CanCraft` (`:18-35`), whose only reader is the sort (`byCraftable`, `:1330`): craftable entries first.
- **The list is rebuilt only by `UpdateCraftingPanel`** (`:1122`): from `Show` via `SetupCrafting` (`:1058`, `:1117`), after a drop outside (`:872`), after an item is placed in a
  grid (`:954`), at the end of `DoCrafting` (`:1930`), after a repair (`:2131`) and on either tab press (`:2583`, `:2591`). Not on a timer, and not when a chest changes.
- **`InventoryGui.IsVisible()` is false while the list is first built.** `IsVisible()` is `m_hiddenFrames <= 1` (`:1031-1038`); `Update` raises `m_hiddenFrames` every frame the
  window is hidden (`:518`); `Show` calls `SetupCrafting()` at `:1058` and only then sets `m_hiddenFrames = 0` at `:1061`. A patch that answers only when `IsVisible()` therefore
  answers the craft button (`UpdateRecipe`, every visible frame, `:1572`) and not the list built on opening. This was Alice's bug until 0.14.1.
- **The list rebuilt after a craft runs inside `DoCrafting`** (`:1930`), after vanilla's re-check (`:1807`) and the consumption (`:1927`).
- **The build menu is `BuildUi`** (`Hud.m_buildUi`, opened by `Hud.TogglePieceSelection` -> `BuildUi.OpenBuildMenu`, `Hud.cs:1412-1423`, `BuildUi.cs:649`). Each piece is a
  `BuildUiPieceButton`; its icon is coloured in `UpdateRequirements()` (`BuildUiPieceButton.cs:104-108`): white when `Player.HaveRequirements(Piece, RequirementMode.CanBuild)`,
  else `s_desaturated` (`new Color(1, 1, 0, 0.75)`). `UpdateRequirements` has ONE caller, `Setup` (`:82-91`), which `BuildUi.UpdatePieceButtons` (`BuildUi.cs:388-431`) calls
  per button when it builds the button list: on opening, on a tab, tag or search change, and when the count of available pieces changes (`BuildUi.Update`, `:193`). Not per frame.
- **The HUD still keeps the old 15 x 6 icon grid** (`Hud.UpdatePieceList`, `Hud.cs:1210`, run while the build menu is open, `:1458`): `UpdatePieceBuildStatus` (`:1374`, one icon
  per frame) and `UpdatePieceBuildStatusAll` (`:1393`) colour its icons from the same `HaveRequirements(piece, CanBuild)`, unavailable = `s_colorRedBlueZeroAlpha` (`:360`).
  Whether that grid is still on screen in 1.0.32 was not established; Alice hooks both.
- **The icon colours are not ordinary tints** (two different "unavailable" colours with odd channels and alphas: the icon material reads the channels). Alice therefore never
  sets an icon colour of its own; it only changes vanilla's answer, so vanilla picks white.
- **`Player.HaveRequirements(Piece, CanBuild)` has exactly four callers**: the three icon methods above and the click, `Player.UpdatePlacement` (`Player.cs:1390`). The click must
  stay exact (bag, or bag + a granted reservation): `PlacePiece` consumes afterwards, and a yes with no reservation behind it would place the piece for the bag's part only.
  `PieceTable.UpdateAvailable` asks `CanAlmostBuild` only when `hideUnavailable`, which `Player.UpdateAvailablePiecesList` always passes as `false` (`Player.cs:5409`, the constant at `:298`):
  no piece is ever hidden for lack of materials.
- **What is listed at all is progression, not materials.** A recipe is in the list when it is known and its station is at hand (`Player.GetAvailableRecipes`, `Player.cs:5585-5610`); a
  piece when it is in `m_knownRecipes`. Both are learned from materials the player has picked up (`m_knownMaterial`, `UpdateKnownRecipesList`, `:5369`). A material that has only ever
  sat in a chest teaches nothing, so Alice neither lists nor crafts such a recipe.

## 11. Seen in a running game, 2026-12-06 (Alice 0.14.1, Valheim 1.0.32, the live-test rig on Windows; [L] = seen live)

Runs `20261206-062001` (with Wonderland 1.12.11), `-064415`, `-064752` and `-065417` under `%USERPROFILE%/valheim-testbed/autotest-alice/runs/`. A headless client: what the game was told and what it set, not pixels.

- **The crafting list as `InventoryGui.Show` builds it shows a chest-covered recipe as craftable**: `RecipeDataPair.CanCraft` true, the name in Alice's blue, no uncraftable entry above it, the craft button live. One short in the chests: `CanCraft` false, the game's grey, button dead. The bag paying alone: white. [L]
- **The list rebuilt from inside `DoCrafting`** (after a craft the bag paid for, no reservation) shows the chests too: at that moment the list scope is open, `CraftSession.InDoCrafting` is true, the bag holds 0 of each material and the entry is craftable and blue. The same after a press on the Craft tab and after closing and reopening. [L]
- **The build menu opens on a headless client** (`BuildUi.OpenBuildMenu`, 53 piece buttons). With an empty bag and wood only in chests, a wood piece's `BuildUiPieceButton.m_icon.color` is white; a piece needing stone keeps `s_desaturated`. `Player.HaveRequirements(piece, CanBuild)` asked from outside the menu's drawing code stays false for a piece nothing is reserved for, before and after the menu draws. The old HUD grid holds 90 icons for the 30 pieces of the current category. [L]
- **A chest this client owns answers the press inside `Container.Interact`**: `InvokeRPC("RPC_RequestOpen")` to oneself runs at once, `RPC_OpenResponse` and `InventoryGui.Show(container)` included, before `Interact` returns. A Harmony POSTFIX on `Interact` therefore runs after the answer. Alice's `OpenWatch.Begin` is such a postfix, so its `Responded` flag is never set for an owned chest; the watch ends only when a later `Update` sees the container window open. [L]
- **So a chest opened and closed within one frame is reopened by Alice 0.6 s later** ("the chest became ours after the press went unanswered; repeating the open"). A player cannot do that by hand; the rig's step K03 did, until it was changed to leave the chest open for five frames. Not fixed in 0.14.1 (out of scope); the fix would be to start the watch in a prefix. [L]
- **`InventoryGui.Show(null)` (a workbench) while a container window is open drops the container without `SetInUse(false)`**: `m_currentContainer = container` at `InventoryGui.cs:1060` simply overwrites it. Vanilla cannot reach this (the open inventory blocks the Use key); after the reopen above it left the chest with `m_inUse` true and ZDO `inUse` 1 for the rest of the session, and Alice's `ChestStock.Usable` rightly left it out. That, not the menu code, greyed the recipe in two runs. [L]
- **Live fish are `ItemDrop`s** and are in `ItemDrop.s_instances` like any loose stack; a count of loose stacks near water changes by itself. [L]

## 12. Beehives, bag rows and the chest window (Valheim 1.0.32, 2026-12-11, Alice 0.15.0)

The facts are in the shared sheet `libs-Tools/BEEHIVE-BAG-ROWS-AND-CHEST-WINDOW-FACTS.md` (one copy, so it cannot drift). What Alice adds on top:

- `HiveBiomes` only turns `Beehive.CheckBiome`'s no into a yes, only while linked, and only for a hive that makes Honey.
- `TidyChests` treats a chest as grown only if the server's size table lists it; gaps close only on a chest this player OWNS, through the game's own `Changed`.
- `ChestWindow` touches the panel only while it has the size the game gave it, and lets go when another mod changes it.
- `BagRows` waits while the inventory screen is open, and never calls `SetInventorySize` with fewer rows than the character has.
- [L] VikingOS 0.12.0 with four pieces worn: 4 -> 6 -> 9 rows, 13 of 13 items, all still worn (run 20261211-095232). Not covered: Wings, Jewelcrafting and
  backpack slots, a death with gear worn.
