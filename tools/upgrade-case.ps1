# upgrade-case.ps1: does BepInEx load an update as the NEW version? (written 2026-12-13, the owner's ruling "The build time" on zip stamps)
#
# THE FAULT. BepInEx caches each plugin's metadata (name, version, dependencies, process filters) in BepInEx\cache\chainloader_typeloader.dat,
# keyed on the DLL's path and its write time: TypeLoader.FindPluginTypes reuses the cached entry when File.GetLastWriteTimeUtc(path).Ticks equals
# the cached Timestamp (BepInEx 5.4.2360, the BepInExPack_Valheim in libs-Tools: TypeLoader.cs:87, written at :192; the cache is on by default,
# BepInEx.cfg [Caching] EnableAssemblyCache = true). A dedicated server runs the same Chainloader (Chainloader.cs:328, not gated by IsHeadless).
# A zip whose entries all carry 1980-01-01 gives every version's DLL the same write time when it is extracted with its times kept (Windows
# Explorer, Expand-Archive, unzip): the new code then loads under the old cached metadata. Gale does not keep the times (it extracts into its
# cache with the extraction time), so a Gale install is not affected either way.
#
# THE CASE, on this rig's own dedicated server and a throwaway BepInEx profile, run twice:
#   real     install the old version, start once (BepInEx writes its cache), extract the NEW zip over it keeping the zip's times and keeping
#            BepInEx\cache, start again: BepInEx must report "Loading [<Name> <new version>]".
#   control  the same, but the new zip's entries restamped to 1980-01-01 (what the fold did before 1.13.1 / 0.15.1): BepInEx should report the
#            OLD version. That shows the case can see the fault; if the control loads the new version anyway, the real case proves nothing and
#            the verdict is NOT ASSESSED.
# Every start is stopped with Stop-RigGame (stop-game.ps1): the run never returns while a game it started is alive.
#
# upgrade-case.ps1 -Name <BepInPlugin name> -Folder <plugins subfolder> -OldVersion x -NewVersion y -NewZip <zip> -Base <rig folder>
#                  -Game <rig's own server copy> (-OldZip <zip> | -OldDir <folder holding the old DLL/PDB, stamped 1980 as the old fold did>)
# Exit: 0 PASS, 1 FAIL, 4 NOT ASSESSED, 2 or 3 could not run.
param([Parameter(Mandatory)][string]$Name, [Parameter(Mandatory)][string]$Folder, [Parameter(Mandatory)][string]$OldVersion,
      [Parameter(Mandatory)][string]$NewVersion, [Parameter(Mandatory)][string]$NewZip, [Parameter(Mandatory)][string]$Base,
      [Parameter(Mandatory)][string]$Game, [string]$OldZip = "", [string]$OldDir = "", [int]$Wait = 240)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\stop-game.ps1"
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem

$LT = (Resolve-Path "$PSScriptRoot\..\..\..\libs-Tools").Path
$PackZip = "$LT\denikson-BepInExPack_Valheim-5.4.2360.zip"
$Stamp1980 = New-Object DateTime 1980, 1, 1, 0, 0, 0, ([DateTimeKind]::Local)
$Out = "$Base\upgrade-" + (Get-Date -Format 'yyyyMMdd-HHmmss')

foreach ($f in @($NewZip, $PackZip, "$Game\valheim_server.exe", "$Game\winhttp.dll")) { if (-not (Test-Path $f)) { Write-Output "upgrade: missing $f"; exit 2 } }
if (-not $OldZip -and -not $OldDir) { Write-Output "upgrade: give -OldZip or -OldDir"; exit 2 }
if (-not (Get-Process steam -ErrorAction SilentlyContinue)) { Write-Output "REFUSING: Steam is not running (the server cannot start SteamAPI without it)"; exit 3 }
$foreign = @(Get-Process valheim, valheim_server -ErrorAction SilentlyContinue)
if ($foreign.Count -gt 0) { Write-Output "REFUSING: a Valheim client or server is already running (pid $($foreign.Id -join ', ')): the owner may be playing, or another job is running"; exit 3 }
$used = @(Get-NetUDPEndpoint -ErrorAction SilentlyContinue | ForEach-Object LocalPort)
$Port = @(2592, 2594, 2596, 2598) | Where-Object { $used -notcontains $_ -and $used -notcontains ($_ + 1) } | Select-Object -First 1
if (-not $Port) { Write-Output 'upgrade: ports 2592-2599 are all in use'; exit 3 }
New-Item -ItemType Directory -Force $Out | Out-Null
$RegKey = 'HKCU\Software\IronGate'
cmd /c "reg export `"$RegKey`" `"$Out\registry-before.reg`" /y >nul 2>&1"

$checks = New-Object System.Collections.ArrayList
function Check($text, [bool]$ok) { [void]$checks.Add(@($text, $ok)) }
function Sha($path) { (Get-FileHash $path -Algorithm SHA256).Hash.ToLower() }

# a fresh BepInEx profile: the pack's core and its own BepInEx.cfg (the cache on, as shipped)
function New-Profile($dir) {
    $z = [IO.Compression.ZipFile]::OpenRead($PackZip)
    try {
        foreach ($e in $z.Entries) {
            if (-not $e.Name) { continue }
            if ($e.FullName -notmatch '^BepInExPack_Valheim/BepInEx/(core|config/BepInEx\.cfg)') { continue }
            $dest = Join-Path $dir ($e.FullName.Substring('BepInExPack_Valheim/'.Length) -replace '/', '\')
            New-Item -ItemType Directory -Force (Split-Path $dest) | Out-Null
            [IO.Compression.ZipFileExtensions]::ExtractToFile($e, $dest, $true)
        }
    } finally { $z.Dispose() }
    New-Item -ItemType Directory -Force "$dir\BepInEx\plugins\$Folder" | Out-Null
}

# a mod manager or a person that keeps the zip's times: plugins/* -> BepInEx\plugins\<Folder>\, each file's write time = its entry's time
function Install-Zip($zip, $dir, [switch]$As1980) {
    $z = [IO.Compression.ZipFile]::OpenRead($zip)
    try {
        foreach ($e in $z.Entries) {
            if (-not $e.Name -or $e.FullName -notlike 'plugins/*') { continue }
            $dest = "$dir\BepInEx\plugins\$Folder\" + ($e.FullName.Substring(8) -replace '/', '\')
            New-Item -ItemType Directory -Force (Split-Path $dest) | Out-Null
            [IO.Compression.ZipFileExtensions]::ExtractToFile($e, $dest, $true)   # .NET sets the write time from the entry
            if ($As1980) { [IO.File]::SetLastWriteTime($dest, $Stamp1980) }
        }
    } finally { $z.Dispose() }
}
function Install-Old($dir) {
    if ($OldZip) { Install-Zip $OldZip $dir; return }
    foreach ($f in Get-ChildItem $OldDir -File | Where-Object { $_.Extension -in '.dll', '.pdb' }) {
        $dest = "$dir\BepInEx\plugins\$Folder\$($f.Name)"
        Copy-Item $f.FullName $dest -Force
        [IO.File]::SetLastWriteTime($dest, $Stamp1980)
    }
}

# one start: up to "Chainloader startup complete", then stopped and waited out; answers the plugin's "Loading [...]" line and how many were left
function Start-Once($dir, $label) {
    $log = "$dir\BepInEx\LogOutput.log"
    Remove-Item $log -ErrorAction SilentlyContinue
    $env:SteamAppId = '892970'
    $p = $null; $line = $null; $left = -1
    try {
        $p = Start-Process -FilePath "$Game\valheim_server.exe" -WorkingDirectory $Game -PassThru -WindowStyle Hidden -ArgumentList @(
            '--doorstop-enabled', 'true', '--doorstop-target-assembly', "`"$dir\BepInEx\core\BepInEx.Preloader.dll`"",
            '-nographics', '-batchmode', '-name', 'UpgradeCase', '-port', "$Port", '-world', 'UpgradeCase', '-password', 'upgrade1234',
            '-public', '0', '-savedir', "`"$Out\saves-$label`"", '-logFile', "`"$Out\console-$label.log`"")
        $t0 = Get-Date
        while (-not $p.HasExited -and ((Get-Date) - $t0).TotalSeconds -lt $Wait) {
            Start-Sleep -Seconds 2
            if ((Test-Path $log) -and (Select-String -Path $log -Pattern 'Chainloader startup complete' -Quiet)) { break }   # the log appears only once BepInEx starts
        }
    }
    finally {
        $left = Stop-RigGame $p $Game
        Remove-Item Env:\SteamAppId -ErrorAction SilentlyContinue
    }
    if (Test-Path $log) {
        Copy-Item $log "$Out\LogOutput-$label.log"
        $line = @(Get-Content $log -Encoding utf8 | Where-Object { $_ -match "Loading \[$([regex]::Escape($Name)) " }) | Select-Object -First 1
    }
    return @($line, $left)
}

function Run-Case($case) {
    $dir = "$Out\$case"
    New-Profile $dir
    Install-Old $dir
    $oldDll = "$dir\BepInEx\plugins\$Folder\$Name.dll"
    $oldTime = (Get-Item $oldDll).LastWriteTimeUtc
    $r1 = Start-Once $dir "$case-1"
    Check "$case, first start: BepInEx loads the old version ($(if ($r1[0]) { $r1[0].Trim() } else { 'no Loading line' }))" ($r1[0] -match "Loading \[$([regex]::Escape($Name)) $([regex]::Escape($OldVersion))\]")
    Check "$case, first start: no Valheim process from this rig's own game folder is left running when the run ends ($($r1[1]) left)" ($r1[1] -eq 0)
    $cache = "$dir\BepInEx\cache\chainloader_typeloader.dat"
    Check "$case, first start: BepInEx wrote its plugin cache ($(if (Test-Path $cache) { "$((Get-Item $cache).Length) bytes" } else { 'none' }))" (Test-Path $cache)
    if ($case -eq 'control') { Install-Zip $NewZip $dir -As1980 } else { Install-Zip $NewZip $dir }
    $z = [IO.Compression.ZipFile]::OpenRead($NewZip)
    try { $e = $z.GetEntry("plugins/$Name.dll"); $ms = New-Object IO.MemoryStream; $s = $e.Open(); $s.CopyTo($ms); $s.Dispose()
          $zipSha = ([BitConverter]::ToString([Security.Cryptography.SHA256]::Create().ComputeHash($ms.ToArray())) -replace '-', '').ToLower()
          $entryTime = $e.LastWriteTime } finally { $z.Dispose() }
    $newTime = (Get-Item $oldDll).LastWriteTimeUtc
    Check ("$case, the update is in place, cache kept: DLL sha256 {0} = the zip's, write time {1:yyyy-MM-dd HH:mm:ss} UTC (old {2:yyyy-MM-dd HH:mm:ss} UTC; zip entry {3:yyyy-MM-dd HH:mm:ss})" -f (Sha $oldDll).Substring(0, 12), $newTime, $oldTime, $entryTime.DateTime) (((Sha $oldDll) -eq $zipSha) -and (Test-Path $cache))
    $r2 = Start-Once $dir "$case-2"
    $want = if ($case -eq 'control') { $OldVersion } else { $NewVersion }
    $ok2 = $r2[0] -match "Loading \[$([regex]::Escape($Name)) $([regex]::Escape($want))\]"
    $what = if ($case -eq 'control') { "the 1980-stamped update loads under the OLD cached metadata, the fault the case must be able to see" } else { "BepInEx reports the new version" }
    Check "$case, second start: $what ($(if ($r2[0]) { $r2[0].Trim() } else { 'no Loading line' }))" $ok2
    Check "$case, second start: no Valheim process from this rig's own game folder is left running when the run ends ($($r2[1]) left)" ($r2[1] -eq 0)
    return $ok2
}

"date $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss'); $Name $OldVersion -> $NewVersion; new zip $NewZip sha256 $(Sha $NewZip); old $(if ($OldZip) { "zip $OldZip sha256 $(Sha $OldZip)" } else { "files from $OldDir, stamped 1980-01-01 as the old fold did" }); BepInEx 5.4.2360; port $Port" | Tee-Object "$Out\run-info.txt"
$controlSaw = $false; $realOk = $false
try {
    $controlSaw = Run-Case 'control'
    $realOk = Run-Case 'real'
}
finally {
    cmd /c "reg export `"$RegKey`" `"$Out\registry-after.reg`" /y >nul 2>&1"
    if (Compare-Object (Get-Content "$Out\registry-before.reg") (Get-Content "$Out\registry-after.reg")) { cmd /c "reg delete `"$RegKey`" /f >nul 2>&1"; cmd /c "reg import `"$Out\registry-before.reg`" >nul 2>&1" }
    cmd /c "reg export `"$RegKey`" `"$Out\registry-restored.reg`" /y >nul 2>&1"
    Check "registry $RegKey exactly as before" (-not (Compare-Object (Get-Content "$Out\registry-before.reg") (Get-Content "$Out\registry-restored.reg")))
}

$nf = 0
foreach ($c in $checks) { $ok = $c[1]; if (-not $ok) { $nf++ }; Write-Output ("{0}  {1}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $c[0]) }
$why = if (-not $controlSaw) { 'the control did not reproduce the stale-cache fault, so the real case cannot show it is fixed' } else { '' }
# a control that did not reproduce the fault is not a failure of the mod: its checks are counted as not assessed, not failed
if (-not $controlSaw) { $nf-- }
$v = if ($nf -gt 0) { 'FAIL' } elseif ($why) { 'NOT ASSESSED' } else { 'PASS' }
Write-Output "==== VERDICT: $v  ($nf failed of $($checks.Count) checks)"
if ($why) { Write-Output "     not assessed because: $why" }
Write-Output "all output: $Out"
exit $(switch ($v) { 'PASS' { 0 } 'FAIL' { 1 } default { 4 } })
