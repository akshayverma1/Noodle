# Package an existing release build without installing or publishing anything.
param([string]$OutputDirectory = (Join-Path $PSScriptRoot '..\artifacts'))
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$release = Join-Path $root 'src\Noodle.Mod\bin\Release\net48'
$dll = Join-Path $release 'Noodle.dll'
$assembly = [Reflection.AssemblyName]::GetAssemblyName($dll)
if ($assembly.Name -ne 'Noodle' -or [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($dll)).Contains('MapSmokeTest')) {
    throw 'Expected the release mod without the map test.'
}
$version = $assembly.Version.ToString(3)
$outputPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
$base = Join-Path $outputPath "Noodle-$version-Windows"
$folder = Join-Path $base 'Noodle'
$archive = "$base.zip"
if ((Test-Path -LiteralPath $base) -or (Test-Path -LiteralPath $archive)) {
    throw "This version already exists in $outputPath. Preserve the prior build or bump the version first."
}
. (Join-Path $PSScriptRoot 'NoodleFiles.ps1')
$files = @(Get-NoodleFiles)
foreach ($name in $files) {
    $path = Join-Path $release $name
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) { throw "Missing $name" }
    if (!$name.EndsWith('.dll')) {
        $source = Join-Path $root "src\Noodle.Mod\$name"
        if ((Get-FileHash -LiteralPath $path).Hash -ne (Get-FileHash -LiteralPath $source).Hash) {
            throw "Release copy of $name differs from source. Rebuild in Release configuration."
        }
    }

    # A changed build tool can restore absolute debug paths, even without shipping PDBs.
    # Windows strings in a DLL may start on an odd byte boundary.
    $bytes = [IO.File]::ReadAllBytes($path)
    $views = @([Text.Encoding]::UTF8.GetString($bytes))
    if ($name.EndsWith('.dll') -and $bytes.Length -gt 1) {
        $views += [Text.Encoding]::Unicode.GetString($bytes)
        $views += [Text.Encoding]::Unicode.GetString($bytes, 1, $bytes.Length - 1)
    }
    foreach ($view in $views) {
        if ($view -match '(?i)[a-z]:[\\/]Users[\\/]' -or
            ($env:USERPROFILE -and $view.Replace('/', '\').IndexOf($env:USERPROFILE, [StringComparison]::OrdinalIgnoreCase) -ge 0)) {
            throw "Local profile path in $name. Rebuild the release without absolute debug paths."
        }
    }
}
$core = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $release 'Noodle.Core.dll'))
if ($core.Name -ne 'Noodle.Core' -or $core.Version -ne $assembly.Version) {
    throw 'Build the mod and its matching core together in Release configuration.'
}
$null = New-Item -ItemType Directory -Path $folder
Copy-NoodleFiles $release $folder $files
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($base, $archive)
$zip = [IO.Compression.ZipFile]::OpenRead($archive)
try {
    if ($zip.Entries.Count -ne $files.Count) { throw 'Unexpected file count in archive.' }
    foreach ($name in $files) {
        $entry = @($zip.Entries | Where-Object { $_.FullName.Replace('\','/') -ceq "Noodle/$name" })
        if ($entry.Count -ne 1) { throw "Expected exactly one $name in archive." }
        $data = $entry[0].Open()
        try {
            $actual = (Get-FileHash -InputStream $data -Algorithm SHA256).Hash
            $expected = (Get-FileHash -LiteralPath (Join-Path $release $name) -Algorithm SHA256).Hash
            if ($actual -ne $expected) { throw "Archive differs from release build at $name" }
        } finally { $data.Dispose() }
    }
} finally { $zip.Dispose() }
Write-Output "Created $archive"
Get-FileHash -LiteralPath $archive -Algorithm SHA256
