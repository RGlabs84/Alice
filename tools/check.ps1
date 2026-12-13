# tools/check.ps1 - the Windows port (2026-12-13) of tools/check.sh, written from that file as it stands. Everything that must stay green
# before Alice is handed over: the wire/escrow/key-press tests on plain .NET, a Release build with 0 warnings and 0 errors, refcheck
# (every game member and Harmony target resolves against the current client assemblies), and (0.15.1, 9L) the translation checker.
# Exit code 0 = all four passed.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\check.ps1
#
# Each step prints a line that starts with PASS or FAIL (so a design check can cite it as offline:<text>), then one verdict line:
# "RESULT: PASS, 0 failed of 4 checks" or "RESULT: FAIL, n failed of 4 checks". A step that did not run is a FAIL, never a pass.
#
# THE MEMORY GATE (the owner, 2026-10-11: "use the memory gate"): the whole check is ONE job through %USERPROFILE%\valheim-testbed\heavy.ps1
# (4G by default, ALICE_GATE_CAP to change it). ALICE_GATED marks "already inside the gate" (tools\fold.py sets it), so a caller that is
# already gated does not take a second lane and wait for itself.
$ErrorActionPreference = "Stop"
$Gate = if ($env:HEAVY_PS1) { $env:HEAVY_PS1 } else { "$env:USERPROFILE\valheim-testbed\heavy.ps1" }
if (-not $env:ALICE_GATED -and (Test-Path $Gate)) {
    $env:ALICE_GATED = "1"
    $cap = if ($env:ALICE_GATE_CAP) { $env:ALICE_GATE_CAP } else { "4G" }
    & powershell -NoProfile -ExecutionPolicy Bypass -File $Gate $cap alice-check powershell -NoProfile -ExecutionPolicy Bypass -File $PSCommandPath @args
    exit $LASTEXITCODE
}
Set-Location (Join-Path $PSScriptRoot "..")
$Dotnet = if ($env:DOTNET) { $env:DOTNET } else { "dotnet" }
$R = if ($env:LIBS_TOOLS) { $env:LIBS_TOOLS } else { (Resolve-Path (Join-Path $PSScriptRoot "..\..\..\libs-Tools")).Path }
$ErrorActionPreference = "Continue"   # native tools write to stderr; the exit codes and the output decide
$failed = 0

Write-Output "== tests =="
$out = & $Dotnet run --project tests/LinkTests -c Release 2>&1 | ForEach-Object { "$_" }
$code = $LASTEXITCODE
$out | Select-Object -Last 3
$okLine = $out | Where-Object { $_ -match '^OK - (\d+) checks passed' } | Select-Object -Last 1
if ($code -eq 0 -and $okLine) { Write-Output "PASS tests: $okLine" } else { Write-Output "FAIL tests: exit $code, $(if ($okLine) { $okLine } else { 'no OK line' })"; $failed++ }

Write-Output "== build =="
$out = & $Dotnet build Alice.csproj -c Release 2>&1 | ForEach-Object { "$_" }
$code = $LASTEXITCODE
$out | Select-Object -Last 4
$warn = [bool]($out | Where-Object { $_ -match '^\s*0 Warning\(s\)' })
$err = [bool]($out | Where-Object { $_ -match '^\s*0 Error\(s\)' })
if ($code -eq 0 -and $warn -and $err) { Write-Output "PASS build: Release, 0 warnings, 0 errors" }
else { Write-Output "FAIL build: exit $code, $(if (-not $warn) { 'the build has warnings ' })$(if (-not $err) { 'the build has errors' })"; $failed++ }

Write-Output "== refcheck (against $R\1.0\client) =="
if (Test-Path "bin\Release\net472\Alice.dll") {
    $out = & $Dotnet run --project "$R\refcheck" -c Release -- bin/Release/net472/Alice.dll --refs "$R\1.0\client" --refs "$R" 2>&1 | ForEach-Object { "$_" }
    $code = $LASTEXITCODE
    $out | Select-Object -Last 4
    if ($code -eq 0 -and ($out | Where-Object { $_ -match 'RESULT: OK' })) { Write-Output "PASS refcheck: every member and Harmony target resolves against $R\1.0\client" }
    else { Write-Output "FAIL refcheck: exit $code, no 'RESULT: OK' line"; $failed++ }
} else { Write-Output "FAIL refcheck: not run, bin\Release\net472\Alice.dll is missing"; $failed++ }

Write-Output "== translations (9L) =="
$out = & python -I tools\check_translations.py 2>&1 | ForEach-Object { "$_" }
$code = $LASTEXITCODE
$out | Select-Object -Last 3
$last = $out | Where-Object { $_ -match '^check_translations: ' } | Select-Object -Last 1
if ($code -eq 0 -and $last -match '-> PASS') { Write-Output "PASS translations: $last" } else { Write-Output "FAIL translations: exit $code, $(if ($last) { $last } else { 'no verdict line' })"; $failed++ }

if ($failed -eq 0) { Write-Output "RESULT: PASS, 0 failed of 4 checks"; Write-Output "all green"; exit 0 }
Write-Output "RESULT: FAIL, $failed failed of 4 checks"
exit 1
