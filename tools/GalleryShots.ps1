# The numbers identify capture sites. Presentation order and copy come from
# the Markdown gallery so that the publisher and exporter agree with GitHub.
function Get-NoodleGalleryShots([string]$Root) {
    $icons = @{ '01b'='turbine'; '02'='draw'; '03'='connect'; '04'='parallel'; '05'='divide'
                '06'='ramp'; '07'='loop'; '08'='move'; '09'='smooth' }
    $shots = foreach ($line in [IO.File]::ReadLines((Join-Path $Root 'docs\gallery.md'))) {
        if ($line -match '^## \d\d \S (.+)$') {
            $title = $Matches[1]
            $caption = $null
        } elseif ($title -and $line -match '^\w') {
            $caption = $line
        } elseif ($line -match '^!\[(.+)\]\(\.\./assets/Paradox-Mods/Screenshots/((0[1-9]b?)-[a-zA-Z0-9-]+\.jpg)\)$') {
            $alt, $name, $id = $Matches[1], $Matches[2], $Matches[3]
            if (!$title -or !$icons.ContainsKey($id) -or !$caption) {
                throw "Check the heading and caption for $name in docs/gallery.md."
            }
            [pscustomobject]@{ Id=$id; Name=$name; Title=$title; Caption=$caption; Icon=$icons[$id]; Alt=$alt }
        }
    }
    if (($shots.Id | Sort-Object) -join ',' -ne '01b,02,03,04,05,06,07,08,09') {
        throw 'Expected each of the nine in-game shots once in docs/gallery.md.'
    }
    $shots
}
