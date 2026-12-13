# Alice - design, and what changed when it was built

*Alice in Wonderland: **Alice** is the optional client mod, **Wonderland** is the server mod.*

> Written 2026-10-10. Below the "as built" section is the design as first written (2026-10-08), **unchanged**. It calls the
> client mod "Wonderland Companion", the RPCs "WLC_*" and the config section "19 - Companion". The built names are
> **Alice**, **ALICE_S2C / ALICE_C2S** and **20 - Alice Link**. Where the old text disagrees with this section, this section wins.
> The facts the build leaned on are in [VERIFIED-CLIENT-FACTS.md](VERIFIED-CLIENT-FACTS.md); the wire contract is `Protocol/`.

## As built: the ground rule

**Wonderland works with and without Alice** (the owner, 2026-10-10). Alice only complements the server. So: no Alice, no Hello, or a failed
handshake leaves today's behaviour untouched; every Alice-only piece of server state is additive and defaults to today's behaviour (a
station nobody has switched is `StationFlags.All`); a server whose Alice section is off never advertises. Console players (Xbox,
PlayStation, Switch) are never advertised to. Alice lets a player *see* or *switch* what the server already does.

## As built: what differs from the design below

| The design said | As built | Why |
|---|---|---|
| "Companion", `WonderlandCompanion.dll`, five `WLC_*` hashes | **Alice**, `Alice.dll`, GUID `wubarrk.alice`, **two** routed RPC names: `ALICE_S2C`, `ALICE_C2S`, one framed message kind byte inside | A smaller surface for enforcement; new features never need a new hash |
| `Shared/CompanionProtocol.cs` inside the Wonderland repo | `ALICE/Protocol/*.cs` is canonical; `Wonderland.csproj` links `..\ALICE\Protocol\*.cs` | Two sibling repos; one file both compile cannot drift. No game/Unity types in it, so `tests/LinkTests` runs on plain .NET |
| Server registers handlers and relies on the enforcement's "registered hash" allowance | The server consumes ALICE traffic in a **prefix on the private `ZRoutedRpc.RPC_RoutedRPC`**, using the real connection (`ZNet.GetPeer(rpc)`), ignoring `m_senderPeerID`, returning false so it is never relayed | Vanilla trusts the sender id in the packet and relays target 0 to everyone: a client could forge a message "from the server" (and, in existing enforcement, get a victim kicked). Same hook fixes both |
| Config section `19 - Companion` | `20 - Alice Link` | 19 is Plant & Terrain Guard |
| Hover keys `[Shift+E]` / `[Shift+R]`, panel | `H` switch, `Shift+H` fuel, `Ctrl+H` ore (all rebindable); the key sends a **Toggle** bit, not "the opposite of what I last saw" | Shift+E is vanilla alt-interact; a toggle cannot go stale |
| Reply shapes unspecified | Written into `Protocol/LinkProtocol.cs` above `enum Op` | Shared reference for both sessions |
| Server half in this repo | Server half owned by the Wonderland session (the owner approved), milestone 1 first | One owner per repo |
| Welcome sent once | Welcome is re-sent when the negotiated feature set changes; a later Welcome **replaces** client state; params-only changes are `Push Config` | Admin edits the cfg while players are connected |

## As built: findings that change the later phases

1. **Kills can NOT be server-measured** (CORRECTED 2026-10-11 by the server session; this item used to say the opposite). `Character.OnDeath`
   (`Character.cs:2938-2953`) runs on the creature's OWNER and, for the attacker who is the local player on that machine, makes a LOCAL call
   `Game.instance.RPC_RegisterKill(0L, ...)` - no network at all; only for every OTHER attacker does it send the routed RPC through the server. Creatures are
   owned by a nearby player's client, so a solo player's every kill never touches the wire, and a server counter would rank players by who happened to own the
   creature. The creature's ZDO is no better (the owner destroys it right after `OnDeath`). So kills are a **player-reported** figure (section 8.5): the raw
   `PlayerStatType.EnemyKills` / `BossKills` counters, which `RPC_RegisterKill` raises for every attacker credited, ride in the reported file with crafts, builds,
   trees and the top skill - opt-in, the player's own word, never in a server-measured file.
2. **There is no stack-to-nearby feature in 1.0.17**, and "take all" is tombstones only. An enhanced-chest veto for non-Alice peers needs
   only `RPC_RequestOpen` and `RPC_RequestStack`. A vanilla client writes a chest back only when something changes it (GUI move, a
   StackAll response, destroy), never on owning or opening alone.
3. **Crafting and building from chests: ESCROW ONLY, NO TOP-UP** (the owner: "a must have, no top up"). The server holds the missing materials in escrow
   (`CraftReserve`); **nothing is ever put in the player's bag**. Vanilla's check is told bag + escrow is enough (`HaveRequirementItems` /
   `HaveRequirements(Piece)` postfixes). When vanilla later calls `Player.ConsumeResources`, a prefix removes ONLY the bag's share (requirement minus
   what escrow holds), skips vanilla, and settles the ticket: `CraftCommit` if the bag's share was really consumed, `CraftCancel` (refund) in every other
   case. This replaced the first design (inject the reserved items into the bag at timer end), which was a momentary top-up and could not craft with a
   nearly full bag. Bag-first: if the bag alone already pays, the ticket is cancelled and vanilla consumes as always.
   *Crafting:* reserve at press (`OnCraftPressed` postfix), the craft timer is held at zero until the server answers, `DoCrafting` re-checks against bag +
   escrow; a ticket vanilla did not consume (no room for the result, an exception) is cancelled in the finalizer.
   *Building:* placement is instant, so the reservation is taken AHEAD of the click: while a piece is selected and the bag lacks materials the chests hold,
   `BuildSession` keeps one placement's missing materials in escrow (current) and a second behind it (next, sized for the bag after the current one),
   renews a ticket ~15 s before expiry by reserving the replacement first, and returns everything when the piece changes or the hammer is put away (5 s grace).
   The click needs no network. Pure arithmetic is in `Crafting/EscrowMath.cs`, unit-tested exhaustively: bag share + escrow share = the requirement exactly.
4. **The reserve reply echoes what it took** (`Taken`), and Alice cancels on any mismatch: a server that took less would let the client consume less than the
   recipe costs; one that took more would lose the excess on commit.
5. **Handing a ground stack to the server is possible but not durable.** `ZDO.SetOwner(server)` is unchecked and public on a client, but vanilla gives a
   persistent ZDO back to a nearby player within ~2 s because the dedicated server's reference position is far away. The server must move the
   stack in the same frame it sees the hand-over (the existing `WasMovedThisFrame` machinery does).
6. **Server-side ward and privacy checks are reimplementable from ZDOs** (layout in VERIFIED-CLIENT-FACTS.md section 6), so `OpenContainer`, station
   switches and later `CraftReserve` can enforce them even though vanilla enforces them only on the client.
7. **Hardening after two independent reviews of the escrow flow** (2026-10-10; neither found a path that loses an item or tops one up - HANDOFF section 6
   lists everything they found and what was done). *One predicate decides every "yes":* `EscrowMath.BagShare` over the rows vanilla actually consumes is
   what the craft re-check, the build click and the consumption itself all apply, so a check can never pass on a ticket the consumption would then refuse
   (which would have placed a piece for the bag's part only). *The bag's share is removed item by item and measured*, so a listener on the inventory's change
   event that throws after a removal cannot leave a partial payment behind a full commit. *Game-update guard:* if `ConsumeResources` is ever called for the very
   requirement a live ticket was reserved for but with a different quality or multiplier, the first such call hands the tickets back and switches the feature off
   for the session (`Escrow.Disabled`) instead of silently making every credited craft or placement cost only the bag's part. *Late replies:* a reservation
   reply that arrives after `LinkClient`'s 6 s wait is recognised (the request id is kept for 60 s) and cancelled at once; each build slot carries a request token
   so a stale reply can neither clear a newer request's in-flight mark nor orphan a ticket; a piece must stay selected 0.5 s before anything is reserved; a renewal
   starts at min(15 s, lifetime/3); Commit/Cancel are resent every 1.5 s (idempotent on the server) for up to 45 s. *Crafts:* one that cannot finish inside the
   reservation (the upgrader timer is 8 s + 1 s per target quality, less skill) is declined up front; a press the chests can no longer cover ends the timer with a
   message instead of running it out in silence. *The one exposure no server can see:* the chests change at Commit, the crafted item exists only in the client until the
   game next writes the character (autosave every 30 minutes), so a crash in between would leave the chests short. It is the same exposure as moving the items by
   hand, and Alice narrows it: `SaveAfterChestCraft` (default on) asks the game to save the character 3-23 s after such a craft (`Crafting/ProfileSaver.cs`, timing in
   `Pacing.cs`). *Trust model:* Commit and Cancel are the client's word; a modified client could keep what it crafted and Cancel, and a Commit lost to a crash
   duplicates one craft's escrow share. That is documented in Wonderland's README; every failure of this design is a duplicate, never a loss.

8. **Vacuum cooperation as built (M3).** The design's section 5 stands with these refinements (full detail: `docs/M3-VACUUM-WIRE.md`, `../Wonderland/docs/ALICE-M3-SERVER-SEMANTICS.md`).
   *The owner decides, the server proves.* The server offers (`Push ReleaseOffer`, <= 16 stacks, only for stacks owned by a paired VacuumCoop peer that lie more than 2.75 m from its character); the owner's game judges each stack in the frame the push
   is handled and, if it releases, does exactly `ZDO.SetOwner(server)` + `ForceSendZDO` and answers with the ZDO's two revisions read AFTER that; the server moves a stack only when its own copy shows owner == server at revisions no older than
   the answer's (`ZDOMan.RPC_ZDOData` applies a client's owner change only when its `OwnerRevision` is strictly newer, so a stale or lying client simply produces no proof and nothing moves).
   *Refusal is not a road block.* `Player.AutoPickup` (`Player.cs:1743`) calls `RequestOwn()` on any non-owned, auto-pickup-eligible stack within 2 m of the player BEFORE it looks at bag room, so releasing inside that radius is pointless
   (the player's own game asks for it back); the client refuses within `m_autoPickupRange + 0.75 m` (`PlayerOnIt`). The server session corrected its first draft here: a refusal, a missing answer or a missing proof does NOT close the old claim path - the
   stack stays an ordinary stack for it - and only schedules the next OFFER (escalating 2/4/8/16/30 s for `PlayerOnIt`), because otherwise a player standing at a chest with a full bag would be worse off with Alice than without. Never both roads on one stack.
   *Per-chest settings* are a server-side record keyed by the chest's ZDOID (never written into the chest); `SetContainerPrefs` carries a field mask. *Nudge* (`ItemDrop.Awake` postfix, batched) only makes the server LOOK. *Toasts* are sent after the chest write, never from an offer.
   Alice changes nothing but a stack's owner; the item path that finally removes the ground stack is the server's existing, reviewed one (chest first, then destroy).
9. **UI as built.** The author's other mods use IMGUI in a shared gilt-frame theme (`libs-Tools/SharedUI/GiltFrameTheme.cs`, `UIFocus.cs`), compiled in with `Compile Include`; Alice's panel, chest settings and consent window do the same instead of building uGUI by hand.
   They are modal like the inventory (cursor freed, game input stopped by `UIFocus`, tokens raised from Update, never OnGUI), never coexist with a vanilla window, and close on the game menu (Esc), on link loss or on death.
10. **Player-reported stats as built (R2)** (`docs/R2-REPORTED-STATS-WIRE.md`). What only the client knows, as deltas of the game's own raw per-character counters (bucket `m_playerStats[0]`, which `PlayerProfile.IncrementStat` always updates): crafts, pieces built, trees felled
    (`Tree`, not `TreeChops`), boss last hits, kills, boss kills; plus the best skill and the skill sum. Kills are here because the server cannot count them (finding 1). Explicit consent per server, held as editable text in Alice's own config; baseline at link-up;
    the server answers `Ok` even for a report its plausibility caps drop; the server's export is off by default.

11. **Found by running it (2026-10-11, `tests/e2e`, HANDOFF section 12).** The first live runs against a real Wonderland 1.12.0 server (enforcement ON, a non-admin character, every item counted by the client and by the server's own ledger) confirmed the design where it could be reached - the handshake, the container table, production, escrow-only crafting and building with exact counts, the vacuum hand-over (0.9-1.2 s), the per-chest settings, the reported-stats file and the mid-session switches - and found three things the reading of the code had not: (a) vanilla hands a server-owned chest to the nearest player within about 2 s, so `OpenWatch` could see "the chest is ours" between the lost press and its 0.6 s check and give up; it now repeats the open itself (section 4.3 item 3 stands, with this refinement); (b) a kiln has no fuel half (its `Smelter.m_fuelItem` is null; the server feeds it only wood), so the fuel key, switch and "fuel by hand" note were wrong for kilns (`StationLogic.HasFuelHalf/HasOreHalf`); (c) a `-batchmode` player never calls `OnGUI`, so the windows can only be seen on a graphics client. Facts: `docs/VERIFIED-CLIENT-FACTS.md` section 9.
12. **A switch-off must tolerate what is already on the wire (found live, 2026-10-11, run 4; fixed on the server).** The server tells linked clients "go back to vanilla" with `Welcome(proto 0)`; Alice processes it in the same callback and sends nothing afterwards (every client-to-server message goes through `LinkClient.Request`, which returns false unless the link is Welcomed, and `Hello`, which only answers an Advertise). But a request she sent a moment BEFORE can still arrive after the server has switched off, and a server that then no longer owns the two Alice RPC hashes hands them to its vanilla enforcement, which throws a non-admin out for an unknown routed RPC: the live run saw the player kicked in the same second as the switch. A builder holding a piece plans every 0.2 s but only SENDS when a reservation is needed (the first one, the next one after each placement, a renewal about 15 s before a ticket expires): the live run was hit exactly when a renewal went out, and with a real round trip of 50-100 ms the window is that much wider, so an admin turning the link off would have kicked an active builder now and then. The rule for the server half (done by `wonderland-4d`): for 30 s after a switch-off, a peer that had a Welcome or an Advertise behind it has its two Alice hashes consumed silently (one log line, never a flag, never a kick); nothing else about enforcement changes, and after the window the same packet is judged exactly as before (the rig proves both halves on the fixed server: five switch-offs with a reservation held - one of which had a real packet cross the switch and was ignored, no kick - then one late packet that IS kicked). Alice-side, no change was needed or possible; the lesson for any future message pair is that the end of a session has to be defined for the packets that cross it.
13. **A false alarm worth keeping (V7, the vacuum race round of the live test, 2026-10-11).** The rig makes the character grab stacks at random WHILE the server hands a pile of thirty 5-stacks over, then counts bag + chest + ground on the client and the server's oracle ledger. The first version showed 1-3 stacks per round in the bag AND in the chest (+10, +15, +5, +10 wood of 600) and no late-pickup give-back line on the server, and looked like a real duplication window in the hand-over. It was the driver: the server destroys the stacks it moved in bursts, the game resets each dead object's `ZNetView` in the frame the destroy arrives but Unity removes the object only at the end of that frame, so a coroutine resumed after the network phase still finds it, and `Humanoid.Pickup` on such a ghost adds its items to the bag without any packet to the server (`ItemDrop.CanPickup` answers true for an invalid view). Vanilla never does this (`Player.AutoPickup` and `ItemDrop.Pickup` check `IsValid` first). Found by `wonderland-4d` reading the server log against the decompile; with the contender restricted to live stacks all four rounds are exact on both witnesses (25 dying objects per round seen and left alone). Alice's release needs no client-side guard: after `SetOwner(server)` the player's own pickup needs the ownership back first, and the server's late-pickup give-back is the net for the one real race. The lesson for any future driver: a test that reaches into the game must do only what the game's own input paths do.

## As built: milestones

| | Server (Wonderland session) | Client (this repo) | State 2026-10-10 |
|---|---|---|---|
| M1 | Link: advertise/hello/welcome, interception + sender fix, rate limit; `20 - Alice Link`; station prefs (`F`/`O` flags) and status; `OpenContainer`; container size table | `Protocol/` + tests (77 checks), `LinkClient`, station hover + hotkeys, container rows from the first frame, reliable open | Client built (0 warnings, refcheck OK); server being written **Run live 2026-10-11** (HANDOFF section 12): link, hover line, keys, grown chests, reliable open. |
| M2 | `CraftReserve` / `CraftCommit` / `CraftCancel` (+ `Purpose`, `Feature.BuildFromChests`), escrow journal, ward + privacy | Chest counts, escrow-only crafting AND building (`Crafting/*`) | Client built and reviewed twice (finding 7); server built in Wonderland 1.12.0 (escrow harness 56/56 on a headless server). **Neither half has run against a real client yet** **Run live 2026-10-11**: craft and build from chests with exact counts on the client and on the server's ledger; cancel, one-short, nearly full bag, link off mid-hold. |
| M3 | Vacuum release hand-over, `ContainerPrefs`, nudge, `VacuumMoved` | Release responder, nudge, toasts, per-chest settings window | **Built 2026-10-11 on both sides** (wire: `docs/M3-VACUUM-WIRE.md`; server harness 116/116 + three conservation soaks; client 323 tests). Never run against a real client **Run live 2026-10-11**: hand-over 0.9-1.2 s, pile of 20, claim-path fallback, nudge, toast, chest settings. |
| Panel | - (uses the existing station ops) | Production panel (`Ctrl+P`) | **Built 2026-10-11** (client only) **Run live 2026-10-11** (logic, modality, requests); drawing: see HANDOFF 12.6. |
| Fill (0.14.0) | - (uses the existing `CraftReserve` / `CraftCommit` / `CraftCancel`, a reservation with no station, centred on the player; the server logs it as purpose Craft) | Shift+E fills the hovered station slot: bag first, then chests; the game's own `RPC_AddOre` / `RPC_AddFuel` are sent FIRST, the bag and the reservation are paid only for units the station's ZDO shows (`Production/FillMath.cs` Settle, `StationFill.cs`) | **Built 2026-12-03** (client only, owner's request "shift+e on a production ... fill fully, whether in inventory or nearby chest"); 375 plain-.NET checks incl. the settle invariant. **Not run in a game yet.** Residual, vanilla-equal risk: a fire owned by ANOTHER player that a third feeder tops up in the same second can count that feeder's unit as Alice's (cap drop). A later protocol step could add `CraftPurpose.Feed` for the server's audit (needs the Wonderland session's ack). |
| M4 | Enhanced chests (columns, then container-scoped stacks) | Wide panel, scoped stack limit | **Dropped: the owner decided "never" on 2026-10-11** (highest risk; item loss was its failure mode) |
| R1/R2 | BarrkBOT: server-measured activity/base files (kills are NOT measurable by the server: finding 1) | Reported stats (kills, boss kills, crafts, builds, trees, boss last hits, skill), opt-in | Client R2 built 2026-10-11 (wire in `docs/R2-REPORTED-STATS-WIRE.md`); server R2 and R1 being built R2 **run live 2026-10-11**: report accepted, server file matched the game's counters, withdrawal removed the row. |

---

# The original design (2026-10-08, unchanged)

# Wonderland Companion — design for an optional client-side mod

Status: **design, nothing built.** Written 2026-10-08 against Wonderland 0.10.11 (this tree). Every server-side fact
below is taken from the code in this repository and the decompile citations already in its comments, except where
§12 says otherwise. The facts this design needs that the repository does not yet confirm, mostly about the vanilla
**client**, are listed in [§12 Verify before coding](#12-verify-before-coding). `libs-Tools` was not available when
this was written.

---

## 0. In one page

**What it is.** `WonderlandCompanion.dll`, an optional BepInEx plugin for PC players. A player who installs it on a
Wonderland server gets:

| Feature | What the companion player gets | What a vanilla player sees |
|---|---|---|
| **Containers** | Grown rows the moment a chest loads, empty or not, ship holds included. A chest that opens on the first press of E. A client that can never be the one that drops or clamps a stack. Optional *enhanced* chests: extra columns, then bigger stacks. | Exactly today: anchored rows. Enhanced chests (only if the admin turns them on) refuse to open for them, with a message saying why. |
| **Vacuum** | No 1 s settle hold on their own drops, so no pickup duplication. A pull within one round trip of a drop instead of up to `VacuumInterval`. Per-chest settings: vacuum on or off, a filter list, catch-all, radius. Toasts showing what went where. | Exactly today. |
| **Craft from containers** | Crafting, upgrading and later building use materials from chests in range. The requirement list shows `12 (+40 in chests)`. | Nothing. A vanilla client checks its own inventory before it sends anything, so this cannot work without the companion. |
| **Production** | Station status on hover (`ON · coal ✓ · copper from 2 chests`). A hotkey toggle in place of emotes. Separate fuel and ore switches per station, an allowed-input list, a reserve, a fill target and linked source chests. A panel listing every station nearby, with bulk on and off. | Emotes still work. Any station they have not set up a companion player for behaves exactly as today. |
| **BarrkBOT reporting** | Optionally shares their kills, crafts, builds and top skill with the Discord bot, labelled as reported by them. Asked once; nothing is sent without a yes. | **Everyone, console included, with nothing installed:** distance travelled, time sailing, biomes, boss fights, what the base has in stock, and whether the smelters are running. All server-measured, in new files, so the existing file is untouched. |

**The four rules everything else follows from:**

1. **Vanilla stays first-class.** Console and crossplay players cannot mod, so the companion is purely additive.
   Nothing a vanilla client experiences changes unless an admin opts in, and the one opt-in that affects them,
   enhanced chests, is per chest.
2. **The server stays the single writer of shared state.** The companion supplies UI, intent and presentation.
   Every change to a container or station is made by the server's existing engines, under their existing in-use,
   ownership and ledger rules. This is the main reason it is more reliable: the duplication and loss bugs this
   repository has fixed (0.8.0 smelter, 0.8.2 chest ownership, 0.8.4 pickup, 0.10.10 hull) all came from two machines
   writing one ZDO. A client-side craft-from-containers that takes ownership of chests would bring that class of bug
   back.
3. **It has to pass Wonderland's own vanilla enforcement.** The companion speaks only through routed RPCs that the
   server itself registers. It ships no ServerSync and no Jotunn, makes no custom ZRpc calls, changes no version
   string and adds no player sync keys. It stays silent until a server advertises support.
4. **The bot is never handed a client's word as a server fact.** `barrkbot_wonderland.json` stays 100%
   server-measured, as its notes promise. Client-reported figures live in their own file, carry `_reported` in their
   names, and exist only for players who opted in.

**Recommended build order** (cheapest, lowest risk and most visible first): Phase 0, protocol → Phase 1, production
management plus container reliability → Phase 2, craft from containers → Phase 3, vacuum cooperation plus build from
containers → Phase 4, enhanced chests (4a columns, 4b stacks). The server-measured BarrkBOT reporting (R1) needs no
companion and can ship before any of it. See [§10](#10-rollout).

---

## 1. Constraints the server already imposes

These are not choices. The current code forces each of them.

### 1.1 Mod enforcement (`Subsystems/Security/ModEnforcement*.cs`)

A non-admin client is kicked when it does any of the following:

| Trigger | Where | Consequence for the companion |
|---|---|---|
| Sends a ZRpc method that is not on `InitVanillaZRpcWhitelist` | `Patch_ZRpc_HandlePackage` | **No custom ZRpc, ever.** |
| Answers a probe: `ServerSync VersionCheck`, `RPC_Jotunn_*`, `ValheimPlus_VersionCheck`, `AzuAntiCheat_VersionCheck` (sent in the `RPC_PeerInfo` postfix) | `SendActiveModProbes` plus the trap table | **No ServerSync and no Jotunn.** The companion cannot use the `Shared/ServerSync.cs` that the server uses. Gameplay settings reach it through the handshake ([§3](#3-protocol)). |
| A version string that fails `IsVanillaVersionString` | `Patch_ZNet_RPC_PeerInfo` | Never touch `Version.GetVersionString()`. |
| A `ServerSyncedPlayerData` key that is not vanilla | `Patch_ZNet_RPC_ServerSyncedPlayerData` | No player sync keys. |
| A routed RPC hash that is not vanilla | `Patch_ZRoutedRpc_HandleRoutedRPC` → `IsVanillaRoutedRpc` | **The way in:** `IsVanillaRoutedRpc` accepts any hash in `ZRoutedRpc.instance.m_functions` ("dynamic resilience 1"). The server registers the companion's methods, so it never kicks a client for calling them. |

Two consequences shape the handshake:

- **Never speak first.** A companion that sent a hello to a 0.10.x server, which has enforcement but has not
  registered the companion's methods, would be **kicked**. So the server advertises first, and a companion that hears
  nothing stays silent for the whole session ([§3.2](#32-handshake)).
- **Always register, even when disabled.** If an admin turns the companion off, the server still registers the
  methods. It just stops advertising. Otherwise a stale client could get kicked for a hash that was registered last
  boot.

Players who run *other* mods with ServerSync or Jotunn are still kicked, as before. The companion is designed to be the
only mod a player needs on a Wonderland server. The README has to say so.

### 1.2 The server never has a live object (`Core/Data/ConnectedCharacters.cs`)

`Game.FixedUpdate` pins the dedicated server's reference position at (1e6, 0, 1e6), so the server never instantiates
a `Container`, `Smelter` or `Player`. That has three consequences:

- Every companion request is a **global** routed RPC (target ZDO `None`) and is handled at the ZDO layer, the same way
  every engine here already works. Nothing may target a `ZNetView` instance on the server.
- A routed RPC aimed at a ZDO the server owns is **dropped silently** (HANDOFF-0.8.0 §6). That is why a chest the
  server owns cannot be opened ("press E twice", HANDOFF-0.8.0 §5.2), and the companion's reliable open
  ([§4.3](#43-reliability-for-companion-players)) is built around it.
- **The server cannot write into a player's bag** (`ZdoInventoryIO` header: a character's inventory is never mirrored
  into its ZDO). Anything that has to end up in an inventory is added by the companion itself, or dropped as a ground
  item the vanilla way.

### 1.3 Ownership lessons already paid for

| Lesson | Source | How the companion design uses it |
|---|---|---|
| The server never takes ownership of a container a player might be using. `ZDO.Set` is not owner-gated and replicates without the claim. | `ZdoInventoryIO.Save` (0.8.2) | Server-side debits for crafting use exactly this write path. |
| The server never takes ownership of a station. It uses OwnerRpc, Direct or Skip. | `ProductionSupplyEngine` (0.8.0) | Station settings change *what* the engine feeds, never *how* it delivers. |
| A hand-over has to start at the client so its final packet is the last word. | `HullBorrow` (0.10.10) | The vacuum release ([§5.2](#52-owner-originated-hand-over-closes-the-pickup-duplication)) is the same pattern applied to ground stacks. |
| A claim on a client-owned stack can race that client's pickup. | `VacuumEngine` settle step (0.8.4); `ClaimEcho` (0.10.11) | With the companion, the owner releases the stack instead of the server claiming it, so there is no race. |
| A file only the server writes cannot lose a race. ZDO fields the owner rewrites can. | `SupplySwitch` | Station and container settings live in server-side files keyed by ZDOID. |
| `s_inUse` is the busy gate. Skip a busy container for the tick; do not retry. | `ZdoInventoryIO.IsBusy` | Debits skip containers that are in use and report them to the UI as "in use". |

### 1.4 Platform reality

Only BepInEx clients can run the companion: in practice Steam or Linux PC and Steam Deck. Xbox, PlayStation and
Switch 2 players stay on the vanilla path permanently, which is why rule 1 is non-negotiable and why enhanced chests
are opt-in per chest.

---

## 2. Architecture

```
            vanilla client ──(vanilla traffic only)──────────────┐
                                                                 ▼
 companion client ──(vanilla traffic + WLC_* routed RPCs)──► Wonderland server
   UI, intent, presentation                                  │
   reads replicated ZDOs for display                         ├─ Subsystems/Companion (new): protocol, peers, validation
   never writes a container it did not open by hand          ├─ existing engines: Vacuum, ProductionSupply, ContainerRows,
                                                             │  GridGrowth, Sort, ItemCache, ItemLedger, AuditLog
                                                             └─ new state files: ContainerPrefs, StationPrefs, Escrow journal
```

### 2.1 Where the code lives

**Recommendation: this repository, with a second project.**

```
Shared/CompanionProtocol.cs          ← compiled into BOTH projects: method names, op codes, codecs, version
Subsystems/Companion/*.cs            ← server side (Wonderland.csproj)
Companion/WonderlandCompanion.csproj ← client plugin, built against the CLIENT assemblies
Companion/src/**                     ← client side
Companion/HexiumDist/                ← its own manifest.json / README.md / CHANGELOG.md / icon
```

One shared protocol file is what stops the two sides drifting apart. `Wonderland.csproj` notes that the root copies
in `libs-Tools` are the **client** assembly set, so the companion project references those, and the server project
keeps its `1.0/server` references. The two DLLs ship as separate packages, and the server never depends on the
companion.

### 2.2 Client modules

| Module | Responsibility |
|---|---|
| `CompanionPlugin` | `[BepInPlugin("wubarrk.wonderland.companion", …)]`. Local-only config: keybinds, UI toggles, toast verbosity. No gameplay settings live here. |
| `Net/CompanionLink` | Registers the client's `WLC_*` handlers. Runs the handshake state machine **Dormant → Advertised → Welcomed**, correlates requests with timeouts, and resets on disconnect. Exposes `Active` and the server's capability block. |
| `Containers/` | Spec cache, lossless load, size application, reliable open, the container toolbar (prefs UI). |
| `Vacuum/` | Release responder, drop nudger, feedback (toasts, pull lines, radius ring). |
| `Crafting/` | Source scanner (reads container ZDOs in range), requirement UI patches, craft, upgrade and build flows. |
| `Production/` | Hover status line, hotkeys, the settings dialog for one station, the production panel. |
| `UI/` | A few shared widgets built from vanilla `InventoryGui` styles. No asset bundles in v1. |

**Dormancy is the safety net.** Every Harmony patch body starts with `if (!CompanionLink.Active) return;`, the
original runs, and the body is wrapped in try/catch. On a vanilla server, an older Wonderland or in singleplayer, the
companion is inert, and a bug in it can only fall back to vanilla behaviour.

### 2.3 Server modules (new `Subsystems/Companion/`)

| File | Responsibility |
|---|---|
| `CompanionSubsystem.cs` | `IWonderlandSubsystem`. Registers the `WLC_*` handlers in `OnWorldReady` (always, see §1.1), sends the advertise, drives timers. |
| `CompanionPeers.cs` | Peer uid → `{ protoVersion, clientVersion, features, tokenBucket, escrows }`. Cleared from the existing `ZNet.Disconnect` prefix (`ModEnforcementPatches.Patch_ZNet_Disconnect`). |
| `CompanionRequests.cs` | Op dispatch plus the validation pipeline ([§3.4](#34-validation-pipeline-every-request)). |
| `ContainerSpec.cs` | Effective width, height and stack multiplier **per container ZDO** ([§4.2](#42-containerspec-one-answer-to-how-big-is-this-chest)). |
| `ContainerPrefs.cs` | Per-chest settings (vacuum, craft source, supply source, enhanced flag). File-backed, keyed by ZDOID, pruned like `SupplySwitch`. |
| `StationPrefs.cs` | Grows out of `SupplySwitch` ([§7.3](#73-server-side-stationprefs-generalises-supplyswitch)). Migrates `Wonderland.SupplyOff.<world>.dat` on first load. |
| `CraftDebit.cs` | Plan, commit, escrow, refund ([§6](#6-craft-from-containers)). |
| `EscrowJournal.cs` | A crash-safe file of open escrows (`Wonderland.CompanionEscrow.<world>.dat`). Anything unresolved at boot goes to `ItemCache`. |
| `WardAccess.cs` | A ZDO-level ward check for a player id at a position. The server has no `PrivateArea` instances. |

---

## 3. Protocol

### 3.1 Transport

- Global `ZRoutedRpc` methods, target ZDO `None`, **one `ZPackage` argument each** so the payload can be versioned.
- **Five method hashes, total.** Everything else is an op code inside `WLC_Request` or an event code inside
  `WLC_Push`. That keeps the surface enforcement sees small, and it means adding a feature never needs a new hash.

| Method | Direction | Payload | Notes |
|---|---|---|---|
| `WLC_Advertise` | S→C | `protoMin, protoMax, serverVersion` | Sent to every peer right after `RPC_PeerInfo` (beside `SendActiveModProbes`). A vanilla client ignores an unknown global routed RPC (**verify**, §12.1). |
| `WLC_Hello` | C→S | `proto, companionVersion, featureBits` | Only after an advertise has been heard. |
| `WLC_Welcome` | S→C | `proto, sessionToken, enabledFeatures, ParamsBlock` | `ParamsBlock` = ranges, limits, keybind hints and the per-prefab spec table. Sent again as a `Config` push whenever a relevant `SettingChanged` fires (the 5 s hot-reload poll already raises it). |
| `WLC_Request` | C→S | `requestId, op, body` | Single entry point. |
| `WLC_Reply` / `WLC_Push` | S→C | `requestId, status, body` / `event, body` | Two hashes, counted as one row here: the reply to a request, and anything the server sends unsolicited. |

**Status codes:** `Ok, Denied(reason), Busy, OutOfRange, Insufficient, RateLimited, Disabled, BadRequest, Stale`.

### 3.2 Handshake

```
server                                      companion client
  │ RPC_PeerInfo postfix                         │
  │── WLC_Advertise(1..1, 0.11.0) ──────────────►│  Dormant → Advertised
  │◄─────────────── WLC_Hello(1, 0.1.0, bits) ───│
  │ CompanionPeers.Add(peer)                     │
  │── WLC_Welcome(1, token, features, params) ──►│  Advertised → Welcomed (Active = true)
  │      … requests / replies / pushes …         │
  │ ZNet.Disconnect prefix: refund escrows,      │
  │ CompanionPeers.Remove(peer)                  │
```

- **No advertise means silence.** A server that has the companion turned off, or an older Wonderland, is never sent
  anything.
- **Version skew.** The server picks the highest protocol both sides support. If there is none, it sends a welcome
  with no features, and the client shows a single toast: "Wonderland Companion x is too old/new for this server;
  running as vanilla". Nobody is ever kicked over the companion version: it is optional.
- A `WLC_Request` from a peer that has not completed the handshake is **ignored and audited, not kicked**, so nobody
  can grief a player by replaying hashes.

### 3.3 Op codes (protocol 1)

| Op | Phase | Body → reply |
|---|---|---|
| `QueryContainers(center, radius)` | 1 | → rows `{zdoid, prefab, spec, prefs, flags: inUse, hullSimulated, denied}` |
| `OpenContainer(zdoid)` | 1 | → `Ok` once ownership has been handed to the requester ([§4.3](#43-reliability-for-companion-players)) |
| `QueryStations(center, radius)` | 1 | → rows of `StationStatus` ([§7.2](#72-what-the-server-reports)) |
| `SetStationPrefs(zdoid, prefs)` / `SetStationsInArea(center, radius, on)` | 1 | → `Ok` + new state |
| `LinkSource(station, container, add)` | 1 | → `Ok` |
| `CraftDebit(purpose, stationZdoid, reqs[])` | 2 | → `{escrowId, taken[], sourcesBusy}` or `Insufficient{have[]}` |
| `CraftCommit(escrowId)` / `CraftCancel(escrowId)` | 2 | → `Ok` (cancel refunds) |
| `SetContainerPrefs(zdoid, prefs)` | 3 | → `Ok` + new prefs |
| `VacuumNudge(zdoids[])` | 3 | no reply (a hint) |
| `ReleaseAnswer(itemZdoid, released, dataRevision)` | 3 | no reply |
| `RecoverCache()` | 1 | the same as `/comehere` (`CacheClaimControl`) |
| `ReportStats(deltas[], skillTop, skillSum)` | R2 | no reply. Only after the player consents ([§8.5](#85-player-reported-companion-opt-in)), at most once per 50 s. |
| `ClearReportedStats()` | R2 | → `Ok`. The player's reported row is dropped at the next write. |

**Push events:** `Config(ParamsBlock)`, `VacuumMoved{container, item, count}` (batched every 0.5 s, only to
companion players within the radius), `ReleaseOffer{item, container}`, `StationChanged{zdoid, status}`,
`EscrowResolved{escrowId, how}`.

### 3.4 Validation pipeline (every request)

The server treats each request as hostile input. A forged "companion" must never gain anything a player standing
there could not already do by hand.

1. **The peer has completed the handshake** and its feature is enabled. A token bucket per peer (default 20 req/s,
   burst 40) gives `RateLimited`. Payloads are capped: 64 requirements, 256 ZDOIDs, radius ≤ the feature's
   server-side cap.
2. **Position comes from the server.** Distance is measured from the character ZDO (`peer.m_characterID`) to the
   target, never from a client-supplied position. The slack follows the auto-harvest check
   (`VacuumEngine.MaxPickReachMeters`, 16 m).
3. **The target is the right kind of thing.** The prefab is a container (`ContainerRegistry.IsContainerPrefab`) and
   player-buildable (`ContainerRows.IsEligible`), or it is a tracked station.
4. **Access is checked the way vanilla checks it:** container privacy (`Container.m_privacy` on the template plus
   `s_creator` on the ZDO) and the ward (`WardAccess`). Admins get no special path here. These are player actions.
5. **The engine's own gates apply:** busy (`s_inUse`), a hull a client is simulating (`ShipAttachment.IsSimulatedByClient`),
   and an enhanced chest opened by a non-companion client.
6. **Ledger and audit.** `ItemLedger.RecordTransfer("Companion:<op>", …)` for every item moved, `AuditLog` for every
   `Denied` that names a tampered field. The BarrkBOT counters these actions feed (`craft_from_chests_*`,
   `vacuum_owner_releases_alltime`) go in the new files of [§8](#8-barrkbot-reporting), never the main export.

---

## 4. Containers: sizes and reliability

### 4.1 What vanilla clients force today

From `ContainerRows` and `GridGrowth` (client decompile 67784 / 68700 / 68817 as cited there):

- **Rows** grow because `Inventory.Load` accepts a row past the grid and `UpdateRows()` resizes to fit, *but only
  while a stack sits in the last row*. So the server has to keep an anchor parked there. A chest whose bottom row
  empties shrinks until the next sweep visit (`ContainerRowsInterval` × the round-robin). A floating hull only gains
  its rows after its crew has left the area and come back (CHANGELOG, boat storage).
- **Columns** past the prefab width are **dropped** on load.
- **Stacks** above the client's `m_maxStackSize` are **clamped** on load.

### 4.2 `ContainerSpec`: one answer to "how big is this chest?"

Today `ContainerRows.GetGridSize(prefab, template)` answers per *prefab*. Enhanced chests need a per-*ZDO* answer, so
it becomes:

```csharp
struct ContainerSpec { int Width, Height; int StackMultiplier; bool Enhanced; }
ContainerSpec ContainerSpec.For(ZDO zdo, GameObject prefab, Container template)
```

| Mode | Width | Height | Stacks | Who can open it |
|---|---|---|---|---|
| **RowsOnly** (default, which is today) | vanilla | vanilla × `ContainerRowMultiplier` | vanilla | everyone |
| **Enhanced**, chest flagged in `ContainerPrefs` | vanilla + `CompanionEnhancedExtraColumns` | the same as RowsOnly | × `CompanionEnhancedStackMultiplier` (phase 4b) | companion players only |

Every caller of `GetGridSize` moves to `ContainerSpec.For`: `VacuumEngine`, `ProductionSupplyEngine`, `SortEngine`
(its merge cap at `SortEngine.cs:91/104`), `GridGrowth.HasOverflow`/`EnforceOverflow` (its width and stack tests,
`GridGrowth.cs:53/83`), `ItemSanityGuard.IsPlausible` (its stack ceiling, `ItemSanityGuard.cs:31`, × multiplier for
enhanced chests, so they are not flagged), and `ItemIntegritySweep`. That is mechanical, but it is the one change that
touches most engines, so it lands on its own first, behind no feature flag, with no change in behaviour (every chest
is RowsOnly).

**Taking enhancement off is free.** Clearing the flag shrinks the spec, and the existing overflow guard moves
whatever no longer fits to a sibling chest or the `ItemCache`, exactly as it does today when an admin lowers the
multiplier.

### 4.3 Reliability for companion players

These ship in **Phase 1**, need no admin opt-in, and keep vanilla compatibility:

1. **Rows without an anchor.** The companion sets `Container.m_height` (and its inventory's height) from the spec
   table in `Welcome`, before the first load. A grown chest is full size the moment it appears: empty, freshly built,
   or a ship hold with its crew aboard. The server keeps anchoring for vanilla players, and an anchor costs a
   companion player nothing. Items the companion places in a grown row are ordinary row positions, which vanilla
   clients already render.
2. **Lossless load.** The companion patches its own container `Inventory.Load` to **grow to fit and never drop or
   clamp** (width, height and stack). A companion client is therefore never the machine that destroys a stack, even
   with a stale spec cache or an admin's mid-session change. For a chest that is not enhanced it only *preserves*
   what it found, and the server's overflow guard still corrects the layout.
3. **Reliable open.** When a companion player presses E and the vanilla `RequestOpen` would go to the server (server
   owned, so it would be dropped) or gets no response in 300 ms, the companion sends `OpenContainer(zdoid)`. The
   server validates it (§3.4), then calls `SetOwner(requester)` + `ForceSendZDO`, the grant `HandlePickupRequest`
   already makes for items. The client then opens locally as the owner. That closes HANDOFF-0.8.0 §5.2 ("press E
   twice") for companion players.
4. **A visible sync state.** When a server write lands on the chest a companion player has open (vacuum, supply,
   sort), the panel re-renders with a brief highlight on the changed slots instead of looking like it glitched.

### 4.4 Enhanced chests (Phase 4, opt-in)

The risk is a mixed lobby. A vanilla client that loads an enhanced chest drops the extra columns and clamps the
stacks in its local copy. If it ever writes that copy, the items are really gone. The design closes every way that
can happen:

1. **The opt-in is per chest.** An admin enables `CompanionContainerMode = Enhanced`. A companion player then chooses
   **Enhance** on a chest they can access (in the toolbar) and confirms "Console and vanilla players will not be able
   to open this chest". `AllPlayerBuilt` scope is available but not recommended on crossplay servers.
2. **Vanilla requests are vetoed at the relay.** Every client-to-client routed RPC passes through the server. The
   prefixes on `ZRoutedRpc.HandleRoutedRPC` and `RouteRPC` already exist for `RPC_RequestOwn`
   (`WaterBuoyancyEngine.cs:506-534`). They drop a **non-companion** sender's open, stack and take-all requests aimed
   at an enhanced chest (exact method names: §12.2 and §12.3) and send `PlayerNotify.Toast`: *"This chest is
   enhanced: it needs Wonderland Companion (PC)."*
3. **Ownership is pinned away from vanilla peers.** `ZdoSetOwnerPatch` gains `ContainerSpec.ShouldBlockOwnerChange`:
   an enhanced chest is never handed to a non-companion peer, whether by `ReleaseNearbyZDOS` or by anything else. It
   stays with the server or with a companion peer. Reliable open (§4.3.3) is what lets companion players open
   server-owned chests.
4. **Columns first (4a), stacks second (4b).** Columns are a pure grid change: the server's scratch `Inventory` just
   gets the wider width, and the companion widens the container panel (a layout change, §12.10). Stacks are harder:
   `Inventory` reads `m_shared.m_maxStackSize` directly when it adds and stacks (§12.5), and `m_shared` is shared by
   every inventory, including the player's. Container-scoped stacks therefore need a scoped Harmony patch keyed on
   the `Inventory` instance, on **both** sides (server scratch inventories and the companion's container
   inventories), plus a split-on-withdraw rule so a stack bigger than vanilla never reaches a bag. That is real work
   with real risk, hence the separate sub-phase.
5. **Not in scope:** bigger stacks in the player's own inventory. That is the classic "stack size mod". It is
   client-authoritative, it collides with vanilla clients on every hand-over (dropped stacks, trades), and the
   README's position that Wonderland does not boost stack sizes stays true for bags.

---

## 5. Vacuum: speed and reliability

### 5.1 What the companion fixes

From `VacuumEngine`'s settle-step notes and the CHANGELOG:

- A ground stack owned by a client has to be **claimed** (`SetOwner` + revision +4096 + `ForceSendZDO`) and held for
  `HoldSeconds` = 1 s before it is moved, because the server cannot veto a client's `Humanoid.Pickup` (7397), which
  adds to the inventory before the destroy leaves.
- **Known residual:** a partial manual pickup inside the ~100 ms before the claim arrives duplicates the part taken.
- Latency is up to `VacuumInterval`, plus the 1 s hold, plus the at-rest gate (0.10.5).
- The only settings are admin exclusion lists by prefab name. A player cannot say "this chest collects everything" or
  "leave this chest alone".

### 5.2 Owner-originated hand-over (closes the pickup duplication)

This is the `HullBorrow` principle applied to ground stacks: the hand-over starts at the owner, so its final packet is
the last word.

```
server: VacuumAround finds stack S (owner = companion peer P) wanted by chest C
server ── Push ReleaseOffer{S, C} ─────────────────────────────► P
P: if the local player is not picking S up (not mid-Interact, not in the auto-pickup queue):
     S.zdo.SetOwner(serverSession); ZDOMan.ForceSendZDO(serverPeer, S)    // P stops simulating S
P ── Request ReleaseAnswer{S, released: true, dataRevision} ───► server
server: move S into C the frame its own copy shows owner == server at a revision ≥ the answer's
        (the ZDO packet and the RPC can arrive in either order; wait up to 1 s, then fall back to today's claim path)
P refuses (player is on it): server files S like _movingThisPass and tries again next pass.
```

- No hold and no ghost. `ClaimEcho` stays as the backstop. P never picks up a stack it gave away, and if the player
  presses E afterwards, vanilla `RequestOwn` goes to the server, and `HandlePickupRequest` still lets the player win
  every tie.
- Stacks owned by vanilla clients keep the existing settle path, unchanged. Only the stack's owner matters. In
  practice a companion player's own mining, kill and drop spawns are owned by their client, so most stacks around
  them take the fast path.

### 5.3 Instant trigger

The companion batches the ZDOIDs of item drops its client creates (every 250 ms, rate-limited) into `VacuumNudge`.
The server queues `VacuumAround` at those positions. That method already exists and already runs right after every
auto-harvest sweep. Together with §5.2, drop to chest is about two round trips instead of up to `VacuumInterval` + 1 s.

### 5.4 Per-chest settings (`ContainerPrefs`)

| Pref | Values | Default (today's behaviour) |
|---|---|---|
| `Vacuum` | on / off | on |
| `VacuumMode` | MatchOnly / Filter(list) / CatchAll | MatchOnly |
| `VacuumRadius` | ≤ the admin's `VacuumRadius` | the admin value |
| `CraftSource` | on / off | on |
| `SupplySource` | on / off | on |
| `Enhanced` | on / off (Phase 4) | off |

`CatchAll` makes a "sink" chest that takes what no matching chest in reach wants. It ranks below every match. It
breaks the match-required invariant on purpose, so it has to be carried into the names cache: `KnownNotToHold` must
treat a catch-all chest as "wants anything", or the zero-load steady state would skip it. Settings changes come only
from players who can access the chest (§3.4). Vanilla players see the effect (a chest that stops vacuuming), and
optional emote parity can come later.

### 5.5 Feedback

`VacuumMoved` pushes become aggregated toasts (`+12 Wood → Chest (3 m)`), a short client-side pull line from the drop
point to the chest, and an optional radius ring while hovering a chest with a modifier key held. The server-side
splash effect is unchanged for everyone.

---

## 6. Craft from containers

### 6.1 Why the server does the debit

There are two ways to build this:

- **A. The client borrows each chest** through the vanilla open handshake, debits it and saves. This is how most
  existing craft-from-containers mods work. It means several round trips per craft, and it fights Wonderland's own
  writers: a vacuum or supply write that lands between the client's load and save is overwritten by the client's
  higher revision, and an item is lost or duplicated. That is exactly the bug class in §1.3.
- **B. The server debits (chosen).** The server is already the writer of idle chests: the vacuum, supply and sort all
  write through `ZdoInventoryIO.Save`, gated by `s_inUse`. The debit is one more caller of that path, on the
  single-threaded server frame, so it can never interleave with another engine. It also reaches chests that are not
  loaded around the player but are inside the server's range.

### 6.2 Flow (craft or upgrade)

```
UI       : requirements read  Wood 12 (+40 in chests)        ← local read of replicated container ZDOs (§6.4)
press    : the inventory is short by 30 Wood → Request CraftDebit{craft, station, [Wood×30]}
           the vanilla craft timer starts as normal; the bar shows "fetching from chests…"
server   : plan → all-or-nothing → commit debit → escrow #E → Reply Ok{E, taken: chestA×20, chestB×10}
timer end: InventoryGui.DoCrafting → Player.ConsumeResources consumes from the bag ONLY the part not covered by #E
           → Request CraftCommit{E}            (the server deletes escrow #E)
failure  : Insufficient (someone took it) → cancel the craft with a message, nothing debited
           the player aborts or walks off before the timer ends → CraftCancel{E} → the server refunds
```

The round trip hides behind vanilla's own craft duration, so craft speed does not change. Upgrades use the same path:
the item being upgraded stays in the bag, and only the materials come from chests.

### 6.3 Server-side debit

1. **Sources:** containers within `CompanionCraftRange` (default 20 m, max 50) **of the station**, or of the player
   for recipes and pieces with no station. They must be player-built, have `CraftSource` on, be accessible (§3.4),
   not be busy, and not be a hull a client is simulating. Chests the names cache proves lack the item
   (`VacuumEngine.KnownNotToHold`) are not loaded at all. Each candidate is loaded once per request, the same rule as
   `ProductionSupplyEngine.BeginVisit`.
2. **Eligible stacks:** only stackable materials. Never equipment or anything with `m_maxStackSize == 1`, and never a
   stack with quality > 1, custom data, a lower world level, or a cheat mark unless `AliceLinkCraftCheated` is on. A spare
   sword in a chest can never be eaten as a material. **Who crafted a stack does not matter** (0.15.1 / 1.13.1): the game
   stamps a crafter on everything made at a crafting station (bronze nails, bronze, cauldron food; InventoryGui.DoCrafting) and its own count
   ignores it; refusing crafter data left all of those out. The rule is ONE file compiled into both halves
   (`Protocol/CraftRuleMath.cs`), and the server sends its cheated setting (`ParamKey.CraftRules`) and its source
   prefabs (`ParamKey.CraftSources`) so the client counts exactly what it will take. A request may name the chests
   the client counted (`CraftReserveReq.Hints`, at most 48): the server reads those first, then the rest nearest first,
   at most 48 per request (reaching the limit is logged). An `Insufficient` reply's totals replace the client's count for 10 s.
   **The owner's decisions, 2026-12-13** (review page "Alice 0.15.1 and Wonderland 1.13.1: three choices about chest crafting",
   verdicts read back from its `picks` collection: 3 saved of 3):
   - q01-cheated-stacks: "turn-on" (9:12:34 AM). Then, asked whether the shipped default changes too: "Default on for everyone".
     Wonderland 1.13.1 ships `AliceLinkCraftCheated = true`; a config saved by 1.13.0 or older keeps its value. What is crafted from a
     cheated chest stack is not marked cheated (the materials never pass through the bag). Alice assumes no default: it counts what
     the server's `ParamKey.CraftRules` says.
   - q03-vacuum-merge: "as-vanilla" (9:12:43 AM): the vacuum merges a cheated ground item into a matching stack as the game does; no
     separate-slot rule.
   - q02-stone-as-source: "allow" (9:12:51 AM): Away from Home's Keeper Stone store is a crafting and building source like any
     player-built chest.
3. **Order:** the chests the request names first, then nearest first; within a chest the smallest stack first, so the debit also consolidates.
4. **All or nothing:** sum across sources first. If the total is short, reply `Insufficient{have[]}` and write
   nothing.
5. **Commit:** remove from each scratch inventory, `ZdoInventoryIO.Save` each one, record the ledger, write the
   escrow to the journal, then reply. All of it happens in one frame.

### 6.4 Display (client)

The companion parses `s_items` straight from the container ZDOs its client already has replicated in range, using a
scratch `Inventory` with lossless sizes the same way `ZdoInventoryIO` does. It sums by item name and feeds the totals
into the requirement UI and `HaveRequirements` (patch points: §12.6). It filters with vanilla's client-side
`PrivateArea` access check and privacy rules. Display is advisory: the debit is the authority, and a stale count can
only produce a polite `Insufficient`.

### 6.5 Escrow: what can go wrong

| Situation | Outcome | Why it is acceptable |
|---|---|---|
| Normal craft | Commit, escrow deleted | — |
| The player cancels or walks off | Cancel → refund to the source chest, else a sibling, else `ItemCache` (the existing `GridGrowth` fallbacks) | No loss |
| Disconnect or crash before commit | After `CompanionEscrowSeconds` (default 20 s), or immediately on `ZNet.Disconnect` → refund + audit line | **Fails toward no loss**, the same ethos as `ItemCache`. The only duplication: the craft completed *and* the connection died within the same instant, before the commit (ordered and reliable, sent right after `DoCrafting`). It is bounded to one craft's materials and audited per player. |
| The server crashes mid-escrow | On boot the journal's unresolved entries go to `ItemCache`, recoverable with `/comehere` | No loss |
| A modified client never commits | Gets its materials back, which it could equally have spawned (bags are client-authoritative in Valheim) | Grants nothing new. `AuditLog` flags a player whose escrows repeatedly expire uncommitted. |

The alternative policy, commit before crafting, swaps that duplication window for a loss window of the same size.
Refund is recommended. See [§11](#11-decisions-for-you).

### 6.6 Building from containers (Phase 3)

Placing a piece is instant (`Player.PlacePiece`), so there is no craft timer to hide a round trip behind. Use
**fetch** instead: when the selected piece's requirements are not in the bag, the companion sends
`CraftDebit{purpose: fetch, reqs × N placements}`, adds the returned items to the bag, and commits immediately. Vanilla
placement then consumes them as normal. It is the same primitive, needs no placement patch, and respects carry weight
and bag space (the client checks both before asking). The same op powers an optional **Fetch** button on the crafting
panel.

---

## 7. Production management

### 7.1 What exists today

- `/nonono` and `/thumbsup` within `ControlRange` toggle the nearest station (`SupplySwitch`, a ZDOID set in a file).
- `ProductionSupplyReserve` and `KilnWoodTypes` are global.
- Feedback is a toast. There is no way to see why a station is idle.

### 7.2 What the server reports

`StationStatus { enabled, fuelOn, oreOn, fuel/maxFuel, queued/maxOre, inputs[], lastDecision, lastFedAt, sources }`
is read from the same ZDO fields the engine already reads (`s_fuel`, `s_queued`, `item0..N`). `lastDecision` is new: a
small per-ZDOID record written in `ProcessFireplace` / `ProcessSmelter` that keeps the `Delivery` mode or Skip reason
and the time. It turns today's verbose-log-only reasons into player-facing text: *switched off · no coal within 15 m ·
kiln: Fine wood not allowed · owner loading in · fed 4 s ago via owner*. Status is cached for 2 s per station.

### 7.3 Server side: `StationPrefs` generalises `SupplySwitch`

| Pref | Effect in `ProductionSupplyEngine` | Default |
|---|---|---|
| `Enabled` | Today's on or off switch. Emotes still flip it. | on |
| `FuelOn` / `OreOn` | Feed fuel and ore separately. | on / on |
| `AllowedInputs` | Intersects the station's own conversion list. Overrides `KilnWoodTypes` for this kiln. | all (kiln: `KilnWoodTypes`) |
| `Reserve` | Per-station override of `ProductionSupplyReserve`. | global |
| `FillTarget` | Keep the queue at ≤ N rather than at `m_maxOre`, so one smelter does not drain a shared chest. | max |
| `Sources` | Any chest in range, or linked chests only (`LinkSource`). | any |

Storage moves to `Wonderland.StationPrefs.<world>.dat`, with the same temp-then-rename and prune-on-save approach as
`SupplySwitch`. On first load `Wonderland.SupplyOff.<world>.dat` is migrated (`Enabled = false` for each line) and
kept as a `.migrated` backup. `SupplySwitch.IsOff` stays as a façade, so the engine changes are a small set of reads.

### 7.4 Client

- **Hover line** on smelter-family pieces (smelter, blast furnace, kiln, windmill, spinning wheel, eitr refinery, all
  `Smelter` components) and fireplace-family pieces: `Wonderland: ON · coal ✓ · copper ← 2 chests  [Shift+E] toggle
  [Shift+R] settings`. Keybinds are in local config.
- **Settings dialog for one station:** fuel and ore toggles, allowed-input checkboxes built from the station's own
  `m_conversion` list (the client has the prefab), reserve, fill target, source mode, and "link chests" mode, where
  you hover a chest and press a key to toggle it.
- **Production panel** (hotkey): every station within 32 m with its status line, plus *all off*, *all on* and *kilns
  off* in range (`SetStationsInArea`).

### 7.5 Later, and not companion-only

Auto-collecting outputs from beehives, sap extractors and fermenters into chests could be built server-side at the
ZDO layer, as auto-harvest is. Vanilla players would get it too, and the companion would only add a per-station
switch. It is noted here because "etc etc" in the request may well mean it, but it is a separate server feature.

---

## 8. BarrkBOT reporting

BarrkBOT answers Discord members from `barrkbot_wonderland.json`. Today it can answer who is online, sessions,
connected time, deaths, bosses, progression and lifetime automation totals. It cannot answer what members are likely
to ask next: *how far has Alice travelled, how much iron does the base have, are the smelters running, who crafts the
most.* This section adds those answers without breaking anything the bot or the website already depends on.

### 8.1 What `BARRKBOT_CONTRACT.md` forces

- **The main file's promise has to stay true.** Its `export_notes` says every figure "is measured by the server
  itself, never reported by a client", and the bot repeats that to members. **Nothing a client reports may go into
  `barrkbot_wonderland.json`.**
- **The main file is already full.** BarrkBOT's local provider cuts a tool result at 6,000 characters of compact JSON.
  The file measured 6,844 before the progression and enforcement blocks added roughly 4,200 more. Anything appended
  there would never reach the bot on that provider. **New facts go in new files.**
- **One fact, one file.** The scanner reads every `barrkbot_*.json` under `BepInEx/config`, so no figure may appear in
  two of them. Since BarrkBOT 6.1.20, the realm's liveness comes from the main file's `server.online`, so **no new file
  carries `online`, a roster, or a copy of any existing field.**
- **The row rules carry over:** flat scalars only, `name` on every row, numbers get ranked, units in names, `_alltime`
  for cumulative figures, `null` means not measured, every `_notes` value a single string, no field name shared
  between two scopes in one file, and no name matching the reader's cadence pattern
  (`(write|census|interval|poll|sync|tick|export|refresh|update)_seconds`).
- **The privacy rules carry over:** no platform ids and no per-player security counts. This design adds one more rule:
  **no live location.** Telling a Discord channel where a named player is standing right now invites griefing.

### 8.2 Most of it needs no companion

The biggest finding here: most "better reporting" can be **measured by the server**, for **every** player, console
included, with nothing installed. The companion adds only what a client alone knows, and that is kept apart and
labelled.

| File (new) | Contents | Measured by | Console players |
|---|---|---|---|
| `barrkbot_wonderland_activity.json` | Per-player activity: distance, sailing, biomes, boss fights, crafting from chests, client type | The server: character and ship ZDOs, its own actions | Included |
| `barrkbot_wonderland_base.json` | The world: stock in chests, production status, the last 24 hours of automation, companion counters | The server: container and station ZDOs, its own engines | n/a |
| `barrkbot_wonderland_reported.json` | Per-player kills, crafts, builds and top skill | **The player's own companion client**, opt-in, from the game's own statistics | Never appear |

Rules shared by all three files:

- Each one declares its own `tracking_since` (its counters start when it first ships), its own `export_notes`, and
  `source` = `Wonderland <version>`.
- Each one stays under 6,000 compact characters at 12 players. That is measured, not estimated: samples for 0, 3 and
  12 players go in `tools/barrkbot/`, and `barrkbot-render-probe.mjs` is run on each, as the contract's "before
  changing any field" step requires.
- Switching a file off deletes it, the same rule the main file follows.
- Full tables that would not fit (seconds per biome, the complete stock list, full skill tables) go to non-`barrkbot_`
  JSON beside them for the website, the same pattern as `progression_tiers.json`: `Wonderland/activity_full.json` and
  `Wonderland/stock_full.json`.

### 8.3 Activity (server-measured, every player)

Keyed by the same stable `s_playerID` string as the main file, with `name` in every row.

| Field | How the server measures it |
|---|---|
| `distance_travelled_metres_alltime` | The sum of the character ZDO's movement between registry sweeps (5 s). A step that `PositionWatch` would treat as a transit (portal, respawn, admin teleport, dungeon entry) is skipped, using its existing suppression logic, so a portal jump is not a marathon. |
| `sailing_seconds_alltime` | Seconds as the steering user of a hull (`s_user`), the field `ShipAttachment` and the `GP_Moder` boat requirement already read. |
| `biomes_visited` | The count of distinct biomes under the character's position (`WorldGenerator.instance.GetBiome`, already used by `SpawnGovernor` and `RaidGovernor`). |
| `most_time_biome` | The biome with the most connected seconds. A string, so the reader carries it along unranked. |
| `boss_fights_alltime` | Players within 60 m of a boss's last known position when its `defeated_*` key is set. `BossDefeatWatch` already catches the key; the boss's position needs a small tracker (§12.12). This counts **fights, not kills**: the server cannot tell who landed the last hit. |
| `craft_from_chests_items_alltime` | Materials the server took from chests for that player's **committed** crafts and fetches (§6). This is the server's own action, so it is server-measured. `null` for a player who has never connected with the companion, because a vanilla player cannot craft from chests and a 0 would rank them last. |
| `client` | `"companion 0.3.0"` or `"vanilla"`: what their last connection used. A string, so not ranked. It answers "why can't Bob open that chest?". |

Not exported, on purpose: the current position or biome (live location), and the seconds per biome (too big; those
go to `activity_full.json`).

### 8.4 Base (server-measured, the world)

**`stock`**: what the world's player-built chests hold.

- `stock_by_item`: prefab name → count for the top `BarrkBotStockTopItems` items (40 by default). Prefab names
  (`IronScrap`, `Wood`) are used rather than `$item_` tokens, because a dedicated server's localisation cannot be
  relied on.
- `stock_items_total`, `stock_containers_counted`, `stock_measured_at`.
- How it is measured: a slow `BudgetedSweep` over player-built containers (ship holds included; tombstones and world
  loot excluded). Where the vacuum's per-revision contents cache has a fresh entry for a chest (it holds counts since
  0.10.11), that entry is used and the chest is not loaded, so an unchanged chest near players costs nothing. Other
  chests are loaded once per pass. Reading never writes, so a chest that is open is still counted.
- `stock_measured_at` is when the last **full** pass finished. The notes call the figures a snapshot from that time,
  never live.
- **`stock_by_base`**, off by default: totals grouped by the ward covering each chest and labelled with the ward
  creator's name ("Alice's ward"; the ward's ZDO layout is on the verify list, §12.8). It is off because it tells a
  Discord channel exactly what a named player's base holds.

**`production`**: counts built from the `lastDecision` record in §7.2 together with the station ZDO fields.

- `stations_tracked`, `stations_running`, `stations_waiting_fuel`, `stations_waiting_input`, `kilns_running`,
  `smelters_running`.
- `production_items_fed_last_24h`: a rolling window of the server's own feeds. It complements the main file's
  all-time total and does not repeat it.
- Switched-off stations stay in the main file (`server.stations_switched_off`) and are not repeated here.

**`automation_last_24h`**: `vacuum_items_moved_last_24h` and `auto_harvest_items_last_24h`. These are rolling
windows over the same ledger tags (`VacuumEngine.VacuumTag` / `HarvestTag`) that the main file's all-time totals sum,
and each has a different name from those totals.

**`companion`**: `companion_players_online`, `containers_enhanced`, `catch_all_chests`, `stations_customised`,
`vacuum_owner_releases_alltime`, `craft_from_chests_total_alltime`. A name differs from the per-player field whenever
the scope differs.

### 8.5 Player-reported (companion, opt-in)

Only a client knows these numbers. They are useful ("who has killed the most?", "what is Cara's best skill?"), and
they are a player's own word, so they get their own file, their own notes and their own consent step.

- **Consent.** The first time a server welcomes a companion with `BarrkBotReportedExport` on, the companion asks once
  per server: *"Share your kills, crafts, builds and top skill with this server's Discord bot?"* The answer is kept in
  the companion's local config for that server. Nothing is sent before a yes. Taking it back sends `ClearReportedStats`
  (§3.3), and the server drops the row at the next write.
- **Source: the game's own per-character statistics** (the `PlayerProfile` stat counters, §12.13), not counters the
  companion keeps. The companion takes a baseline at the welcome and reports only **deltas**, every 60 s and at a
  clean disconnect (`ReportStats`). The figures are therefore about this world only: a character's other worlds never
  leak in. A crash loses up to a minute, and the notes say so.
- **Plausibility.** Each counter has a per-minute cap. A report over a cap is dropped whole and goes to the
  `AuditLog`. It is not exported and nobody is kicked. Skill levels are clamped to 0–100. Bags are client-authoritative
  in Valheim, so a cheater could already fake far more than a kill count. The caps keep the leaderboard sane; they are
  not a security boundary.
- **Fields:** flat, with `_reported` in every name so the provenance survives even if a reader drops the notes:
  - `enemies_killed_reported_alltime`
  - `boss_last_hits_reported_alltime`
  - `crafts_reported_alltime`
  - `pieces_built_reported_alltime`
  - `trees_chopped_reported_alltime`
  - `skill_top_reported` (a string, for example `"Swords 54"`)
  - `skill_levels_sum_reported` (current, so no `_alltime`)
- **Rows exist only for players who agreed.** `export_notes`: *"Reported by players' own Wonderland Companion
  clients, from the game's own statistics, and not verified by the server. Only players who chose to share appear;
  console players cannot install the companion. A missing player is not a zero; never rank across this file and
  another."*

### 8.6 Server-side changes and the contract

- **`BarrkBotStats` registry** (`Wonderland.BarrkBot.<world>.dat`): `schema_version` 1 → 2, purely additive. New
  `PlayerRow` fields (distance, sailing, the biome set, boss fights, crafting from chests, client) and a separate
  reported block per player that `ClearReportedStats` can delete without touching the rest. Per-biome seconds stay in
  the registry for the website file.
- **New writers:** `BarrkBotActivityExport.cs`, `BarrkBotBaseExport.cs` and `BarrkBotReportedExport.cs`, beside
  `BarrkBotExport.cs`. They run on the same `BarrkBotWriteSeconds` timer, use the same `WriteAtomic`, and are
  removed when switched off. The stock sweep is its own budgeted sweep in the BarrkBot subsystem.
- **The main file does not change.** It stays at schema 3 with every field where it is. Nothing the bot or the website
  binds today moves.
- **`BARRKBOT_CONTRACT.md`** gains the three paths and their field lists. Before release, send the field list to the
  BarrkBOT maintainer. The known reader quirk (`cumulativeCollections` does not treat id-keyed `players.*_alltime` as
  cumulative) will affect the new per-player maps too, so ask for the fix to cover them.
- **Later, a decision for you (§11):** moving the main file's `players` map into the activity file (schema v4, the
  split HANDOFF-0.8.0 §5.3 already proposed) would free about half of the main file's budget. It is a breaking change
  for the bot and the website, so it only happens together with the maintainer, and not as part of this design.

---

## 9. Server configuration (new section `19 - Companion`)

All of these are server-side and reach companion clients in `Welcome` and `Config` pushes, **not** through
ServerSync. They are read at use time, so hot reload works the same way it does for the rest of the file.

| Key | Default | Range | Notes |
|---|---|---|---|
| `CompanionEnabled` | true | — | Whether to advertise. The methods are always registered (§1.1). |
| `CompanionCraftFromContainers` | true | — | |
| `CompanionCraftRange` | 20 | 1–50 | Measured from the station, or the player if there is none. |
| `CompanionEscrowSeconds` | 20 | 5–120 | |
| `CompanionVacuumRelease` | true | — | §5.2 |
| `CompanionVacuumNudge` | true | — | §5.3 |
| `CompanionStationControls` | true | — | §7 |
| `CompanionContainerMode` | RowsOnly | RowsOnly / Enhanced | §4.4 |
| `CompanionEnhancedScope` | PerChest | PerChest / AllPlayerBuilt | |
| `CompanionEnhancedExtraColumns` | 2 | 0–4 | Phase 4a |
| `CompanionEnhancedStackMultiplier` | 1 | 1–4 | Phase 4b. 1 means off. |
| `CompanionRequestRate` | 20 | 5–100 | Requests per second per peer, burst ×2. |

The BarrkBOT additions go in the existing `17 - BarrkBOT Export` section. Like the rest of that section they are
**local**, because they describe this server's own files:

| Key | Default | Range | Notes |
|---|---|---|---|
| `BarrkBotActivityExport` | true | — | §8.3. Works without the companion. |
| `BarrkBotBaseExport` | true | — | §8.4. Works without the companion. |
| `BarrkBotStockTopItems` | 40 | 0–100 | 0 leaves out the `stock` block. |
| `BarrkBotStockByBase` | false | — | Stock grouped by ward and its owner's name (§8.4). |
| `BarrkBotReportedExport` | true | — | §8.5. Only players who opted in ever appear. Off means the companion never asks. |

---

## 10. Rollout

Each phase ships as a pair, a server minor version and a companion version, and each one ends with a live boot in the
style of the HANDOFF test plans.

| Phase | Server | Companion | Contents | Size | Risk |
|---|---|---|---|---|---|
| 0 | 0.11.0 | 0.1.0 | `CompanionProtocol`, advertise, hello, welcome, dormancy, `CompanionPeers`, rate limits, config section. No features. | S | Low |
| 1 | 0.11.x | 0.2.0 | Production: status, hover, hotkeys, panel, `StationPrefs` + migration, `lastDecision`. Containers: the `ContainerSpec` refactor (no behaviour change), rows without an anchor, lossless load, reliable open, sync highlight. | M | Low |
| 2 | 0.12.0 | 0.3.0 | Craft from containers (craft + upgrade), `CraftDebit`, escrow journal, ward and privacy checks, ledger, and the `craft_from_chests_*` counters (§8). | L | Medium |
| 3 | 0.13.0 | 0.4.0 | Vacuum: release hand-over, nudges, `ContainerPrefs` incl. CatchAll, feedback. Building from containers via fetch. | M | Medium |
| 4a | 0.14.0 | 0.5.0 | Enhanced chests, columns: per-chest flag, relay veto, ownership pin, wide panel. | M | Medium–high |
| 4b | 0.15.0 | 0.6.0 | Enhanced chests, container-scoped stacks on both sides. | L | High |
| R1 | any 0.10.x / 0.11.x | — | **BarrkBOT, server-measured** (§8.3–8.4): activity and base files, registry v2, the stock sweep, rolling 24 h windows, `lastDecision` (moved forward from Phase 1). Needs no companion, so it can ship first. | M | Low |
| R2 | with Phase 1+ | 0.2.0+ | **BarrkBOT, companion side:** the reported file, the consent prompt, `ReportStats` / `ClearReportedStats`, the `client` field. Companion counters (`craft_from_chests_*`, `vacuum_owner_releases_alltime`, `containers_enhanced`) start reporting as their phases land. | S | Low |

**Phase 0 acceptance (the gate for everything else):**
1. A vanilla client on a 0.11.0 server: identical logs and behaviour to 0.10.11, except one `WLC_Advertise` per join.
   No error on the client.
2. A companion client on a 0.11.0 server with enforcement **on**: not kicked.
   `[Companion] 'Name' (PC) companion 0.1.0, protocol 1, features …` appears in the log.
3. A companion client on a **0.10.11** server with enforcement on: not kicked, sends nothing, logs "no Wonderland
   advertise; dormant".
4. A companion client on a vanilla server and in singleplayer: dormant, with no patch side effects.
5. `CompanionEnabled = false` hot-edited: new joins get no advertise, and companion clients already in the session get
   `Config{features: none}`.
6. A forged `WLC_Request` from a peer that never sent a hello: ignored, one audit line, not kicked.

**Docs to change when Phase 1 ships:** the README tagline ("No client install, ever.") becomes "No client install
required, ever. An optional companion for PC players adds…", plus a Companion section and a second manifest. The
enforcement section gains one line: the companion is the one client mod a Wonderland server accepts.

---

## 11. Decisions for you

These are the choices that change what gets built. Each has a recommendation, so the design can go ahead on defaults
if you have no preference.

1. **Enhanced chests in mixed lobbies.** The options: (a) per-chest opt-in, with vanilla and console players locked
   out of those chests only (**recommended**); (b) every player-built chest, which shuts out every console player;
   (c) never ship Phase 4 and stop at rows.
2. **The escrow failure policy** (§6.5). Refund when the commit is missing (**recommended**: never loses, with a
   bounded and audited duplication window), or consume (never duplicates, with a loss window of the same size).
3. **Stack sizes.** Container-scoped only (**recommended**, Phase 4b), or not at all. A global or bag stack size is
   out of scope for the reasons in §4.4.5.
4. **Where the companion lives.** This repository, as a second project with a shared protocol file
   (**recommended**), or a separate repository that vendors `CompanionProtocol.cs`.
5. **The enforcement stance.** The companion is the only accepted client mod (**recommended**, and how the current
   code behaves), or a future admin allowlist for other mods. The allowlist is out of scope here, because
   enforcement identifies frameworks, not mods.
6. **Player-reported stats on the bot** (§8.5). Opt-in per player, in a separate clearly labelled file
   (**recommended**), or not at all, which keeps every BarrkBOT figure server-measured. Kills and skills exist only on
   the client, so "not at all" means the bot can never answer those.
7. **Stock by base** (§8.4). Off by default (**recommended**: it names what a player's base holds), or on for
   servers where everyone shares one base anyway.
8. **Moving the main file's player rows** into the activity file (schema v4). Not now (**recommended**: it breaks the
   bot and the website), or later together with the BarrkBOT maintainer.

---

## 12. Verify before coding

These are facts this design relies on that this repository does not yet cite. Items 1–11 and 13 are about the
vanilla **client** assembly and should be checked against `libs-Tools/1.0/DECOMPILED` (client) before the phase that
needs them. Item 12 is a server-side check, and item 14 is in the BarrkBOT documentation.

1. **(P0)** The client's `ZRoutedRpc.HandleRoutedRPC` ignores a global routed RPC with an unregistered hash without
   logging or erroring. That is what makes `WLC_Advertise` harmless to vanilla clients.
2. **(P1)** The container open path: `Container.Interact` → `ZNetView.InvokeRPC("RequestOpen", playerID)` to the owner
   → the owner's `RPC_RequestOpen` (the in-use check, `ForceSendZDO` + `SetOwner(requester)`) → `OpenRespons`. Confirm
   the registered name (the enforcement whitelist lists `RPC_RequestOpen` and `RPC_OpenResponse`).
3. **(P4)** 1.0's stack-to-nearby-containers and take-all paths (`RPC_RequestStack` / `RPC_StackResponse` /
   `RPC_RequestTakeAll` are on the whitelist): which machine runs them, and whether a vanilla **owner** saves its
   clamped copy. These are the veto targets for enhanced chests.
4. **(P1)** The `Inventory.Load` drop and clamp sites (client 67784 / 68700 / 68817, as cited in `GridGrowth`), and
   where `Container.Awake` builds its `Inventory` (to size it before the first load).
5. **(P4b)** Every `Inventory` member that reads `m_shared.m_maxStackSize` (AddItem overloads, CanAddItem,
   FindFreeStackSpace, stack merge, `Inventory.Load`), for the instance-scoped stack patch.
6. **(P2)** The craft pipeline: `InventoryGui.OnCraftPressed` → `m_craftTimer` → `UpdateRecipe` → `DoCrafting` →
   `Player.ConsumeResources`; the `Player.HaveRequirements` overloads; `InventoryGui.SetupRequirement` (the count text);
   the upgrade branch.
7. **(P3)** Build: `Player.PlacePiece`, `HaveRequirements(Piece, RequirementMode)`, `ConsumeResources` for pieces.
8. **(P2)** The `PrivateArea` ZDO layout for a server-side ward check (`s_enabled`, `s_creator`, the permitted list
   keys, and the radius per prefab), plus `Container.m_privacy` semantics (Private / Group / Public) with `s_creator`.
9. **(P3)** Whether a client can call `ZDO.SetOwner(serverSession)` + `ZDOMan.ForceSendZDO(serverPeer, id)` on a
   ground item it owns, and whether the server applies the owner change. The `HullBorrow` notes indicate
   `RPC_ZDOData` applies the owner with newer data. Confirm the client sends it promptly.
10. **(P4a)** The container panel layout in `InventoryGui` (the `ContainerGrid` ScrollRect, element spacing) for a
    width above 8.
11. **(P1)** `Smelter.GetHoverText` and `Fireplace.GetHoverText` (and any 1.0 hover text for windmill and spinning
    wheel) as the append points for the status line.
12. **(R1, server)** Boss positions at the moment of defeat: the boss prefab names, and whether the server's copy of a
    boss's character ZDO still has a recent position when `BossDefeatWatch` sees the `defeated_*` key. If not, track
    the last position while the boss ZDO is alive.
13. **(R2, client)** The 1.0 per-character statistics on `PlayerProfile`: the store, the stat types for enemy kills,
    boss last hits, crafts and upgrades, pieces built and trees chopped, and whether they count across all worlds
    (which is why the companion reports deltas).
14. **(R1/R2, BarrkBOT repo)** `libs-Tools/IMPLEMENTATIONS/BarrkBOTExports.md` §6 ("the client-side trap") and §7:
    confirm that a server-written file of clearly labelled client-reported figures is acceptable. Also confirm the
    scanner treats several `barrkbot_*.json` files from one mod as separate exports, as it does with TortalPortal
    Lite's `barrkbot_portals.json`.

---

## 13. Non-goals

- Anything the server would not otherwise allow: no item spawning, no recipe unlocks, no bypassing station or tier
  rules. `EquipmentGuard` and the progression ledger apply to crafted output exactly as before.
- Bigger stacks in the player's bag, magnet auto-pickup radius, carry weight. Carry weight already exists server-side
  through `CarryWeightMultiplier`.
- Console or crossplay console support. They cannot mod; the vanilla path is their experience.
- Using ServerSync, Jotunn or asset bundles in the companion.
- Replacing any vanilla-client feature. Emotes, anchors and the settle path all stay.
- Anything client-reported in `barrkbot_wonderland.json`, live player locations on the bot, or a per-player
  security-flag ranking.
