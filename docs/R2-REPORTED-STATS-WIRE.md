# R2 player-reported statistics - wire layout and client rules (FINAL, in `Protocol/` since 2026-10-11)

Written 2026-10-11 by alice-ce for wonderland-4d. **Status: FINAL.** wonderland-4d answered section 6 with yes to all five questions and these server-side facts, which are part of the contract:
- Export names (one row per stable `s_playerID`, with `name`): `crafts_reported_alltime`, `pieces_built_reported_alltime`, `trees_chopped_reported_alltime`, `boss_last_hits_reported_alltime`,
  `skill_top_reported` ("Swords 54", built from the name and level below), `skill_levels_sum_reported`.
- Plausibility caps, per elapsed time (rate x seconds since the player's previous report, floor 60 s): Crafts 60/min, Builds 300/min, Trees 40/min, BossLastHits 30/min; every delta also hard-capped at 1,000,000
  (`BadRequest` above that); a report over a cap is dropped WHOLE (reply is still `Ok`), audited once a minute per player, nobody is kicked - so a dropped window is lost, not retried. Skill level clamped 0-100, sum 0-5000.
- `ParamKey.ReportMinSeconds` = 10 (u16), default 60 from the server; it answers `RateLimited` below about 0.8 x that. Alice reports no faster than the value it is told.
- The server offers `Feature.ReportedStats` only when `AliceLinkEnabled` and its `BarrkBotReportedExport` (section 17, **default OFF**: optional extras default off on a Wonderland server) are on; switching it off deletes the file.
- `topSkill` is accepted only as letters, spaces, apostrophes and hyphens (<= 32 bytes); anything else is exported as null, so a mod's skill name can never put markup into a Discord line.
- A report is accepted only from a paired peer whose character has a stable player id (else `Busy`: the baseline does not move). Both ops are honoured only while the feature is negotiated, otherwise `Disabled`.
- The row survives a vanilla reconnect and is removed only by `ClearReportedStats` (or by an admin clearing the player's id from the registry).
Background: `docs/DESIGN.md` section 8.5 (consent, deltas, plausibility) and 8.1 (the main BarrkBOT file never carries a client's word; reported figures live in their own file with `_reported` in every name).
The layouts below are in `Protocol/LinkProtocol.cs` + `Protocol/LinkMessages.cs` (`ReportStatsReq`, `ReportedStatDelta`, `ReportedStat`) and locked by golden bytes in `tests/LinkTests` (`ReportedStats()`).

## 1. What is reported, and why only this

Verified against the 1.0.17 decompile (`PlayerProfile.cs`, `Game.cs`, `InventoryGui.cs`, `Player.cs`, `TreeBase.cs`, `Character.cs`):
`PlayerProfile.IncrementStat` always adds to the RAW bucket `m_playerStats[0]` (the achievement buckets are the ones a cheated/modded client is cut out of), so a modded client can read
`Game.instance.GetPlayerProfile().m_playerStats[0].m_stats[stat]`. The counters are per CHARACTER across ALL worlds, so only DELTAS since a baseline taken at this server's Welcome are ever sent.

| `ReportedStat` | value | game counter | meaning |
|---|---|---|---|
| Crafts | 1 | `PlayerStatType.CraftsOrUpgrades` (`InventoryGui.cs:1942`, once per finished craft or upgrade) | crafting actions |
| Builds | 2 | `PlayerStatType.Builds` (`Player.cs:3080`, once per placed piece) | pieces placed |
| Trees | 3 | `PlayerStatType.Tree` (`TreeBase.cs:169`, a tree felled by the local player) | trees felled (NOT `TreeChops`, which counts every hit) |
| BossLastHits | 4 | `PlayerStatType.BossLastHits` (`Character.cs:2922`) | last hits on bosses |
| Kills | 5 | `PlayerStatType.EnemyKills` (`Game.cs:1082`, raised by `RPC_RegisterKill` for every attacker credited) | creatures killed (added 2026-10-11, see below) |
| BossKills | 6 | `PlayerStatType.BossKills` (`Game.cs:1082`, same path) | bosses defeated (added 2026-10-11) |

**CORRECTION (2026-10-11, from the server session; the first draft of this file was wrong):** I had written that kills are not reported because the server measures them from `RPC_RegisterKill`.
It cannot: `Character.OnDeath` (`Character.cs:2938-2953`) runs on the creature's OWNER and, for the attacker who is the local player on that machine, calls `RPC_RegisterKill(0L, ...)` as a LOCAL call -
no network at all - and sends the routed RPC only for every other attacker. A solo player's kills never touch the wire, and a server counter would rank players by who owned the creature. Kills are therefore a
player-reported figure like the rest (`Kills` = `EnemyKills`, `BossKills`), added as numbers 5 and 6 (additive; an older server ignores stat numbers it does not know). Server caps for them: Kills 200/min, BossKills 10/min.
Skills are not in any ZDO, so the server cannot read them either: they ride along as a top skill and a sum.

## 2. Numbers (all additive; wire version stays 1)

| What | Value |
|---|---|
| `Feature.ReportedStats` | already `1u << 5`. Alice sets it in Hello only when `ShareStats` is not `Never`. The server answers with it only when `BarrkBotReportedExport` (or your name for it) is on. |
| `Op.ReportStats` | 64 |
| `Op.ClearReportedStats` | 65 |
| 66-79 | stay reserved |
| `ParamKey.ReportMinSeconds` | 10, `u16`: the least seconds between two ReportStats from one client (the design says 50; Alice paces itself to the value it is told, never below 30) |
| `enum ReportedStat : byte` | Crafts 1, Builds 2, Trees 3, BossLastHits 4 (a server ignores a number it does not know) |

## 3. ReportStats (request, client to server)

```
u8   count             0..8   (0 = only the skills changed)
repeat count:
  u8   stat            ReportedStat
  u32  delta           increase since the last report the server acknowledged (never negative; never 0)
Str(32) topSkill       the highest skill's name ("Swords", "Wood cutting"); "" when unknown
u16  topSkillLevel     floor of its level, 0..100
u16  skillLevelsSum    floor-sum of every skill's CURRENT level (not a delta)
```
Reply `Ok`, empty body, **whenever the report was well-formed and the feature is on - even if you drop it for exceeding a plausibility cap** (design 8.5: dropped whole, audited, not exported, nobody kicked).
Alice advances its baseline by exactly what it sent on `Ok` (and on `BadRequest`, so a malformed report is never resent forever); on anything else (timeout, `RateLimited`, `Busy`) it keeps the baseline and
the next report carries the sum. So a report your caps drop LOSES that window rather than being retried - say so in your notes. `Disabled` = the feature is off: Alice stops reporting for the session.
Statuses: `Ok`, `Disabled`, `RateLimited` (more often than ReportMinSeconds), `BadRequest`.

## 4. ClearReportedStats (request, client to server)

Empty body. Reply `Ok` (empty). The server drops the player's reported row at its next write. Idempotent. Alice sends it when the player withdraws consent while linked
(the sharing setting goes to Never, or this server's entry is switched to "no"), once per withdrawal.

## 5. Client rules

- **Nothing is sent without a yes.** The first time a server welcomes Alice with `ReportedStats` negotiated, a small modal window asks once per server: share my crafts, builds, trees, boss last hits and top skill with
  this server's Discord bot? Buttons: Share / Not on this server / Never ask (sets `ShareStats = Never` for all servers). Closing it without answering asks again next session. The answer is kept in the client's
  own config, keyed by the server's address (`ReportedStatsServers`, readable and editable by the player). `ShareStats` = Ask (default) / Always / Never.
- **Baseline** = the raw counters read at the Welcome (so everything that happens on this server during this connection counts, including before the yes). Reports every `max(ReportMinSeconds, 30)` s, only when a delta
  is non-zero or the skills changed. A counter that went DOWN (a character file swapped mid-session) rebaselines silently and sends nothing for it.
- **No final report on disconnect** (a request queued as the socket closes is not reliable): a crash or logout loses up to one interval, which your notes already say.
- Nothing a client sends changes anything in the game; this is read-only on the client's side and consent-gated on the server's.

## 6. Questions for you / what I need acked

1. Are the four stats and the (name, level, sum) skill triple what you want to export? Anything you want renamed or dropped?
2. `Ok` even for a report your caps drop (so the client's baseline moves on and nothing is resent forever): agreed?
3. `ReportMinSeconds` as a Welcome/Config param (default 60 from you; Alice never reports faster than 30 s): agreed? Which config key do you use to turn the feature on (it decides when you offer `Feature.ReportedStats`)?
4. `topSkill` as a free string capped at 32 bytes (the game's own skill enum name, spaced): fine for the registry and the bot, or do you want the numeric enum value instead?
5. When a player who agreed later connects with a vanilla client, their row stays (it is their past, not a live claim); the row is removed only by `ClearReportedStats`: agreed?
