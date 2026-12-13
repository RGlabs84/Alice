# Alice 0.15.1: the gate record (Order of Ops v1 steps 1-12), ships with Wonderland 1.13.1

## THE RELEASE: the gate on DLL 72a2ad72, 2026-12-13

The DLL that ships: **sha256 72a2ad72082c76596dc5d6bda9b02e5e47055977c5c88688798e1992004d1d95** (commit `dac49a4`: the tooltip fix and the
pinned line endings). Every run below names it in its own `dll.sha256`, beside Wonderland 8bcf05b9ee3f9377738cd3fd594ce91796c834c84afd224c688bb471f9facffb.
Evidence: `evidence/2026-12-13/72a2ad72/` (copies of each run's result files, the home path written as `%USERPROFILE%`; the originals stay in the runs,
and their sha256 values are in `DESIGN-CHECK.tsv`'s header).

**The same hash, three ways** (the line endings pinned by `.gitattributes`, `* text=auto eol=crlf`, shell scripts `eol=lf`): built in place,
built from a clean `git archive dac49a4`, and rebuilt after the empty commit `0351569`: 72a2ad72 three of three.

**What the retest covered** (the owner, 2026-12-13: "Only what the fix touches"): the diff from 854957aa is `UI/PanelKit.cs` (+13 lines: `PanelKit.Begin`
clears `GUI.tooltip`, `DrawTooltip` records what it drew) and line endings (identity bytes only, no IL). The changed lines run only from the three
windows' `OnGUI`, which a headless client never calls (run 20261213-160656: 0 `OnGUI` calls). So the offline steps, the fold, the windows (phase U) and
every phase never run before were run on 72a2ad72; the headless live test is CARRIED from 854957aa (below).

| Step | Verdict line | Where it comes from |
|:--|:--|:--|
| 1a line endings match the checkout | PASS, every tracked text file reads as a checkout writes it | chain-20261213-151446 |
| 1 build, Release | PASS (exit 0), 0 Warning(s), 0 Error(s) | chain-20261213-151446 |
| 2 reference check, client | PASS (exit 0), RESULT: OK | chain-20261213-151446 |
| 3 offline: LinkTests, translations (9L) | PASS, OK - 460 checks passed; check_translations: 0 failed of 10432 checks | chain-20261213-151446 |
| 4 stage the DLL and PDB | PASS, DLL sha256 72a2ad72...1d95 | chain-20261213-151446 |
| 5 build the e2e driver | PASS (exit 0), 0 Warning(s), 0 Error(s) | chain-20261213-151446 (rebuilt since for rig fixes, driver only) |
| 6 server smoke | not applicable: Alice is a client mod (Wonderland's smoke is in its own record) | |
| 7 joint live test with Wonderland | CARRIED: `VERDICT: FAIL - 404 pass, 2 fail, 1 soft of 407` on 854957aa, the two FAILs the phase-list fault (T and A never ran; since fixed); the 404 passing checks carried with the diff above | run 20261213-124317 (Alice 854957aa, this Wonderland) |
| 7, the phases never run before, on 72a2ad72 | T, A, J, I, Y: `VERDICT: FAIL - 78 pass, 2 fail of 80` (T4-race and H19: rig faults, fixed); then T, J, I: `FAIL - 65 pass, 1 fail of 66` (D-bag-6: phase order, below); then J, I: `VERDICT: PASS - 54 pass, 0 fail, 0 soft of 54` | runs 20261213-173547, -174505, -175819 |
| 7, the windows (phase U) on a real screen | `VERDICT: PASS - 44 pass, 0 fail, 0 soft of 44`: U06-tip-shown, U07-no-stale-tip, U07c-control PASS | run 20261213-171613 |
| 7, the Keeper Stone craft phase (Q), with Away from Home 8066ca36 | `VERDICT: PASS - 51 pass, 0 fail, 0 soft of 51`; Q6-grid and Q7-settings-find PASS; H05 and H25 PASS with both mods patching `ZRoutedRpc.RPC_RoutedRPC` | run 20261213-161339 |
| 8 client autotest | the live test above is the client test (a real client against a real server) | |
| 9 two-player test | see "Step 9" below | |
| 10 pictures | the README's 7 pictures carry `still_true_in` 0.15.1 (screenshots/shots.json); no new picture | |
| 11 design check | `23 claims - 19 pass, 0 broken, 0 missing, 4 not assessed` (exit 0) | `DESIGN-CHECK.tsv`, fed the stripped copies beside each run |
| 12 fold, then the hash and stamp checks | fold exit 0; `PASS the zip's DLL is the staged and tested DLL` (72a2ad72); `PASS the zip's entries all carry its build time` | chain-20261213-151446 |

- **Why T4-race failed in 173547:** Wonderland answers a second `CraftReserve` from one player inside 0.05 s with RateLimited
  (`Subsystems/Companion/CompanionLink.cs:726`, enforced at `:781`); both requests went in one frame. That run's line ("answers Ok / RateLimited",
  T4-books and T4-ledger PASS) is the evidence that nothing is granted twice. The check now sends the second request 0.25 s after the first grant,
  while it holds 15 of 20: `PASS T4-race … the first Ok, the second Insufficient` (run 174505).
- **Why H19 failed in 173547:** phase I (show) stocked Iron (Swamp) in chests, above the test world's BlackForest ceiling, and Wonderland's
  detect-only ItemIntegritySweep flagged it. Show now stocks TrollHide; `PASS H19-no-security-flags` (runs 174505, 175819). H19 was not widened.
- **D-bag-6:** PASS in 173547 and in 175819; FAIL in 174505 because gear (J) left a 9-row bag and Alice never lowers a bag (`Containers/RowMath.cs:50-58`,
  as the server setting says: "Least rows"). Show now starts from the game's 4 rows (rig only); 175819 is that order with the fix.
- **Rig fixes made on the way, test code only (tests/e2e, kept out of git by the owner's choice):** one phase table (five phases had never run in an
  "all" run), the roles' results file and their judge-only mode, H02 for the server crash, H07 needing reservations only when craft or build ran,
  T building its own craft site, the tooltip checks (a sentinel for U07; Fatty's `RealCursor.cs` for U06, as it is).

### The package that ships (the zip that was tested; never refold it)

- `HexiumDist/Alice-v0.15.1.zip`, 317,779 bytes, sha256 **47d71e3985d7394fc2181b2dcebc22cbd93ac3467cb7b3e8d43751c8d2e6c63b**.
- Every entry stamped 2026-12-13 15:20:40, local time (the owner's "The build time"). The DLL inside: 72a2ad72...1d95, the staged DLL.
- The README inside it is LF, as the forge writes it; the copy on disk is CRLF since `b816dd3` (the checkout's endings). The zip's is what ships.
- Retired, never shipped: 1e93082's 854957aa zips a8c960ef (1980 stamp) and be85c292 (the trial fold).

### The upgrade case on that zip (the install-and-load check)

`VERDICT: PASS (0 failed of 13 checks)`, run `upgrade-20261213-180311`, 0.15.0 from Gale's download cache stamped 1980-01-01 as v0.15.0's fold did:
- control, second start: `PASS the 1980-stamped update loads under the OLD cached metadata, the fault the case must be able to see (Loading [Alice 0.15.0])`
- real, the update in place: `PASS DLL sha256 72a2ad72082c = the zip's, write time 2026-12-13 20:20:40 UTC (old 1980-01-01 05:00:00 UTC; zip entry 2026-12-13 15:20:40)`
- real, second start: `PASS BepInEx reports the new version (Loading [Alice 0.15.1])`
- Every start: no Valheim from the rig's own folder left running (0 left); the registry exactly as before.

### Step 9

Met by Alice's live test, phase T (run 20261213-174505), for the server deciding against another party's property (another player's private
chest and active ward, a forged hint, a second request while a grant holds); plus the three role runs (20261213-152650 vanilla view,
20261213-153225 client crash, 20261213-154600 server crash and restart), for the vanilla client's view and state across a crash. Each role's verdict was
recomputed offline by the corrected runner from the run's own files; the runs were not repeated (vanilla `PASS 28 of 28`, client crash `PASS 25 of 25`,
server crash `PASS 29 of 29`); the judge was shown able to fail on four edited copies (`72a2ad72/judge-can-fail-copy*.txt`).
NOT ASSESSED by the standard's own limits: two real clients at once, a second player's own input, a second person's judgement.

### NOT ASSESSED

- S1, the Menus schema's other rules of the existing windows: rule 7 is proven (D7.1); the rest were not re-checked in this release.
- S4: Alice has no gameplay settings of its own (the server's link parameters decide); not ServerSync by design.
- D5.5a, the vacuum message naming a container kept inside a piece: no run shows it.
- D9L.1, Wonderland's English messages shown in the player's language: offline only (LinkTests, the translation checker); no live check.
- Two real clients at once, a second player's own input, a second person's judgement (the standard's limits).
- The Hexium installer and r2modman: whether they keep the zip's entry times (Gale does not).
- U06 brought the game window forward once (RealCursor's Alt tap, as ruled); a run where it cannot would be NOT ASSESSED by name.
