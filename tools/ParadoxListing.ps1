# ModPublisher replaces the links and tags even for NewVersion. Read the
# complete listing before touching a stage, with no fallback to an old XML.
function Read-NoodleListing([string]$Root, [string]$Version, [string[]]$Gallery) {
    $text = [IO.File]::ReadAllText((Join-Path $Root 'docs\Paradox-Mods.md')).Replace("`r`n", "`n")
    $parts = $text -split '(?m)^---\n\n# Metadata\n'
    if ($parts.Count -ne 2 -or $parts[0] -notmatch '^# ([^\n]+)') { throw 'Expected the listing title and one Metadata section.' }
    $fields = @{ Title = $Matches[1].Trim(); Description = $parts[0].Trim() }
    foreach ($section in ($parts[1].Trim() -split '(?m)^## ')) {
        if (!$section) { continue }
        $key, $value = $section -split '\n', 2
        if ($fields.ContainsKey($key) -or !$value) { throw "Check the $key section in Paradox-Mods.md." }
        $fields[$key] = $value.Trim()
    }
    foreach ($key in 'Mod ID','Mod Version','Game','Platform','Game Version','Required Dependencies',
        'Short Description','Tags','External Links','Forum Link','Thumbnail','Screenshots','Changelog') {
        if (!$fields[$key]) { throw "Missing $key in docs/Paradox-Mods.md." }
    }
    if ($fields['Mod ID'] -ne '174557' -or $fields.Game -cne 'Cities: Skylines II' -or
        $fields.Platform -cne 'Windows' -or $fields['Mod Version'] -cne $Version) {
        throw "Check the Noodle Windows listing and version $Version in docs/Paradox-Mods.md."
    }
    if ($fields['Required Dependencies'] -ne 'None') { throw 'Configure the required dependencies before staging.' }
    if ($fields.Thumbnail -notmatch '\(\.\./assets/Paradox-Mods/([^()/\\]+)\)$') { throw 'Check the thumbnail path.' }
    $fields.Thumbnail = $Matches[1]
    $names = [regex]::Matches($fields.Screenshots, '(?m)^\d+\. (.+)$') | ForEach-Object { $_.Groups[1].Value }
    if (($names -join '|') -cne ($Gallery -join '|')) { throw 'Screenshot order differs from docs/gallery.md.' }
    $fields.Tags = @($fields.Tags -split '\s*,\s*')
    if ('Code Mod' -cnotin $fields.Tags -or $fields['Forum Link'] -notmatch '^https://forum\.paradoxplaza\.com/forum/threads/[^/\s]+/?$') {
        throw 'Check the Code Mod tag and forum thread in docs/Paradox-Mods.md.'
    }
    $links = [ordered]@{}
    foreach ($url in ($fields['External Links'] -split '\n')) {
        if ($url -notmatch '^https://(github|buymeacoffee)\.com/\S+$' -or $links.Contains($Matches[1])) {
            throw "Check the external link type and URL for $url."
        }
        $links[$Matches[1]] = $url
    }
    $fields['External Links'] = $links
    return $fields
}

function Write-NoodleListing([string]$Stage, [hashtable]$Fields, [string[]]$Gallery) {
    $doc = [xml]'<Publish/>'
    function Add-NoodleProperty([string]$Name, [string]$Value) {
        $element = $doc.CreateElement($Name)
        if ($Name -in 'LongDescription','ChangeLog') { $element.InnerText = $Value }
        else { $element.SetAttribute('Value', $Value) }
        $null = $doc.DocumentElement.AppendChild($element)
    }
    Add-NoodleProperty ModId $Fields['Mod ID']
    Add-NoodleProperty DisplayName $Fields.Title
    Add-NoodleProperty ShortDescription $Fields['Short Description']
    Add-NoodleProperty LongDescription $Fields.Description
    $cover = Get-Item -LiteralPath (Join-Path $Stage "Listing\$($Fields.Thumbnail)") -ErrorAction Stop
    Add-NoodleProperty Thumbnail $cover.FullName
    # Use the same JPEG filenames and order as the live gallery.
    $web = [IO.Directory]::CreateDirectory((Join-Path $Stage 'GalleryWeb'))
    foreach ($name in $Gallery) {
        $destination = Join-Path $web.FullName ([IO.Path]::ChangeExtension($name, '.jpeg'))
        Copy-Item -LiteralPath (Join-Path $Stage "Gallery\$name") -Destination $destination -ErrorAction Stop
        Add-NoodleProperty Screenshot $destination
    }
    foreach ($tag in $Fields.Tags) { Add-NoodleProperty Tag $tag }
    Add-NoodleProperty ForumLink $Fields['Forum Link']
    foreach ($link in $Fields['External Links'].GetEnumerator()) {
        $node = $doc.CreateElement('ExternalLink')
        $node.SetAttribute('Type', $link.Key)
        $node.SetAttribute('Url', $link.Value)
        $null = $doc.DocumentElement.AppendChild($node)
    }
    Add-NoodleProperty ModVersion $Fields['Mod Version']
    Add-NoodleProperty GameVersion $Fields['Game Version']
    Add-NoodleProperty ChangeLog $Fields.Changelog
    [IO.File]::WriteAllText((Join-Path $Stage 'Listing\Paradox-Mods.md'), $Fields.Description + "`n")
    [IO.File]::WriteAllText((Join-Path $Stage 'Changelog.txt'), $Fields.Changelog + "`n")
    $doc.Save((Join-Path $Stage 'PublishConfiguration.xml'))
}
