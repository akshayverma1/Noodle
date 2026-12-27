# Relative paths shared by the Windows ZIP, practice build and smoke launcher.
# Only include current source icons. Old build folders can contain stale SVGs.
function Get-NoodleFiles {
    'Noodle.dll', 'Noodle.Core.dll', 'Noodle_win_x86_64.dll', 'Noodle.mjs', 'Noodle.css', 'NOTICE.txt'
    'Icons/logo-animation.png'
    Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot '..\src\Noodle.Mod\Icons') -File |
        Where-Object Extension -In '.svg', '.txt' | ForEach-Object { "Icons/$($_.Name)" }
}

function Copy-NoodleFiles([string]$From, [string]$To, [string[]]$Files) {
    foreach ($name in $Files) {
        $target = Join-Path $To $name
        $null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
        Copy-Item -LiteralPath (Join-Path $From $name) -Destination $target
    }
}
