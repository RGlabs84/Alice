# gate-run.ps1 [-WonderlandDll PATH] [-WithScreen] [-Fold] [-Keeper AFH_DLL] [-Roles] [-Upgrade] [-Dry] : Alice's test chain, in the order of Order of Ops v1
# (libs-Tools\ORDER-OF-OPS-v1.md). New in 0.15.1 (until then Alice had no chain script, and its check and test rigs were .sh only:
# gaps under hard rule 1). Copied from AwayFromHome's tools\gate-run.ps1 (itself Fatty's): its Step function, hash line and bookkeeping.
#
# ONE GATE JOB PER STEP: started plainly, each step is its own heavy.ps1 call, the chain stops at the first step that does not pass, and
# the verdict is the worst step: FAIL over NOT ASSESSED over PASS. A step the chain did not run is NOT ASSESSED, by name.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\gate-run.ps1                       steps 1 to 5 (6 and 7: see below)
#   ... -Fold          step 12 BEFORE the screen steps: Alice's live rig installs the PACKED zip, so it must exist first
#   ... -WithScreen    the live test (tests\e2e\run-alice-e2e.ps1, a real server + a headless client): only on the owner's go;
#                      -WonderlandDll names the Wonderland build it runs against (else the rig's server-mods copy)
#   ... -Dry           prints the plan and runs nothing
#
# Steps:  1 build, warnings as errors (4G)   2 reference check, client (4G); Alice is a client mod: no server check
#   3 offline: tests\LinkTests and the translation checker tools\check_translations.py (4G each)
#   4 stage (PostBuild copies bin -> HexiumDist\plugins; hashes compared)   5 build the e2e driver against the staged DLL (4G)
#   6 server smoke: not applicable to a client mod (its server half is Wonderland's tools\server-smoke.ps1)
#   7 joint test with Wonderland = the live test; 8 the same run (it takes a client): both need -WithScreen
#   9 two-player: no rig   10 pictures on a review page (a person)   11 design check (DESIGN-CHECK.tsv, a person reads it)
#   12 fold (tools\fold.py: check, forge, zip) + the zip's DLL must be the staged one (4G)
param([string]$WonderlandDll = "", [switch]$WithScreen, [switch]$Fold, [switch]$Upgrade, [switch]$Roles, [string]$Keeper = "", [switch]$Dry)
$Mod = (Resolve-Path "$PSScriptRoot\..").Path
$LT = (Resolve-Path "$Mod\..\..\libs-Tools").Path
$Dll = "$Mod\bin\Release\net472\Alice.dll"
$Staged = "$Mod\HexiumDist\plugins\Alice.dll"
$Version = (Select-String "$Mod\Plugin.cs" -Pattern 'ModVersion = "([^"]+)"').Matches[0].Groups[1].Value
$Ev = "$env:USERPROFILE\valheim-testbed\autotest-alice\chains\chain-" + (Get-Date -Format yyyyMMdd-HHmmss)
$ErrorActionPreference = "Stop"
$Gate = "$env:USERPROFILE\valheim-testbed\heavy.ps1"
$PS = "powershell"; $PSArgs = @("-NoProfile", "-ExecutionPolicy", "Bypass", "-File")

$script:ran = @(); $script:worst = "PASS"; $script:notRun = @()
function Rank($v) { switch ($v) { "FAIL" { 3 } "NOT ASSESSED" { 2 } default { 1 } } }
function Note($n, $what, $verdict, $detail) {
    $script:ran += "step $n $what : $verdict $detail"
    Write-Output ("[chain] step {0,-2} {1,-46} {2}  {3}" -f $n, $what, $verdict, $detail)
    if ((Rank $verdict) -gt (Rank $script:worst)) { $script:worst = $verdict }
}
function Finish($why) {
    if ($script:worst -eq "PASS" -and $script:notRun.Count -gt 0) { $script:worst = "NOT ASSESSED" }
    $sha = if (Test-Path $Staged) { (Get-FileHash $Staged).Hash.ToLower() } else { "none staged" }
    $line = "==== CHAIN: $($script:worst) at $why ($($script:ran.Count) step result(s) reported; $($script:notRun.Count) NOT ASSESSED: $($script:notRun -join '; ')); staged DLL sha256 $sha"
    Write-Output $line
    New-Item -ItemType Directory -Force $Ev | Out-Null
    [IO.File]::WriteAllText("$Ev\chain.txt", (($script:ran + $line) -join "`n") + "`n", (New-Object System.Text.UTF8Encoding($false)))
    Write-Output "evidence: $Ev\chain.txt"
    exit $(switch ($script:worst) { "PASS" { 0 } "FAIL" { 1 } default { 4 } })
}
# One step through the memory gate. $ok = the exit codes that are a PASS; 4 (the rigs' NOT ASSESSED) stops the chain too.
function Step($n, $what, $cap, $label, [string[]]$cmd, [int[]]$ok = @(0)) {
    if ($Dry) { Write-Output "[plan] step $n $what : heavy.ps1 $cap $label $($cmd -join ' ')"; return }
    # Native tools write notes to stderr (the README forge does); under ErrorActionPreference Stop, Windows PowerShell 5.1 turns such a
    # line into a terminating error through 2>&1 and kills the chain - and, through the gate's job object, the step with it (2026-12-13).
    $eap = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    $out = & $PS @PSArgs $Gate $cap $label @cmd 2>&1 | ForEach-Object { "$_" } | Where-Object { $_ -notmatch 'heavy\.ps1: waiting' }
    $code = $LASTEXITCODE
    $ErrorActionPreference = $eap
    New-Item -ItemType Directory -Force $Ev | Out-Null
    $out | ForEach-Object { "$_" } | Add-Content "$Ev\step-$n-$label.log" -Encoding utf8
    $tail = ($out | Where-Object { "$_" -match 'VERDICT|RESULT|failed of|checks passed|Error\(s\)|Warning\(s\)' } | Select-Object -Last 2 | ForEach-Object { "$_".Trim() }) -join " | "
    if (-not $tail) { $tail = ($out | Select-Object -Last 2 | ForEach-Object { "$_".Trim() }) -join " | " }
    $verdict = if ($ok -contains $code) { "PASS" } elseif ($code -eq 4) { "NOT ASSESSED" } else { "FAIL" }
    Note $n $what $verdict "(exit $code) $tail"
    if ($verdict -ne "PASS") { Finish "step $n $what" }
}
function ZipDllHash($zip, $entry) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $z = [IO.Compression.ZipFile]::OpenRead($zip); $s = $z.GetEntry($entry).Open(); $ms = New-Object IO.MemoryStream; $s.CopyTo($ms); $s.Dispose(); $z.Dispose()
    return [BitConverter]::ToString([Security.Cryptography.SHA256]::Create().ComputeHash($ms.ToArray())).Replace("-", "")
}
# the zip's entry stamps (owner, 2026-12-13: "The build time"): one time for every entry, never the old fixed 1980-01-01
function ZipStamps($zip) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $z = [IO.Compression.ZipFile]::OpenRead($zip)
    try { return @($z.Entries | ForEach-Object { $_.LastWriteTime.DateTime.ToString('yyyy-MM-dd HH:mm:ss') } | Sort-Object -Unique) } finally { $z.Dispose() }
}

Set-Location $Mod
$env:ALICE_GATED = "1"   # the tools this chain calls must not take a second lane: each step already holds one
Write-Output "[chain] Alice $($Version): Wonderland $(if ($WonderlandDll) { $WonderlandDll } else { 'the rig''s server-mods copy' }), screen $(if ($WithScreen) { 'ON' } else { 'off' }), fold $(if ($Fold) { 'ON' } else { 'off' }); evidence $Ev"

# 1a. Line endings (2026-12-13, as VikingOS's tools\gate-run.ps1 step 1a): a tracked text file whose working copy has other line endings than a
#     checkout writes builds another DLL from the same commit (the PDB id hashes the sources; the translations are embedded). Every tracked text
#     file must read w/crlf (.gitattributes "* text=auto eol=crlf"), a file marked eol=lf (the shell scripts) w/lf. No gate job: git only.
if ($Dry) { Write-Output "[plan] step 1a every tracked text file has the checkout's line endings (git ls-files --eol)" }
else {
    $drift = @(git -C $Mod ls-files --eol | Where-Object { $_ -notmatch 'attr/-text' -and $_ -notmatch 'w/-text' -and $_ -notmatch 'w/none' -and $(if ($_ -match 'eol=lf') { $_ -notmatch 'w/lf' } else { $_ -notmatch 'w/crlf' }) } | ForEach-Object { ($_ -split "`t")[-1] })
    Note "1a" "line endings match the checkout" $(if ($drift.Count -eq 0) { "PASS" } else { "FAIL" }) $(if ($drift.Count -eq 0) { "every tracked text file reads as a checkout writes it" } else { "$($drift.Count) file(s) differ: " + ($drift -join ", ") + " (rewrite with the checkout's endings)" })
    if ($drift.Count -gt 0) { Finish "step 1a line endings" }
}
Step 1 "build, Release" "4G" "alice-build" @("dotnet", "build", "Alice.csproj", "-c", "Release", "-nologo", "-v", "q", "-warnaserror")
Step 2 "reference check, client" "4G" "alice-refcheck" @("dotnet", "run", "--project", "$LT\refcheck", "-c", "Release", "--", $Dll, "--refs", "$LT\1.0\client", "--refs", $LT)
Step 3 "offline: tests\LinkTests" "4G" "alice-linktests" @("dotnet", "run", "--project", "tests\LinkTests", "-c", "Release")
Step 3 "offline: the translation checker (9L)" "4G" "alice-translations" @("python", "-I", "tools\check_translations.py")

if ($Dry) { Write-Output "[plan] step 4 compare bin and HexiumDist\plugins (PostBuild copies them; no gate job)" }
else {
    $a = (Get-FileHash $Dll).Hash; $b = if (Test-Path $Staged) { (Get-FileHash $Staged).Hash } else { "none" }
    Note 4 "stage the DLL and PDB" $(if ($a -eq $b) { "PASS" } else { "FAIL" }) "DLL sha256 $($a.ToLower()) (staged $($b.Substring(0, [Math]::Min(12, $b.Length)).ToLower()))"
    if ($a -ne $b) { Finish "step 4 stage" }
}
Step 5 "build the e2e driver (against the staged DLL)" "4G" "alice-driver-build" @("dotnet", "build", "tests\e2e\AliceE2E.csproj", "-c", "Release", "-nologo", "-v", "q", "-p:AliceDll=$Staged")
$script:notRun += "step 6 server smoke (not applicable: Alice is a client mod; see Wonderland's tools\server-smoke.ps1)"

if ($Fold) {
    Step 12 "fold: check, README, CHANGELOG, zip" "4G" "alice-fold" @("python", "-I", "tools\fold.py", "--no-check")
    if (-not $Dry) {
        $zh = ZipDllHash "$Mod\HexiumDist\Alice-v$Version.zip" "plugins/Alice.dll"
        $same = $zh -eq (Get-FileHash $Staged).Hash
        Note 12 "the zip's DLL is the staged and tested DLL" $(if ($same) { "PASS" } else { "FAIL" }) "zip $($zh.Substring(0,12).ToLower()), staged $((Get-FileHash $Staged).Hash.Substring(0,12).ToLower())"
        if (-not $same) { Finish "step 12 hash check" }
        $zipPath = "$Mod\HexiumDist\Alice-v$Version.zip"
        $st = ZipStamps $zipPath
        $stampOk = ($st.Count -eq 1) -and ($st[0] -notlike '1980-*')
        Note 12 "the zip's entries all carry its build time" $(if ($stampOk) { "PASS" } else { "FAIL" }) "zip sha256 $((Get-FileHash $zipPath).Hash.ToLower()), stamped $($st -join ', ')"
        if (-not $stampOk) { Finish "step 12 stamp check" }
    }
} else { $script:notRun += "step 12 fold and the hash check (needs -Fold)" }

# the short runs BEFORE the long live test (the coordinator's ruling of 2026-12-13: a short run that could send a DLL back goes first, so the long
# run is spent once). K: crafting from a Keeper Stone's store with Away from Home on both sides, the keeper phase alone (Away from Home D8.4).
if ($WithScreen -and $Keeper) {
    $k = @($PS) + $PSArgs + @("tests\e2e\run-alice-e2e.ps1", "-Phases", "keeper", "-Afh", $Keeper, "-Timeout", "900")
    if ($WonderlandDll) { $k += @("-Wonderland", $WonderlandDll) }
    Step "9k" "crafting from a Keeper Stone's store (keeper phase alone, Away from Home on both sides)" "6G" "alice-keeper" $k
} elseif ($Keeper) { $script:notRun += "step 9k keeper phase (needs -WithScreen)" }
# step 9, the parts phase T cannot show (Autotester Standard v2.2 section 5: "state that must survive a server restart, a second client's view"):
# tests\e2e\run-alice-roles.ps1, one gate job each, one client at a time (the Linux rig's --role vanilla / --role crash, ported 2026-12-13)
if ($WithScreen -and $Roles) {
    foreach ($r in @(@("9v", "a client without Alice on the Alice-enabled server notices nothing", "alice-role-vanilla", @("-Role", "vanilla")),
                     @("9c", "the client killed with materials in escrow: handed back, totals exact", "alice-role-crash-client", @("-Role", "crash", "-Crash", "client")),
                     @("9s", "the server killed after a save with materials in escrow, restarted: the journal hands them back", "alice-role-crash-server", @("-Role", "crash", "-Crash", "server")))) {
        $cmd = @($PS) + $PSArgs + @("tests\e2e\run-alice-roles.ps1") + $r[3]
        if ($WonderlandDll) { $cmd += @("-Wonderland", $WonderlandDll) }
        Step $r[0] "step 9 role: $($r[1])" "6G" $r[2] $cmd
    }
} else { $script:notRun += "step 9 roles: vanilla view, client crash, server crash and restart (needs -WithScreen -Roles)" }
if ($WithScreen) {
    $e2e = @($PS) + $PSArgs + @("tests\e2e\run-alice-e2e.ps1")
    if ($WonderlandDll) { $e2e += @("-Wonderland", $WonderlandDll) }
    Step 7 "joint live test with Wonderland (headless client)" "6G" "alice-e2e" $e2e
} else { $script:notRun += "steps 7 and 8 the live test with Wonderland (tests\e2e\run-alice-e2e.ps1: needs -WithScreen, a fold, and the owner's go)" }
# the upgrade case (the coordinator's addition of 2026-12-13, not a studio standard): the published 0.15.0 installed and started, the folded zip
# extracted over it keeping its times and BepInEx's cache, started again: BepInEx must report the new version (tools\upgrade-case.ps1)
if ($Upgrade -and $Fold) {
    $old = "$env:APPDATA\com.kesomannen.gale\cache\Wubarrk-Alice\0.15.0\BepInEx\plugins\Wubarrk-Alice"
    Step "12u" "upgrade case: 0.15.0 -> $Version, BepInEx's cache kept" "6G" "alice-upgrade" (@($PS) + $PSArgs + @("tools\upgrade-case.ps1", "-Name", "Alice", "-Folder", "Wubarrk-Alice",
        "-OldVersion", "0.15.0", "-NewVersion", $Version, "-NewZip", "$Mod\HexiumDist\Alice-v$Version.zip", "-OldDir", $old,
        "-Base", "$env:USERPROFILE\valheim-testbed\autotest-alice", "-Game", "$env:USERPROFILE\valheim-testbed\autotest-alice\server-game"))
} elseif ($Upgrade) { $script:notRun += "step 12u upgrade case (needs -Fold: it installs the zip this chain folded)" }
else { $script:notRun += "step 12u upgrade case (needs -Upgrade)" }
$script:notRun += "step 9 with two real clients at once, a second player with its own input, a second human's judgement (Autotester Standard v2.2 section 5, what it still cannot do: one Steam account); the two-party case runs inside step 7 as phase T (H34), restart and a vanilla client's view as steps 9v, 9c, 9s"
$script:notRun += "step 10 pictures approved on a review page (a person)"
$script:notRun += "step 11 design check (DESIGN-CHECK.tsv: python -I %USERPROFILE%\.claude\skills\design-check\scripts\design_check.py --project .)"
if ($Dry) { exit 0 }
Finish "the end"
