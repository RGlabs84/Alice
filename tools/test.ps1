# tools/test.ps1 - the Windows port (2026-12-13) of tools/test.sh, written from that file as it stands: runs the plain-.NET
# wire-protocol tests (no game needed). Exit code 0 = every check passed.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test.ps1
#
# THE MEMORY GATE (the owner, 2026-10-11: "use the memory gate"). A dotnet build or test run is a heavy job on this shared machine, so it goes
# through %USERPROFILE%\valheim-testbed\heavy.ps1 (the Windows port of heavy.sh: lanes, a memory cap, START/END lines in heavy.log).
# ALICE_GATED marks "already inside the gate" so the tools can call each other without taking a lane twice (a deadlock).
$ErrorActionPreference = "Stop"
$Gate = if ($env:HEAVY_PS1) { $env:HEAVY_PS1 } else { "$env:USERPROFILE\valheim-testbed\heavy.ps1" }
if (-not $env:ALICE_GATED -and (Test-Path $Gate)) {
    $env:ALICE_GATED = "1"
    $cap = if ($env:ALICE_GATE_CAP) { $env:ALICE_GATE_CAP } else { "4G" }
    & powershell -NoProfile -ExecutionPolicy Bypass -File $Gate $cap alice-test powershell -NoProfile -ExecutionPolicy Bypass -File $PSCommandPath @args
    exit $LASTEXITCODE
}
Set-Location (Join-Path $PSScriptRoot "..")
$Dotnet = if ($env:DOTNET) { $env:DOTNET } else { "dotnet" }
& $Dotnet run --project tests/LinkTests -c Release
exit $LASTEXITCODE
