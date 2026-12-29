# Exercise the installed Development Playset locally. No subscription, active
# playset, launch profile or installed mod is edited. Only files from the local
# PDX cache are read. The game still runs with its subscription database off.
function Get-NoodleDevelopmentMods([string]$UserData, [string[]]$ExtraMods = @()) {
    $cache = (Resolve-Path -LiteralPath (Join-Path $UserData '.cache\Mods')).Path
    $config = Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $cache 'playset_config.json') | ConvertFrom-Json
    $dev = @($config.playsets | Where-Object { $_.presentation.name -eq 'Development Playset' })
    if ($dev.Count -ne 1) { throw 'Expected one Development Playset.' }
    $enabled = @($dev[0].mods | Where-Object isEnabled)
    if (!$enabled -or ($enabled | Where-Object { $_.source -ne 'pdx_mods' -or $_.sourceId -notmatch '^\d+$' })) {
        throw 'Expected cached PDX mods in the Development Playset.'
    }
    $pdx = Join-Path $cache 'pdx_mods'
    $items = (Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $cache 'pdx_mods_cache.json') | ConvertFrom-Json).items
    $ids = @($enabled | Select-Object -ExpandProperty sourceId) + $ExtraMods
    foreach ($modId in ($ids | Select-Object -Unique)) {
        if ($modId -notmatch '^\d+$') { throw 'Expected a numeric mod ID.' }
        $entry = $items | Where-Object {
            $_.id -eq $modId -and $_.version -match '^\d+$' -and
            (Test-Path -LiteralPath (Join-Path $pdx "${modId}_$($_.version)") -PathType Container)
        } | Sort-Object -Property @{ Expression = { [int]$_.version }; Descending = $true } | Select-Object -First 1
        if (!$entry) { throw "No installed version of mod $modId." }
        $folder = "${modId}_$($entry.version)"
        $path = Join-Path $pdx $folder
        $dlls = @(Get-ChildItem -File -LiteralPath $path -Filter '*.dll' |
            Where-Object { $_.Name -notmatch '^(0Harmony\.dll)$|_win_x86_64\.dll$' } |
            ForEach-Object { [Reflection.AssemblyName]::GetAssemblyName($_.FullName).FullName })
        [PSCustomObject]@{ Folder = $folder; Path = $path; Name = $entry.displayName
            Version = $entry.userModVersion; Assemblies = $dlls }
    }
}

function Copy-NoodleDevelopmentFolder([string]$Source, [string]$Destination) {
    if ((Get-Item -LiteralPath $Source -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw "Unexpected link $Source"
    }
    $null = New-Item -ItemType Directory -Path $Destination
    foreach ($file in (Get-ChildItem -LiteralPath $Source -Force)) {
        # Exclude download state, platform variants and desktop installers.
        if ($file.Name -in '.cpatch','.metadata','.App','Setup.exe','Setup.exe.config' -or
            $file.Extension -in '.pdb','.so','.bundle') { continue }
        if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Unexpected link $($file.FullName)" }
        $target = Join-Path $Destination $file.Name
        if ($file.PSIsContainer) { Copy-NoodleDevelopmentFolder $file.FullName $target }
        else { [IO.File]::Copy($file.FullName, $target, $false) }
    }
}

function Test-NoodleDevelopmentLoad([object[]]$Loadout, [string]$UserData, [string]$OutputPath) {
    $logPath = Join-Path $UserData 'Logs\Modding.log'
    $lines = Get-Content -Encoding UTF8 -LiteralPath $logPath | Where-Object { $_ -match 'Loaded .* Version=' }
    $lines | Set-Content -Encoding UTF8 -LiteralPath (Join-Path $OutputPath 'Assemblies.log')
    $missing = foreach ($item in $Loadout) {
        foreach ($assembly in $item.Assemblies) {
            if (!($lines | Select-String -SimpleMatch "Loaded $assembly " -Quiet)) { $assembly }
        }
    }
    if ($missing) { throw ('Missing development assemblies ' + ($missing -join ', ')) }
    Write-Output 'PASS loaded development assemblies at the staged versions'
}
