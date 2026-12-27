# Run after dotnet build src/Noodle.Mod -c Release. This only stages local
# files for review. The listing and gallery stay outside the install ZIP.
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$dll = Join-Path $root 'src\Noodle.Mod\bin\Release\net48\Noodle.dll'
$version = [Reflection.AssemblyName]::GetAssemblyName($dll).Version.ToString(3)
$props = [xml](Get-Content -LiteralPath (Join-Path $root 'src\Directory.Build.props') -Raw)
if ($version -ne $props.Project.PropertyGroup.Version) { throw 'Rebuild the current version in Release configuration.' }
$stage = Join-Path $root "artifacts\Noodle-$version-Paradox"
if (Test-Path -LiteralPath $stage) { throw "Preserve the existing $stage before staging this version again." }

# Only approved exports belong here. The composition studies and raw game
# captures are kept elsewhere and must never be picked up by a recursive copy.
$art = Join-Path $root 'assets\Paradox-Mods'
$shots = Join-Path $art 'Screenshots'
. (Join-Path $PSScriptRoot 'GalleryShots.ps1')
$order = Get-NoodleGalleryShots $root
$gallery = foreach ($shot in $order) { Join-Path $shots $shot.Name }
$gallery += Join-Path $shots '10-Clothoids.png'
$listing = foreach ($file in 'Thumbnail.png', 'Square.png', 'Gallery.jpg', 'Banner.jpg') {
    Join-Path $art $file
}
$listing += Join-Path $root 'docs\Paradox-Mods.md'
foreach ($path in $listing + $gallery) {
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) { throw "Missing $path" }
}

# Keep relative links working when these documents leave the source tree.
$repo = 'https://github.com/akshayverma1/Noodle/blob/main'
$notes = [IO.File]::ReadAllText((Join-Path $root "docs\releases\$version\notes.md"))
$notes = $notes.Replace('](../../../', "]($repo/").Replace('](../../', "]($repo/docs/")
$captions = [IO.File]::ReadAllText((Join-Path $root 'docs\gallery.md'))
$captionText = $captions.Replace('../assets/Paradox-Mods/Screenshots/', '../Gallery/')
foreach ($path in $gallery) {
    $name = [IO.Path]::GetFileName($path)
    if (!$captionText.Contains("](../Gallery/$name)")) {
        throw "Missing caption or incorrect filename for $name in docs/gallery.md."
    }
}

& (Join-Path $PSScriptRoot 'Package-Local.ps1') -OutputDirectory $stage
$listingDir = Join-Path $stage 'Listing'
$galleryDir = Join-Path $stage 'Gallery'
$null = New-Item -ItemType Directory -Path $listingDir, $galleryDir
Copy-Item -LiteralPath $listing -Destination $listingDir
Copy-Item -LiteralPath $gallery -Destination $galleryDir
[IO.File]::WriteAllText((Join-Path $listingDir 'notes.md'), $notes)
[IO.File]::WriteAllText((Join-Path $listingDir 'gallery.md'), $captionText)
# ModPublisher reads screenshots in XML order. Keep the diagram in the description.
$screens = foreach ($shot in $order) { '<Screenshot Value="Gallery/' + $shot.Name + '" />' }
[IO.File]::WriteAllLines((Join-Path $listingDir 'Screenshots.xml.inc'), [string[]]$screens)
Write-Output "Staged the Windows package, listing and gallery in $stage"
