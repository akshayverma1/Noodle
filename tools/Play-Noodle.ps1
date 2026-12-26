# Open the unsaved highway practice city. The default preview builds a one-lane
# ramp between intact mainlines. Use -Through for the original three-lane gap.
param([switch]$Through, [switch]$Loop, [switch]$LoopUnder, [switch]$ReturnLoop,
    [switch]$Slide, [switch]$Branch, [switch]$Ramp, [switch]$Flyover, [switch]$Underpass,
    [switch]$Left, [switch]$Finite, [switch]$Eased, [switch]$Mirror, [switch]$Development,
    [switch]$CustomRamp, [double]$Radius = 0,
    [ValidateRange(0,1800)][int]$Seconds = 0)
$ErrorActionPreference = 'Stop'
if (Get-Process -Name Cities2 -ErrorAction SilentlyContinue) { throw 'Close Cities II before starting practice.' }
if ($Flyover -and $Underpass) { throw 'Choose Flyover or Underpass.' }
if ($CustomRamp -and !$Development) { throw 'Use -CustomRamp with -Development for a custom one-lane highway.' }
if ($CustomRamp -and $Through) { throw 'Use -CustomRamp for a one-lane ramp or -Through for the full highway.' }
if ($Radius -lt 0 -or [double]::IsNaN($Radius) -or [double]::IsInfinity($Radius)) { throw 'Choose a positive loop radius.' }
if ($LoopUnder -or $ReturnLoop -or $Slide -or $Radius) { $Loop = $true }
if (($Loop -or $Branch) -and ($Flyover -or $Underpass)) { throw 'Choose a loop, branch or crossing.' }
if ($Branch -and ($ReturnLoop)) { throw 'Use Branch with Loop for a sliding junction exercise.' }
if ($Through -and ($Branch -or $Ramp)) { throw 'Through builds the full highway width.' }
if (!$Through -and !$Ramp -and !$Loop -and !$Flyover -and !$Underpass) { $Branch = $true }
if ($Loop -and $Branch) { $Slide = $true }
if (!$Through) { $Ramp = $true }
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$build = Join-Path $root 'src\Noodle.Mod\bin\Smoke\net48'
$icons = Get-ChildItem -LiteralPath (Join-Path $root 'src\Noodle.Mod\Icons') -File |
    Where-Object { $_.Extension -in '.svg','.txt' }
$required = @('Noodle.dll','Noodle.Core.dll','Noodle_win_x86_64.dll','Noodle.css','Noodle.mjs','NOTICE.txt')
$required += $icons | ForEach-Object { Join-Path 'Icons' $_.Name }
$missing = $required |
    Where-Object { !(Test-Path -LiteralPath (Join-Path $build $_) -PathType Leaf) }
$source = foreach ($dir in 'src\Noodle.Mod', 'src\Noodle.Core', 'tests\game') {
    $extensions = '.cs','.csproj','.css','.mjs'
    Get-ChildItem -LiteralPath (Join-Path $root $dir) -File |
        Where-Object { $_.Extension -in $extensions }
}
if ($missing -or (($source + $icons) | Where-Object LastWriteTimeUtc -gt (Get-Item -LiteralPath (Join-Path $build 'Noodle.dll')).LastWriteTimeUtc)) {
    Write-Host 'Compiling the practice build with the installed Cities II mod tools...'
    dotnet build (Join-Path $root 'src\Noodle.Mod') -c Smoke -v:quiet
    if ($LASTEXITCODE -ne 0) { throw 'Noodle could not be compiled.' }
}
Write-Host 'Opening a fresh, unsaved Plains map. All milestones and tiles are unlocked. Sound is off.'
if ($Development) { Write-Host 'Loading temporary local copies of the cached Development Playset. The active selection stays unchanged.' }
else { Write-Host 'Subscribed mods are off for this session.' }
Write-Host 'Wait for the preview. Right-click steps back one pick. The panel close button returns to the toolbar. Escape closes Noodle.'
Write-Host 'Quit Cities II normally when finished. Keep this window open so the temporary mod can return to the workspace.'
if ($Seconds) { Write-Host "Timed test. Cities II will quit without saving $Seconds seconds after the preview is ready." }
$options = @{
    Interactive = $true
    Branch = $Branch
    Ramp = $Ramp
    Left = $Left
    Mirror = $Mirror
    Development = $Development
    CustomRamp = $CustomRamp
    Seconds = $Seconds
    Finite = $Finite
    Loop = $Loop
    LoopUnder = $LoopUnder
    ReturnLoop = $ReturnLoop
    Slide = $Slide
    Flyover = $Flyover
    Underpass = $Underpass
    Eased = $Eased
    Radius = $Radius
}
& (Join-Path $PSScriptRoot 'Start-Smoke.ps1') @options
