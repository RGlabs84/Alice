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
