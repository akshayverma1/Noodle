# Run from this workspace after dotnet build src/Noodle.Mod -c Smoke.
# Requires the installed Steam build and an empty local Mods folder.
# For the MCP batch, run npm ci --prefix tools/mcp once and use -Planner.
# Add -Interactive to leave the disposable city open for manual MCP requests.
param([switch]$Planner, [switch]$Interactive, [switch]$Interactions, [switch]$Loop, [switch]$RoundTrip, [string]$CheckCopy, [switch]$WithRelease,
    [switch]$Left, [switch]$Finite, [switch]$Ramp, [switch]$Branch, [switch]$Development, [switch]$CustomRamp, [switch]$Traffic,
    [switch]$DriveJunctions, [switch]$PreviewLoops, [switch]$BuildLoop, [switch]$CheckRail, [switch]$Asymmetric, [switch]$Tracks, [switch]$TrackForks,
    [switch]$Slide, [switch]$LoopUnder, [switch]$ReturnLoop, [switch]$Eased, [switch]$Flat, [switch]$Scan, [switch]$Mirror,
    [switch]$Flyover, [switch]$Underpass, [switch]$Examples, [switch]$Works, [switch]$Tour, [switch]$Pictures, [switch]$Inspect, [switch]$ReviewRoads, [switch]$ReviewGrades,
    [double]$Radius = 0, [ValidateRange(10,125)][int]$Spiral, [ValidateRange(0,89.99)][double]$Angle,
    [ValidateRange(0,1800)][int]$Seconds = 0, [switch]$Gallery, [switch]$Logo, [string]$TrackPack,
    [switch]$RecolorShortcuts, [ValidateSet('Grade','Steep','Deck','Spacing','Boundary')][string]$Junctions)
$ErrorActionPreference = 'Stop'
if ($Planner -and @($PSBoundParameters.Keys | Where-Object { $_ -notin 'Planner','Development','Left','Interactive' }).Count) {
    throw 'Run Planner on a fresh map, optionally with Development, Left or Interactive.'
}
if ($Planner -and !$Interactive -and !(Test-Path -LiteralPath (Join-Path $PSScriptRoot 'mcp\node_modules\@modelcontextprotocol\sdk'))) {
    throw 'Run npm ci --prefix tools/mcp before the planner batch.'
}
if ($RecolorShortcuts) {
    if ($PSBoundParameters.Count -ne 1) { throw 'Run RecolorShortcuts alone.' }
    $Development = $true
}
if ($TrackPack -and (!$Development -or !$Interactions -or [IO.Path]::GetExtension($TrackPack) -ne '.cok')) {
    throw 'Use a .cok asset pack with -Development -Interactions.'
}
if ($Logo -and $PSBoundParameters.Count -ne 1) { throw 'Run Logo alone on a fresh Plains map.' }
if ($Junctions -and @($PSBoundParameters.Keys | Where-Object { $_ -notin 'Junctions','Development' }).Count) {
    throw 'Run Junctions on a fresh Plains map, optionally with Development for Anarchy.'
}
if ($Gallery -and @($PSBoundParameters.Keys | Where-Object { $_ -notin 'Gallery','Development' }).Count) {
    throw 'Use Gallery on a fresh Plains map, optionally with Development for zero-gap ramps.'
}
$suite = if ($Interactions) { 'interaction' } elseif ($Asymmetric) { 'asymmetric' } elseif ($Tracks) { 'track' } elseif ($TrackForks) { 'track fork' }
if ($suite -and ($Interactive -or $Works -or $Tour -or $CheckCopy -or $RoundTrip -or $Traffic -or (@($Interactions, $Asymmetric, $Tracks, $TrackForks).Where({ $_ }).Count -gt 1))) {
    throw 'Run each test suite separately on a fresh map.'
}
if ($RecolorShortcuts) { $suite = 'shortcut' }
if ($suite) { $Flat = $true }
if ($Interactive -and $RoundTrip) { throw 'Choose either hands-on testing or the automated reload check.' }
if ($WithRelease -and !$CheckCopy) { throw 'WithRelease requires a CheckCopy scratch file.' }
if ($CheckRail -and !$CheckCopy) { throw 'CheckRail needs a scratch copy from the Slope batch.' }
if ($BuildLoop -and !$PreviewLoops) { throw 'BuildLoop requires PreviewLoops on a disposable copy.' }
if ($PreviewLoops -and !($WithRelease -and $DriveJunctions -and $Development)) {
    throw 'PreviewLoops needs a Development copy with WithRelease and DriveJunctions.'
}
if ($DriveJunctions -and !$CheckCopy) { throw 'DriveJunctions requires a CheckCopy scratch file from a Works batch.' }
if ($ReviewGrades -and !($Works -and $RoundTrip)) { throw 'ReviewGrades needs Works and RoundTrip.' }
if ($ReviewRoads -and !(($Works -and $RoundTrip) -or ($CheckCopy -and $WithRelease -and $DriveJunctions))) {
    throw 'Use ReviewRoads after construction with RoundTrip, or with the release traffic test.'
}
if ($Pictures -and !($Tour -and $RoundTrip)) { throw 'Pictures needs Tour and RoundTrip on the disposable practice map.' }
if ($PSBoundParameters.ContainsKey('Angle') -and (!$Branch -or $CheckCopy -or [double]::IsNaN($Angle))) {
    throw 'Angle is for a branch on the practice map.'
}
if ($Inspect -and (!$Works -or $Interactive -or $CheckCopy)) { throw 'Use Inspect during a Works batch.' }
if ($Seconds -and !$Interactive -and !$WithRelease -and !$Inspect) { throw 'Use Seconds with Interactive, Inspect or WithRelease.' }
if ($Traffic -and ($CheckCopy -or $RoundTrip -or $Interactive -or $Tour -or $Works)) {
    throw 'Run Traffic on its own fresh, unsaved connector exercise.'
}
if ($CustomRamp -and !$Development) { throw 'CustomRamp requires the development loadout.' }
if ($CustomRamp) { $Ramp = $true }
if ($Slide -or $LoopUnder -or $ReturnLoop -or $Spiral) { $Loop = $true }
if ($Scan -and (!$Loop -or $Interactive)) { throw 'Scan checks the loop radius limit. Use Loop without Interactive.' }
if ($Interactive -and ($Tour -or $Works)) { throw 'Choose hands-on practice or automated network checks.' }
if ($Tour -or $Works) { $Examples = $true }
if ($Loop -or $Flyover -or $Underpass -or $Examples) { $Flat = $true }
if ($Radius -and (!$Loop -or $Radius -lt 0 -or [double]::IsNaN($Radius) -or [double]::IsInfinity($Radius))) { throw 'Supply a loop mode and a positive radius.' }
if ($CheckCopy -and ($Loop -or $Interactive -or $RoundTrip -or $Examples)) { throw 'Run the independent reader on its own.' }
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$userData = (Resolve-Path -LiteralPath $env:CSII_USERDATAPATH).Path
$mods = (Resolve-Path -LiteralPath (Join-Path $userData 'Mods')).Path
$gameFolder = (Resolve-Path -LiteralPath $env:CSII_INSTALLATIONPATH).Path
$build = Join-Path $root 'src\Noodle.Mod\bin\Smoke\net48'
. (Join-Path $PSScriptRoot 'NoodleFiles.ps1')
$releaseFiles = @(Get-NoodleFiles)
$files = $releaseFiles
$once = Join-Path $userData 'runOnce.txt'
$id = 'NoodleSmoke-' + [guid]::NewGuid().ToString('N')
$stage = Join-Path $mods $id
$artifacts = Join-Path $root 'artifacts'
$sessions = Join-Path $artifacts 'sessions'
foreach ($parent in $artifacts, $sessions) {
    if ((Test-Path -LiteralPath $parent) -and
        ((Get-Item -LiteralPath $parent).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Use a local artifacts folder for disposable sessions.'
    }
}
$out = Join-Path $sessions $id
$logName = 'Noodle.log'
if ($CheckCopy) {
    $source = Get-Item -LiteralPath $CheckCopy
    if ($source.Name -ne 'TestCity.bin' -or $source.Directory.Name -notmatch '^NoodleSmoke-[0-9a-f]{32}$' -or
        $source.Directory.Parent.FullName -ne $sessions -or
        (($source.Attributes -bor $source.Directory.Attributes) -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Select the exported Noodle test copy under artifacts\sessions.'
    }
    $build = Join-Path $root 'src\Noodle.Mod\bin\SaveCheck\net48'
    $files = @('RoadCheck.dll', 'RoadCheck_win_x86_64.dll')
    $logName = 'RoadCheck.log'
}
if (Get-Process -Name Cities2 -ErrorAction SilentlyContinue) { throw 'Close Cities II before testing.' }
if (!(Get-Process -Name steam -ErrorAction SilentlyContinue)) { throw 'Start Steam before testing.' }
if (Get-ChildItem -LiteralPath $mods -Force) { throw 'Local Mods is occupied. No files changed.' }
if (Test-Path -LiteralPath $once) { throw 'The game already has a pending runOnce.txt.' }
if ($Development) {
    . (Join-Path $PSScriptRoot 'DevelopmentLoadout.ps1')
    $extraMods = @()
    if ($RecolorShortcuts) { $extraMods += '84638' }
    $loadout = @(Get-NoodleDevelopmentMods $userData -ExtraMods $extraMods)
    if ($Gallery -or $Junctions -or $Planner) {
        # Only the installed Anarchy integration is needed to let the
        # shoulders touch. Leave other tools out of the gallery city.
        $loadout = @($loadout | Where-Object { $_.Name -in 'Anarchy','Unified Icon Library' })
        if (!($loadout | Where-Object Name -eq 'Anarchy')) { throw 'Missing Anarchy in the Development Playset.' }
    }
    if ($CheckCopy) {
        # A recorded Road Builder road needs the same package set when the
        # release reopens it. Read only the names and versions for comparison.
        $recorded = Join-Path $source.Directory.FullName 'Development.json'
        $manifest = Get-Content -LiteralPath $recorded -Raw -Encoding UTF8 | ConvertFrom-Json
        if (Compare-Object @($manifest) $loadout -Property Folder,Name,Version) {
            throw 'Development loadout changed since the practice city was exported.'
        }
    }
    Write-Output "Using isolated local copies of $($loadout.Count) development packages"
}
if ([IO.Path]::GetPathRoot($stage) -ne [IO.Path]::GetPathRoot($out)) { throw 'Staging requires the same drive.' }
foreach ($name in $files) {
    if (!(Test-Path -LiteralPath (Join-Path $build $name))) { throw "Missing Smoke build file $name" }
}
$null = New-Item -ItemType Directory -Path $out
$null = New-Item -ItemType Directory -Path $stage
$previousAppId = $env:SteamAppId
$previousCopy = $env:NOODLE_TEST_COPY
try {
    Copy-NoodleFiles $build $stage $files
    if ($WithRelease) {
        $releaseBuild = Join-Path $root 'src\Noodle.Mod\bin\Release\net48'
        $releaseStage = Join-Path $stage 'Noodle'
        $null = New-Item -ItemType Directory -Path $releaseStage
        Copy-NoodleFiles $releaseBuild $releaseStage $releaseFiles
    }
    if ($Development) {
        $loadout | Select-Object Folder,Name,Version,Assemblies | ConvertTo-Json -Depth 4 |
            Set-Content -LiteralPath (Join-Path $out 'Development.json') -Encoding UTF8
        $devRoot = Join-Path $stage 'Development'
        $null = New-Item -ItemType Directory -Path $devRoot
        foreach ($item in $loadout) {
            Copy-NoodleDevelopmentFolder $item.Path (Join-Path $devRoot $item.Folder)
        }
        if ($TrackPack) {
            # Exercise multi-track junctions without editing the active playset.
            Copy-Item -LiteralPath $TrackPack -Destination $devRoot
        }
    }
    Write-Output "Staged $id"
    # Keep the platform service available to the game's editor UI. The first
    # flag disables the subscribed-mod database, the second re-enables local code.
    $env:SteamAppId = '949230'
    $arguments = '--disableModding --disableCodeModding- --noSplash --startGame=0de682325fee4145d8f6b476abc1b49f --noodleSmoke -noaudio'
    if ($Development -and ($loadout | Where-Object { Test-Path -LiteralPath (Join-Path $_.Path 'Anarchy.dll') })) {
        $arguments += ' --noodleAnarchy'
    }
    if ($Logo) {
        $arguments += ' --noodleLogo'
        $env:NOODLE_TEST_COPY = Join-Path $out 'TestCity.bin'
    }
    if ($Gallery -or $Junctions) {
        $arguments += ' --noodleFlat'
        $env:NOODLE_TEST_COPY = Join-Path $out 'TestCity.bin'
        if ($Junctions) {
            $arguments += ' --noodleJunctions'
            if ($Junctions -ne 'Grade') { $arguments += ' --noodleSteep' }
            if ($Junctions -in 'Deck','Spacing','Boundary') { $arguments += ' --noodleDeck' }
            if ($Junctions -in 'Spacing','Boundary') { $arguments += ' --noodleSpacing' }
            if ($Junctions -eq 'Boundary') { $arguments += ' --noodleBoundary' }
        } else {
            $arguments += ' --noodleGallery'
            & node (Join-Path $root 'tools\gallery-paths.mjs') (Join-Path $out 'centrelines.csv')
            if ($LASTEXITCODE -ne 0) { throw 'Could not read the local shot plans.' }
        }
        # Hide the game's HUD only in this disposable copy. The tool panel,
        # map handles and construction previews are the actual Noodle UI.
        Add-Content -LiteralPath (Join-Path $stage 'Noodle.css') -Encoding UTF8 -Value @'
body * { visibility: hidden !important; }
.noodle-workspace, .noodle-workspace * { visibility: visible !important; }
'@
    }
    if ($Interactive -and !$Planner) { $arguments += ' --noodleInteractive' }
    if ($Planner) {
        $arguments += ' --noodlePlanner --noodleFlat'
        $env:NOODLE_TEST_COPY = Join-Path $out 'finish'
    }
    if ($Interactions) { $arguments += ' --noodleInteractions' }
    if ($RecolorShortcuts) { $arguments += ' --noodleRecolorShortcuts' }
    if ($Asymmetric) { $arguments += ' --noodleAsymmetric' }
    if ($Tracks) { $arguments += ' --noodleTracks' }
    if ($TrackForks) { $arguments += ' --noodleTrackForks' }
    if ($Pictures) { $arguments += ' --noodlePictures' }
    if ($Inspect) { $arguments += ' --noodleInspect' }
    if ($ReviewRoads) { $arguments += ' --noodleReviewRoads' }
    if ($ReviewGrades) { $arguments += ' --noodleReviewGrades' }
    if ($Flat -or $Interactive) { $arguments += ' --noodleFlat' }
    if ($Flyover) { $arguments += ' --noodleFlyover' }
    if ($Examples) { $arguments += ' --noodleExamples' }
    if ($Works) { $arguments += ' --noodleWorks' }
    if ($Tour) { $arguments += ' --noodleTour' }
    if ($Underpass) { $arguments += ' --noodleUnderpass' }
    if ($Seconds) { $arguments += " --noodleSeconds=$Seconds" }
    if ($Left) { $arguments += ' --noodleLeft' }
    if ($Mirror) { $arguments += ' --noodleMirror' }
    if ($Ramp -or $Branch) { $arguments += ' --noodleRamp' }
    if ($Branch) { $arguments += ' --noodleBranch' }
    if ($CustomRamp) { $arguments += ' --noodleCustom' }
    if ($Traffic) { $arguments += ' --noodleTraffic' }
    if ($Finite) { $arguments += ' --noodleFinite' }
    if ($Loop) { $arguments += ' --noodleLoop' }
    if ($Scan) { $arguments += ' --noodleScan' }
    if ($Slide) { $arguments += ' --noodleSlide' }
    if ($LoopUnder) { $arguments += ' --noodleLoopUnder' }
    if ($ReturnLoop) { $arguments += ' --noodleReturn' }
    if ($Eased) { $arguments += ' --noodleEased' }
    if ($Radius) { $arguments += " --noodleRadius=$Radius" }
    if ($PSBoundParameters.ContainsKey('Angle')) {
        $arguments += ' --noodleAngle=' + $Angle.ToString([Globalization.CultureInfo]::InvariantCulture)
    }
    if ($Spiral) { $arguments += " --noodleSpiral=$Spiral" }
    if ($RoundTrip) { $arguments += ' --noodleReload' }
    if ($RoundTrip) { $env:NOODLE_TEST_COPY = Join-Path $out 'TestCity.bin' }
    if ($CheckCopy) {
        $env:NOODLE_TEST_COPY = $source.FullName
        $arguments = $arguments.Replace('--noodleSmoke', '--noodleCheck')
        if ($WithRelease) { $arguments += ' --noodleWithRelease' }
        if ($DriveJunctions) { $arguments += ' --noodleDriveJunctions' }
        if ($PreviewLoops) { $arguments += ' --noodlePreviewLoops' }
        if ($CheckRail) { $arguments += ' --noodleCheckRail' }
        if ($BuildLoop) { $arguments += ' --noodleBuildLoop' }
    }
    $started = [DateTime]::UtcNow
    $window = if (($Interactive -and !$Planner -and !$Seconds) -or $Inspect) { 'Normal' } else { 'Hidden' }
    $game = Start-Process -FilePath (Join-Path $gameFolder 'Cities2.exe') -WorkingDirectory $gameFolder -ArgumentList $arguments -WindowStyle $window -PassThru
    Write-Output "Running Cities II $($game.Id)"
    $log = Join-Path (Join-Path $userData 'Logs') $logName
    $plannerFailed = $false
    if ($Planner -and !$Interactive) {
        try {
            while (!$game.WaitForExit(1000)) {
                if (!(Test-Path -LiteralPath $log) -or (Get-Item -LiteralPath $log).LastWriteTimeUtc -lt $started) { continue }
                if (Select-String -LiteralPath $log -SimpleMatch 'Smoke failed' -Quiet) { break }
                if (!(Select-String -LiteralPath $log -SimpleMatch 'Planner city ready' -Quiet)) { continue }
                & node (Join-Path $PSScriptRoot 'mcp\smoke.mjs') | Tee-Object -FilePath (Join-Path $out 'Planner.log')
                $plannerFailed = $LASTEXITCODE -ne 0
                break
            }
        } finally {
            if (!$game.HasExited) { [IO.File]::WriteAllText((Join-Path $out 'finish'), '') }
            $game.WaitForExit()
        }
    } else { $game.WaitForExit() }
    Write-Output "Cities II exit code $($game.ExitCode)"
    if (!(Test-Path -LiteralPath $log) -or (Get-Item -LiteralPath $log).LastWriteTimeUtc -lt $started) {
        throw 'No new Noodle log. Check Logs\Modding.log and Logs\SceneFlow.log.'
    }
    Copy-Item -LiteralPath $log -Destination $out
    if ($Planner) {
        if ($plannerFailed -or $game.ExitCode -ne 0 -or !(Select-String -LiteralPath $log -SimpleMatch 'Planner city ready' -Quiet) -or
            (!$Interactive -and !(Select-String -LiteralPath $log -SimpleMatch 'PASS Planner 12 cars' -Quiet)) -or
            (Select-String -LiteralPath $log -SimpleMatch 'Smoke failed' -Quiet)) {
            throw "Planner city failed. See $out\Noodle.log"
        }
        Write-Output "Planner session in $out"
        return
    }
    if ($Logo) {
        $logoFolder = Join-Path $out 'Logo'
        if ($game.ExitCode -ne 0 -or !(Select-String -LiteralPath $log -Pattern '\] +PASS logo\s*$' -Quiet) -or
            !(Test-Path -LiteralPath $logoFolder -PathType Container) -or
            @(Get-ChildItem -LiteralPath $logoFolder -File -Filter '*.png' | Where-Object Length -gt 0).Count -ne 8) {
            throw "Incomplete logo captures. See $out\Noodle.log"
        }
        Write-Output "Logo captures in $logoFolder"
        return
    }
    if ($Junctions) {
        if ($game.ExitCode -ne 0 -or !(Select-String -LiteralPath $log -Pattern '\] +PASS junction captures\s*$' -Quiet)) {
            throw "Incomplete junction captures. See $out\Noodle.log"
        }
        Write-Output "Junctions in $out\Junctions"
        return
    }
    if ($Gallery) {
        if ($game.ExitCode -ne 0 -or !(Select-String -LiteralPath $log -Pattern '\] +PASS gallery\s*$' -Quiet)) {
            throw "Incomplete captures. See $out\Noodle.log"
        }
        Write-Output "Gallery in $out\Gallery"
        return
    }
    if ($Development) { Test-NoodleDevelopmentLoad $loadout $userData $out }
    if ($CheckCopy) {
        $result = 'PASS standalone reload'
        if ($WithRelease) {
            $result = 'PASS release inspection completed'
            $productLog = Join-Path $userData 'Logs\Noodle.log'
            if ((Get-Item -LiteralPath $productLog).LastWriteTimeUtc -lt $started -or
                !(Select-String -LiteralPath $productLog -SimpleMatch 'Loaded Noodle' -Quiet)) {
                throw 'Release mod did not report loading.'
            }
            Copy-Item -LiteralPath $productLog -Destination $out
        }
        if ($game.ExitCode -ne 0 -or !(Select-String -LiteralPath $log -SimpleMatch $result -Quiet) -or
            ($DriveJunctions -and !(Select-String -LiteralPath $log -SimpleMatch 'PASS junction traffic' -Quiet)) -or
            ($DriveJunctions -and (Test-Path -LiteralPath (Join-Path $source.Directory.FullName 'Noodle.log')) -and
                (Select-String -LiteralPath (Join-Path $source.Directory.FullName 'Noodle.log') -SimpleMatch 'PASS fitted road and parallel copy' -Quiet) -and
                !(Select-String -LiteralPath $log -SimpleMatch 'PASS junction traffic for 46 cars' -Quiet)) -or
            ($CheckRail -and !(Select-String -LiteralPath $log -SimpleMatch 'PASS 8 train paths on 4 saved alignments' -Quiet)) -or
            ($CheckRail -and (Test-Path -LiteralPath (Join-Path $source.Directory.FullName 'Noodle.log')) -and
                (Select-String -LiteralPath (Join-Path $source.Directory.FullName 'Noodle.log') -SimpleMatch 'PASS fitted rail and parallel copy' -Quiet) -and
                !(Select-String -LiteralPath $log -SimpleMatch 'PASS 12 train paths on 6 saved alignments' -Quiet)) -or
            ($PreviewLoops -and !(Select-String -LiteralPath $log -SimpleMatch 'PASS passive toolbar, global settings across tools and opt-in grade limits' -Quiet)) -or
            ($PreviewLoops -and !(Select-String -LiteralPath $log -SimpleMatch 'PASS 4.5% road limit with Anarchy and separate 1.5% rail limit' -Quiet)) -or
            ($PreviewLoops -and !(Select-String -LiteralPath $log -SimpleMatch 'PASS 31 release loop previews with both decks, 31 buildable, including an embankment' -Quiet)) -or
            ($BuildLoop -and !(Select-String -LiteralPath $log -SimpleMatch 'PASS built Under at 53 m' -Quiet)) -or
            (Select-String -LiteralPath $log -SimpleMatch 'Check failed' -Quiet)) {
            throw "Incomplete independent test. See $out\RoadCheck.log"
        }
        Write-Output $result
        return
    }
    if ($suite) {
        if ($game.ExitCode -ne 0 -or !(Select-String -LiteralPath $log -SimpleMatch "PASS $suite suite" -Quiet)) {
            throw "Incomplete $suite checks. See $out\Noodle.log"
        }
        Write-Output "PASS $suite suite on Plains"
        return
    }
    if ($game.ExitCode -ne 0 -or (!$Interactive -and !(Select-String -LiteralPath $log -SimpleMatch 'PASS back to toolbar' -Quiet)) -or
        ($Interactive -and (Select-String -LiteralPath $log -SimpleMatch 'Exercise Split' -Quiet)) -or
        (!$Interactive -and !(Select-String -LiteralPath $log -SimpleMatch 'Pathfinder True' -Quiet)) -or
        ($Interactive -and !(Select-String -LiteralPath $log -SimpleMatch 'Ready for manual interaction' -Quiet)) -or
        ($RoundTrip -and !(Select-String -LiteralPath $log -SimpleMatch 'PASS temporary save and reload' -Quiet)) -or
        ($Works -and !(Select-String -LiteralPath $log -SimpleMatch 'PASS network suite' -Quiet)) -or
        ($Tour -and !(Select-String -LiteralPath $log -SimpleMatch 'PASS practice tour' -Quiet)) -or
        ($Traffic -and !(Select-String -LiteralPath $log -SimpleMatch 'PASS moving car' -Quiet)) -or
        ($Works -and !(Select-String -LiteralPath $log -SimpleMatch 'PASS editor suite' -Quiet)) -or
        ($Works -and !(Select-String -LiteralPath $log -SimpleMatch 'PASS design suite' -Quiet)) -or
        ($Works -and !(Select-String -LiteralPath $log -SimpleMatch 'PASS ramp and Draw refinements' -Quiet)) -or
        ($Works -and !(Select-String -LiteralPath $log -SimpleMatch 'PASS automatic Loop over within 6%' -Quiet)) -or
        ($Works -and !(Select-String -LiteralPath $log -SimpleMatch 'PASS automatic Loop under within 6%' -Quiet)) -or
        ($Works -and !(Select-String -LiteralPath $log -SimpleMatch 'PASS tangent ramp suite' -Quiet)) -or
        ($Works -and !(Select-String -LiteralPath $log -SimpleMatch 'PASS elastic move suite' -Quiet)) -or
        ($Works -and $RoundTrip -and !(Select-String -LiteralPath $log -SimpleMatch 'PASS fitted rail and parallel copy, reload True' -Quiet)) -or
        ($Works -and $RoundTrip -and !(Select-String -LiteralPath $log -SimpleMatch 'PASS fitted road and parallel copy, reload True' -Quiet)) -or
        ($Works -and !(Select-String -LiteralPath $log -SimpleMatch 'PASS Slope, railway and tunnel suite' -Quiet)) -or
        ($Works -and $RoundTrip -and !(Select-String -LiteralPath $log -SimpleMatch 'PASS Slope, railway and tunnel reload' -Quiet)) -or
        ($Works -and $RoundTrip -and !(Select-String -LiteralPath $log -SimpleMatch 'PASS refinements after reload' -Quiet)) -or
        ($Spiral -and !(Select-String -LiteralPath $log -SimpleMatch "PASS exact $Spiral% spiral, both transitions" -Quiet)) -or
        ($Scan -and !(Select-String -LiteralPath $log -SimpleMatch 'PASS loop radius stop' -Quiet)) -or
        (Select-String -LiteralPath $log -SimpleMatch 'Primary exercise failed' -Quiet) -or
        (Select-String -LiteralPath $log -SimpleMatch 'Smoke failed' -Quiet)) {
        throw "Incomplete smoke run. See $out\Noodle.log"
    }
    if ($Works -and $RoundTrip) {
        # Use the curves already exported by this batch. No second launch.
        $geometry = @('--crossings', '--tapers', '--aligned', '--draw', '--designs', '--refinements', '--spirals', '--clearance=8.75')
        if ($arguments -match '--noodleAnarchy') { $geometry += '--anarchy' }
        & node (Join-Path $PSScriptRoot 'check-junctions.mjs') (Join-Path $out 'TestCity.routes') @geometry |
            Tee-Object -FilePath (Join-Path $out 'Alignment.log')
        if ($LASTEXITCODE -ne 0) { throw "Road alignment check failed. See $out\TestCity.routes" }
    }
    Write-Output 'PASS Noodle Connect on Plains'
} finally {
    $env:SteamAppId = $previousAppId
    $env:NOODLE_TEST_COPY = $previousCopy
    $actual = (Resolve-Path -LiteralPath $stage).Path
    if ($actual -cne $stage -or (Split-Path $actual -Parent) -ne $mods -or
        ((Get-Item -LiteralPath $stage).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Unexpected test location $actual"
    }
    Move-Item -LiteralPath $stage -Destination (Join-Path $out 'build')
    Write-Output "Returned temporary mod to $out"
    if ($Development) {
        # Clean up the disposable copies only after they are back under
        # this run's unique workspace folder. Keep anything unexpected.
        $copies = Join-Path $out 'build\Development'
        if (Test-Path -LiteralPath $copies) {
            $actual = (Resolve-Path -LiteralPath $copies).Path
            if ($actual -cne $copies -or !$actual.StartsWith("$sessions\$id\") -or
                ((Get-Item -LiteralPath $actual).Attributes -band [IO.FileAttributes]::ReparsePoint) -or
                (Get-ChildItem -LiteralPath $actual -Recurse -Force | Where-Object {
                    $_.Attributes -band [IO.FileAttributes]::ReparsePoint
                })) { throw "Unexpected development staging path $actual" }
            Remove-Item -LiteralPath $actual -Recurse -Force
        }
    }
}
