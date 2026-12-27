# Install the verified Windows Release in the local Mods folder. The previous
# installation stays outside Mods for rollback. Never deploy a Smoke assembly.
[CmdletBinding(SupportsShouldProcess)]
param([switch]$UseExistingBuild)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$release = Join-Path $root 'src\Noodle.Mod\bin\Release\net48'
if (!$UseExistingBuild) {
    dotnet build (Join-Path $root 'src\Noodle.Mod') -c Release
    if ($LASTEXITCODE) { throw 'Release build failed. Local mod unchanged.' }
}
. (Join-Path $PSScriptRoot 'NoodleFiles.ps1')
$files = @(Get-NoodleFiles)
$dll = Join-Path $release 'Noodle.dll'
$version = [Reflection.AssemblyName]::GetAssemblyName($dll)
$core = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $release 'Noodle.Core.dll'))
if ($version.Name -ne 'Noodle' -or $core.Name -ne 'Noodle.Core' -or $version.Version -ne $core.Version -or
    [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($dll)).Contains('MapSmokeTest')) {
    throw 'Expected a release build with matching Noodle and Noodle.Core versions.'
}
$hashes = @{}
foreach ($file in $files) {
    $hashes[$file] = (Get-FileHash -LiteralPath (Join-Path $release $file)).Hash
    if (!$file.EndsWith('.dll') -and
        (Get-FileHash -LiteralPath (Join-Path $root "src\Noodle.Mod\$file")).Hash -ne $hashes[$file]) {
        throw "Rebuild the release. $file has changed."
    }
}
function Test-NoodleInstallation([string]$folder) {
    foreach ($file in $files) {
        if ((Get-FileHash -LiteralPath (Join-Path $folder $file)).Hash -ne $hashes[$file]) {
            throw "Installed file differs from the release at $file"
        }
    }
}
function Assert-NoodleDirectory([string]$path, [string]$parent) {
    $item = Get-Item -LiteralPath $path -Force
    if (!$item.PSIsContainer -or $item.FullName -ne $path -or $item.Parent.FullName -ne $parent -or
        ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "Unexpected directory $path" }
}
function Assert-GameClosed {
    if (Get-Process -Name Cities2 -ErrorAction SilentlyContinue) { throw 'Close Cities II before updating the local mod.' }
}
$userData = (Resolve-Path -LiteralPath $env:CSII_USERDATAPATH).Path
$mods = Join-Path $userData 'Mods'
Assert-NoodleDirectory $mods $userData
$installed = Join-Path $mods 'Noodle'
$hasLocal = Test-Path -LiteralPath $installed
if ($hasLocal) {
    Assert-NoodleDirectory $installed $mods
    if ([Reflection.AssemblyName]::GetAssemblyName((Join-Path $installed 'Noodle.dll')).Name -ne 'Noodle') {
        throw 'The existing directory is not a Noodle installation.'
    }
}
$number = $version.Version.ToString(3)
if (!$PSCmdlet.ShouldProcess($installed, "Install and verify Noodle $number")) { return }
Assert-GameClosed
$cache = Join-Path $userData '.cache'
$backups = Join-Path $cache 'local-mod-backups'
$null = [IO.Directory]::CreateDirectory($cache)
Assert-NoodleDirectory $cache $userData
$null = [IO.Directory]::CreateDirectory($backups)
Assert-NoodleDirectory $backups $cache
$session = Join-Path $backups ('Noodle-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $session
Assert-NoodleDirectory $session $backups
$stage = Join-Path $session 'release'
$old = Join-Path $session 'previous'
Copy-NoodleFiles $release $stage $files
Test-NoodleInstallation $stage
Assert-NoodleDirectory $stage $session
Assert-GameClosed
$swapped = $false
try {
    if ($hasLocal) {
        Move-Item -LiteralPath $installed -Destination $old
        Write-Output "Previous build preserved in $old"
    }
    Move-Item -LiteralPath $stage -Destination $installed
    $swapped = $true
    Test-NoodleInstallation $installed
} catch {
    if ($swapped) {
        Assert-NoodleDirectory $installed $mods
        Move-Item -LiteralPath $installed -Destination $stage
    }
    if ((Test-Path -LiteralPath $old) -and !(Test-Path -LiteralPath $installed)) {
        Assert-NoodleDirectory $old $session
        Move-Item -LiteralPath $old -Destination $installed
    }
    throw
}
Write-Output "Verified Noodle $number at $installed ($($files.Count) files)"
