# Start a detached session, or verify a byte-identical newly installed copy.
# Keep the current playset as-is and never call the game's slot writer.
[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$Copy,[switch]$VerifyInstalledCopy,
    [switch]$AllowMissingContent)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$artifacts = Join-Path $root 'artifacts'
$sessions = Join-Path $artifacts 'sessions'
$source = Get-Item -LiteralPath $Copy
if (!$source.FullName.StartsWith("$artifacts\",[StringComparison]::OrdinalIgnoreCase) -or
    $source.Extension -ne '.cok' -or ($source.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
    throw 'Use a detached .cok under workspace artifacts.'
}
if (Get-Process -Name Cities2 -ErrorAction SilentlyContinue) { throw 'Close Cities II before starting a copy.' }
if (!(Get-Process -Name steam -ErrorAction SilentlyContinue)) { throw 'Start Steam first.' }
$data = (Resolve-Path -LiteralPath $env:CSII_USERDATAPATH).Path
$mods = (Resolve-Path -LiteralPath (Join-Path $data 'Mods')).Path
if (Get-ChildItem -LiteralPath $mods -Force) { throw 'Stage the dev build separately first.' }
if (Test-Path -LiteralPath (Join-Path $data 'runOnce.txt')) { throw 'The game has a pending launch request.' }
$config = Get-Content -Raw -LiteralPath (Join-Path $data '.cache\Mods\playset_config.json') | ConvertFrom-Json
$active = @($config.playsets | Where-Object id -eq $config.activePlaysetId)
$ids = @($active.mods | Where-Object isEnabled | Select-Object -ExpandProperty sourceId)
if ($ids -contains '174557') { throw 'Another copy of Noodle is active.' }
if ($ids -notcontains '74604') { throw 'Anarchy is unavailable for the requested copy test.' }
foreach ($parent in $artifacts,$sessions,$mods) {
    if ((Get-Item -LiteralPath $parent).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Unexpected link $parent" }
}
$id = 'NoodleCopy-' + [guid]::NewGuid().ToString('N')
$out = Join-Path $sessions $id
$stage = Join-Path $mods $id
$null = New-Item -ItemType Directory -Path $out
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead($source.FullName)
try {
    $map = @($zip.Entries | Where-Object FullName -Like '*.SaveGameData')
    $info = @($zip.Entries | Where-Object FullName -Like '*.SaveGameMetadata')
    if ($map.Count -ne 1 -or $info.Count -ne 1) { throw 'Expected a single packaged city.' }
    $reader = [IO.StreamReader]::new($info[0].Open())
    try { $meta = $reader.ReadToEnd() | ConvertFrom-Json } finally { $reader.Dispose() }
    if ($meta.prefabReferences.Count -gt 0) { throw 'This city has embedded prefabs. Use a package-aware loader.' }
    $missing = @($meta.contentPrerequisites | Where-Object { $_ -like 'Mod:*' -and $_.Substring(4) -notin $ids })
    if ($missing) {
        if (!$AllowMissingContent) { throw "Missing content in the current playset: $($missing -join ', ')" }
        Write-Warning "$($missing.Count) content packs from the save are inactive. Check the loaded networks and lots before editing this copy."
    }
    # Only load a game-indexed package on an explicit check of a byte-for-byte
    # duplicate. All writes still go to the disposable session.
    if ($VerifyInstalledCopy) {
        $copies = @(Get-ChildItem -LiteralPath (Join-Path $data 'Saves') -Recurse -File -Filter $source.Name |
            Where-Object Name -CEQ $source.Name)
        if ($meta.autoSave -or $copies.Count -ne 1 -or
            (Get-FileHash -LiteralPath $source.FullName).Hash -ne (Get-FileHash -LiteralPath $copies[0].FullName).Hash) {
            throw 'Expected an identical manual copy in a new local slot.'
        }
        $asset = $zip.GetEntry($info[0].FullName+'.cid')
        $reader = [IO.StreamReader]::new($asset.Open())
        try { $metadataId = $reader.ReadToEnd().Trim() } finally { $reader.Dispose() }
        if ($metadataId -notmatch '^[0-9a-f]{32}$') { throw 'Expected a metadata asset ID.' }
        [IO.File]::WriteAllText((Join-Path $out 'verify.id'),$metadataId)
    }
    [IO.Compression.ZipFileExtensions]::ExtractToFile($map[0],(Join-Path $out 'input.bin'),$false)
} finally { $zip.Dispose() }
$build = Join-Path $root 'src\Noodle.Mod\bin\Smoke\net48'
. (Join-Path $PSScriptRoot 'NoodleFiles.ps1')
$env:NOODLE_COPY_SESSION = $out
$env:SteamAppId = '949230'
$application = Join-Path $env:CSII_INSTALLATIONPATH 'Cities2.exe'
$game = $null
try {
    Copy-NoodleFiles $build $stage @(Get-NoodleFiles)
    Write-Output "Staged $out"
    $arguments = '--noSplash --startGame=0de682325fee4145d8f6b476abc1b49f --noodlePlannerCopy -noaudio'
    $game = Start-Process -FilePath $application -WorkingDirectory $env:CSII_INSTALLATIONPATH -ArgumentList $arguments -WindowStyle Hidden -PassThru
    Write-Output "Running Cities II $($game.Id)"
    $game.WaitForExit()
    Write-Output ("Cities II exit code {0} (0x{0:X8})" -f $game.ExitCode)
    $log = Join-Path $data 'Logs\Noodle.log'
    Copy-Item -LiteralPath $log -Destination $out
    if ($game.ExitCode -ne 0 -or !(Select-String -LiteralPath $log -SimpleMatch 'Planner copy ready' -Quiet) -or
        (Select-String -LiteralPath $log -SimpleMatch 'Planner copy failed' -Quiet)) { throw "Check the test log under $out" }
    Write-Output "Completed $out"
} finally {
    if ((!$game -or $game.HasExited) -and (Test-Path -LiteralPath $stage)) {
        $actual = (Resolve-Path -LiteralPath $stage).Path
        if ($actual -cne $stage -or !$actual.StartsWith("$mods\NoodleCopy-") -or
            ((Get-Item -LiteralPath $actual).Attributes -band [IO.FileAttributes]::ReparsePoint) -or
            (Resolve-Path -LiteralPath $out).Path -cne "$sessions\$id") { throw "Unexpected copy session $actual" }
        Move-Item -LiteralPath $actual -Destination (Join-Path $out 'build')
    }
}
