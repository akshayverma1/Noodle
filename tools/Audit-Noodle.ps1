# Inventory actual project inputs without running any game build targets.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'

function Get-NoodleInputs([string]$Project, [string]$Configuration = 'Release', [string]$Framework) {
    $options = @('-nologo', "-p:Configuration=$Configuration", '-getItem:Compile,Reference',
        '-getProperty:DefineConstants,ManagedPath,NetCoreTargetingPackRoot,TargetFramework,MSBuildProjectName')
    if ($Framework) { $options += "-p:TargetFramework=$Framework" }
    $json = & dotnet msbuild "$Project/$(Split-Path $Project -Leaf).csproj" @options
    if ($LASTEXITCODE) { throw "Could not evaluate $Project ($Configuration). $json" }
    $build = $json -join [Environment]::NewLine | ConvertFrom-Json
    if (!$build.Items.Compile) { throw "No C# files in $Project ($Configuration)." }
    return @{
        Files = @($build.Items.Compile.FullPath)
        References = @($build.Items.Reference | Where-Object DefiningProjectName -eq $build.Properties.MSBuildProjectName |
            ForEach-Object { $_.Identity })
        Symbols = @($build.Properties.DefineConstants -split '[;, ]+' | Where-Object { $_ })
        Managed = $build.Properties.ManagedPath
        Packs = $build.Properties.NetCoreTargetingPackRoot
        Framework = $build.Properties.TargetFramework
    }
}

Push-Location -LiteralPath (Join-Path $PSScriptRoot '..')
try {
    $projects = @{
        Release = Get-NoodleInputs src/Noodle.Mod
        Smoke = Get-NoodleInputs src/Noodle.Mod Smoke
        SaveCheck = Get-NoodleInputs src/Noodle.Mod SaveCheck
        Core = Get-NoodleInputs src/Noodle.Core -Framework net48
        Portable = Get-NoodleInputs src/Noodle.Core -Framework netstandard2.1
        Adapter = Get-NoodleInputs tests/Noodle.AdapterTests
        Tests = Get-NoodleInputs tests/Noodle.Tests
    }
    if (!$projects.Release.Managed -or !(Test-Path -LiteralPath (Join-Path $projects.Release.Managed 'Game.dll'))) {
        throw 'Set CSII_MANAGEDPATH to the game Managed folder.'
    }
    $included = $projects.Values | ForEach-Object { $_.Files }
    Get-ChildItem src, tests -File -Recurse -Filter '*.cs' | Where-Object {
        $_.FullName -notmatch '[\\/](bin|obj|Library|node_modules)[\\/]' -and $_.FullName -notin $included
    } | ForEach-Object { Write-Output "Outside all checked builds: $($_.FullName)" }
    $OutputEncoding = [Text.UTF8Encoding]::new($false)
    $projects | ConvertTo-Json -Depth 4 -Compress | dotnet run --project tools/Noodle.Audit -c Release
    if ($LASTEXITCODE) { throw "Noodle audit failed with exit code $LASTEXITCODE." }
    node tests/ui/test-panel.mjs --audit
    if ($LASTEXITCODE) { throw "Panel exercise failed with exit code $LASTEXITCODE." }
}
finally { Pop-Location }
