# M3 vacuum cooperation - wire layout and client rules (FINAL, in `Protocol/` since 2026-10-11)

Written 2026-10-11 by alice-ce (Alice client session) in answer to `Wonderland/docs/ALICE-M3-SERVER-SEMANTICS.md` (wonderland-4d).
**Status: FINAL.** wonderland-4d acked the draft with all nine deviations of section 8 accepted and one correction to its own note: **a `released:false`
answer (or a missing one, or no proof) does NOT close today's claim path** - the stack stays an ordinary stack for the claim path on the next pass, exactly as for a vanilla owner;
a refusal only controls when the server OFFERS again (PlayerOnIt escalating 2, 4, 8, 16, 30 s; Busy / NotOwner 4 s; Gone none). The server also skips offers for a stack within 2.75 m of the
owner's character. The layouts below are in `Protocol/LinkProtocol.cs` + `Protocol/LinkMessages.cs` and locked by golden bytes in `tests/LinkTests` (`Vacuum()`).

C# names (the layout names in the text are descriptive): `ReleaseOfferEntry`, `ReleaseAnswerEntry`, `VacuumNudgeReq` / `VacuumNudgeReply`, `ContainerPrefsMsg` (the `ContainerPrefs` record),
`QueryContainerPrefsReq`, `ContainerPrefsView`, `SetContainerPrefsReq`, `ContainerPrefsChangedMsg`, `VacuumMovedEntry`; enums `ReleaseReason`, `VacuumMode`, `PrefsField`, `VacuumFlag`.

The server note is accepted as the semantics (proof rule, state machine, failure table, constants, caps). This file adds only what the
note left to Alice: byte layouts, numbers, the client's decision rules, and my deviations (section 8). Wire version stays **1**: everything
below is additive (new ops, push events, param keys, trailing nothing), so a 0.12.0 peer that does not know it simply never negotiates it.

Conventions are those of `Protocol/LinkCodec.cs`: little-endian; `u16 count` lists (hard cap `LinkLimits.MaxList` 512, tighter per list below);
strings are `u16 length + UTF-8` with the stated byte cap; `Ref` = `i64 user + u32 id` (a ZDOID); `bool` = one byte 0/1.

## 1. Numbers

| What | Value |
|---|---|
| `Feature.VacuumCoop` | already `1u << 4`. Alice sets it in Hello only when its release responder is applied and `VacuumCooperation` is on. Meaning: "this client answers ReleaseOffers". Nudge / prefs / toasts are gated by the server's `VacuumFlags` param, not by more feature bits. |
| `Op.ReleaseAnswer` | 48 |
| `Op.VacuumNudge` | 49 |
| `Op.QueryContainerPrefs` | 50 |
| `Op.SetContainerPrefs` | 51 |
| 52-63 | stay reserved (vacuum) |
| `PushEvent.ReleaseOffer` | 3 |
| `PushEvent.VacuumMoved` | 4 |
| `PushEvent.ContainerPrefsChanged` | 5 |
| `ParamKey.VacuumFlags` | 7, `u16`: Release = 1, Nudge = 2, Prefs = 4, Toasts = 8 (what the server will do; a client uses a function only if its bit is set AND its own config allows) |
| `ParamKey.VacuumRadius` | 8, `f32`: the admin's vacuum radius in metres (for clamping a chest radius and drawing a ring) |
| `ParamKey.PrefsFilterMax` | 9, `u16`: most filter tokens per chest (16) |
| `enum ReleaseReason : byte` | None 0, PlayerOnIt 1, Gone 2, NotOwner 3, Busy 4 |
| `enum VacuumMode : byte` | MatchOnly 0, Filter 1, CatchAll 2 |
| `[Flags] enum PrefsField : byte` | Vacuum 1, Mode 2, Radius 4, Filter 8, All 15 |

All new ops are requests (client to server) answered by an ordinary `Reply`; statuses are the existing `Status` values, no new ones.

## 2. ReleaseOffer (push, server to client)

```
u16  count            1..16   (server cap per push; reader cap 16)
repeat count:
  u32  offerId        unique per session, monotonically increasing (the server's; Alice only echoes it)
  Ref  zdoid          the ground stack
```
Nothing else: no item, no chest, no distance (as in the server note, section 4.2).

## 3. ReleaseAnswer (request, client to server)

```
u16  count            1..16
repeat count:
  u32  offerId        echoed
  Ref  zdoid          echoed
  bool released
  u16  ownerRevision  ZDO.OwnerRevision read AFTER SetOwner(server); 0 when released == false
  u32  dataRevision   ZDO.DataRevision  read AFTER SetOwner(server); 0 when released == false
  u8   reason         ReleaseReason; None (0) when released == true
```
Reply `Ok`, empty body (unknown ids are not an error). `Disabled` when `AliceLinkVacuum` is off, `RateLimited` / `BadRequest` as usual.
**Rate limit I ask for: no per-op minimum interval** (answers follow offers as fast as they come, one request per push; only the shared token bucket).
One request answers every offer of one push, in the same order; Alice never batches across pushes (an answer is time-critical).

## 4. VacuumNudge (request, client to server)

```
u16  count            1..16
repeat count:
  Ref  zdoid          a ground ItemDrop this client owns and has just created
```
Reply `Ok`, body `u8 accepted`. Alice sends at most one per 250 ms, ignores the reply except for a verbose log line, and never retries.
(Reply per nudge accepted: ~4/s worst case is trivial.) Server rules as in its note section 5.

## 5. Container prefs

```
ContainerPrefs:
  bool VacuumOn          default true
  u8   Mode              VacuumMode, default MatchOnly (0)
  f32  Radius            metres; 0 = the server's own radius; the server clamps to [2, VacuumRadius] and stores/returns the clamped value
  u16  filterCount       0..32 hard (reader cap), server soft cap = ParamKey.PrefsFilterMax (BadRequest above it)
  repeat filterCount:
    Str(96) token        shared-name token, e.g. "$item_wood"
```
The wire allows 96 bytes per token; **the server refuses the whole Set (`BadRequest`) when any token is longer than 64 characters** (its `ContainerPrefs.MaxTokenLength`), so Alice never sends a longer one (shared names are far shorter in practice). Radius is also clamped by the server to [2, the current `VacuumRadius`]; if an admin lowers `VacuumRadius` later, a larger stored value still applies only up to the new one, and Alice shows the smaller figure.

**QueryContainerPrefs** request: `Ref zdoid`. Reply `Ok`: `bool canEdit` + `ContainerPrefs`. Other statuses: `Denied` (privacy / ward: the player may not even see it),
`OutOfRange` (beyond `AliceLinkOpenRange`), `NotFound` (not a container the server knows), `Disabled`. A chest with no record answers the defaults above.

**SetContainerPrefs** request: `Ref zdoid` + `u8 mask` (`PrefsField`) + `ContainerPrefs`. **Only the fields whose mask bit is set are applied**; the others in the body are
ignored (send defaults). Reply `Ok`: `ContainerPrefs` AS STORED (clamped, deduplicated, filter truncated never - over the cap is `BadRequest`). `Denied`, `OutOfRange`,
`NotFound`, `BadRequest` (empty mask, unknown mask bit, token not starting with `$`, over `PrefsFilterMax`, Radius negative or NaN), `Disabled`.
Idempotent, never a toggle. A record equal to the defaults is removed server-side. Minimum interval 0.1 s per peer (as in the note).

**Push ContainerPrefsChanged** (optional for the first server build; Alice handles it if it arrives): `Ref zdoid` + `ContainerPrefs`, to paired VacuumCoop peers within 64 m of the chest.

## 6. VacuumMoved (push, server to client)

```
u16  count            1..8
repeat count:
  Str(96) item        shared-name token that really moved
  u16     amount      what was moved (not what was offered)
  i32     chestPrefab prefab hash of the receiving chest
  u8      distance    metres from the receiving player to the chest, rounded, capped 255
```
Sent only after a real chest write (note section 7). Alice words it ("+12 Wood -> Wood Chest") and rate-limits its own toasts.

## 7. Client rules (what Alice guarantees; the server stays safe even if it did not)

### 7.1 Answering a ReleaseOffer - decided per stack, in the frame the push is handled, in this order
1. `ZDOMan.instance.GetZDO(zdoid)` is null -> `released:false, Gone`.
2. `!zdo.IsOwner()` -> `NotOwner`.
3. Local player missing / dead / teleporting / loading, the instance of the stack is not loaded (`ZNetScene.instance.FindInstance(zdo.m_uid)` null), the instance has no `ItemDrop`, or the link is not `Welcomed` -> `Busy`.
4. **The player is on it** -> `PlayerOnIt`. This is the rule that matters; it is exactly what vanilla's own pickup would do, read from the 1.0.17 decompile
   (`Player.AutoPickup` `Player.cs:1743-1810`, `ItemDrop.Pickup`/`RequestOwn`/`PickupUpdate` `ItemDrop.cs:1610-1760`):
   - `Player.AutoPickup` runs in the player's FixedUpdate and, for every ItemDrop within `m_autoPickupRange` (2 m, measured from the player's position + 1 m up) that has
     `m_autoPickup`, is not a piece and is not a unique key the player already has, calls **`RequestOwn()` on a stack the player does NOT own - before it looks at bag room or weight**.
     So a stack released inside that radius is asked straight back by the player's own client (the server grants it: the player wins), and every refusal doubles
     `ItemDrop.m_ownerRetryTimeout` (0.2 s ... 30 s), which makes the item "ignore" the player. Releasing there is pointless and harmful, whatever the bag holds.
     **Rule: `PlayerOnIt` when `m_autoPickup && !IsPiece() && !player.HaveUniqueKey(name)` and the stack's transform is within `m_autoPickupRange + 0.75 m` of the player's position + 1 m up**
     (the 0.75 m covers collider extent; `Physics.OverlapSphere` tests colliders, not pivots). I do not read the private `m_enableAutoPickup` toggle (no reflection): conservative.
   - `IsInvoking("PickupUpdate")` on the ItemDrop (the player pressed E on a stack that was not theirs and is waiting for the grant) -> `PlayerOnIt`.
5. Otherwise **release**: `long server = ZNet.instance.GetServerPeer().m_uid`; `zdo.SetOwner(server)`; `ZDOMan.instance.ForceSendZDO(server, zdo.m_uid)`; then read `zdo.OwnerRevision` and `zdo.DataRevision`
   and answer `released:true` with both. If anything throws after `SetOwner` the answer is simply not sent (the server's offer expires; the stack is an ordinary server-owned ground stack).
6. After a release Alice does **nothing** to that stack (no re-request, no instance tweak).
`SetOwner` is the only thing Alice changes. Alice never destroys, moves or edits an item; ZERO ITEM LOSS: the worst client failure leaves a ground stack with whoever the game says owns it.

### 7.2 Gating
Offers are processed only when `LinkClient.Has(Feature.VacuumCoop)` and `AliceConfig.VacuumCooperation`; otherwise the push is ignored (a client that did not negotiate is never offered anything anyway).
Nudges need `VacuumFlags.Nudge` and `AliceConfig.VacuumNudge`; the prefs window needs `VacuumFlags.Prefs`; toasts need `VacuumFlags.Toasts` and `AliceConfig.VacuumToasts`.

### 7.3 Nudge
A Harmony postfix on `ItemDrop.Awake` notes the ZDOID of a drop this client owns whose spawn time (`ZDOVars.s_spawnTime`, stored by `ItemDrop.Awake` as `ZNet.instance.GetTime().Ticks`) is less than 2 s old by that same clock. Ids are batched, deduplicated, capped at 16 per request and one request per 250 ms.
Link not active or flag off: the patch body returns at once (zero cost, vanilla behaviour).

### 7.4 Chest settings (client-only UI, no wire impact)
IMGUI window (shared `GiltFrameTheme` / `UIFocus`), opened by a key while looking at a chest and from a button row in the container window. It queries on open, edits through `SetContainerPrefs` with a mask of the
one field touched, shows the server's stored answer, and refreshes on `ContainerPrefsChanged`. "Learn" = Filter := the distinct item tokens currently inside the open chest (<= `PrefsFilterMax`; a message when truncated).
There is no hover query (answers your question 2: the server needs no cache).

## 8. Where I deviate from, or add to, the server note - please push back

1. **`SetContainerPrefs` carries a field mask** and applies only the masked fields (the note says "replaces the whole record"). Reason: two players editing one base no longer clobber each other's fields from a stale read, and a later pref
   (CraftSource, SupplySource, Enhanced) can be added without old clients erasing it. `Mask = All` is exactly the whole-record replace, so the server can implement the replace first and the merge is ten lines.
2. **`PlayerOnIt` is deliberately broad** (anything within 2.75 m of the player that vanilla's auto-pickup would claim, whatever the bag holds) because of the `RequestOwn`-before-room order above. Expect a stack that lies
   next to an Alice player with a full bag to be refused on every offer. Suggest an **escalating backoff for repeated `PlayerOnIt` on the same stack** (2 s, 4 s, 8 s ... cap 30 s, reset when the stack is gone or the answer is `released:true`) so such a stack
   costs one tiny entry per 30 s instead of every 2 s.
3. **`Busy`** is also what Alice answers when the owned ZDO has no loaded instance (cannot judge safely) and when the link is not ready; backoff 4 s as in the note.
4. **No hover prefs query**; prefs are read when the window opens and returned by every Set (your question 2).
5. **Both revisions in the answer**: agreed (your question 3). Read after `SetOwner`/`ForceSendZDO`, as specified.
6. **Reason set** `PlayerOnIt / Gone / NotOwner / Busy` is enough (your question 1); no `AlreadyPickedUp`.
7. **Nudge reply form**: a reply per nudge is fine (your question 4).
8. `ReleaseAnswer` needs **no per-op minimum interval** (section 3).
9. `ContainerPrefsChanged` push may be left out of the first server build.

## 9. Tests I will add on my side (plain .NET, `tests/LinkTests`)
Round trip and truncation of every new message, golden bytes for each layout in this file, count and string caps, the fuzz pass extended to the new ops/pushes, and the pure decision function of 7.1 (`ReleaseRules.Decide(...)`
over plain numbers: owner, instance loaded, distance, flags) swept over its boundaries. The game-facing responder is thin enough to read.
