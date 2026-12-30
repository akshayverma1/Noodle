#Requires -Version 7.0
# .NET Framework's NoCompression still produces Deflate records. The game
# needs seekable Stored entries, as emitted by modern .NET.
# Wrap an isolated PlannerCopy export in a new local package. The template
# supplies city details, content dependencies and its existing thumbnail.
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$Copy,
    [Parameter(Mandatory=$true)][string]$Session,
    [Parameter(Mandatory=$true)][ValidatePattern('^[a-zA-Z0-9-]{1,64}$')][string]$Checkpoint,
    [Parameter(Mandatory=$true)][ValidatePattern('^[a-zA-Z0-9_-]{1,96}$')][string]$Name
)
$ErrorActionPreference = 'Stop'
$artifacts = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\artifacts')).Path
$folder = Get-Item -LiteralPath $Session
$original = Get-Item -LiteralPath $Copy
if ($folder.Parent.FullName -ne "$artifacts\sessions" -or $folder.Name -notmatch '^NoodleCopy-[0-9a-f]{32}$' -or
    $original.Extension -ne '.cok' -or !$original.FullName.StartsWith("$artifacts\",[StringComparison]::OrdinalIgnoreCase)) {
    throw 'Use the detached package and copy session under workspace artifacts.'
}
foreach ($start in $folder,$original.Directory) {
    for ($item=$start; $item -and $item.FullName.Length -ge $artifacts.Length; $item=$item.Parent) {
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Unexpected link $item" }
    }
}
$data = Join-Path $folder.FullName "$Checkpoint.bin"
$cid = Get-Content -LiteralPath (Join-Path $folder.FullName "$Checkpoint.cid") -Raw
if ($cid -notmatch '^([0-9a-f]{32}) \[Export[0-9a-f]{32}\.SaveGameData\]\s*$') { throw 'Expected a PlannerCopy export.' }
$dataId = $Matches[1]
$metadataId = [guid]::NewGuid().ToString('N')
$textureId = [guid]::NewGuid().ToString('N')
$target = Join-Path $original.DirectoryName "$Name.cok"
Add-Type -AssemblyName System.IO.Compression.FileSystem
Add-Type -AssemblyName System.IO.Compression

function Read-PlannerEntry($Zip, $Suffix) {
    $items = @($Zip.Entries | Where-Object FullName -Like "*.$Suffix")
    if ($items.Count -ne 1) { throw "Expected one $Suffix entry." }
    return $items[0].Open()
}

function Get-PlannerDigest($Stream) {
    try { return (Get-FileHash -InputStream $Stream -Algorithm SHA256).Hash } finally { $Stream.Dispose() }
}

function Write-PlannerEntry($Archive, $Suffix, $Stream, $Id) {
    $level = [IO.Compression.CompressionLevel]::NoCompression
    try {
        $dest = $Archive.CreateEntry("$Name.$Suffix",$level).Open()
        try { $Stream.CopyTo($dest) } finally { $dest.Dispose() }
    } finally { $Stream.Dispose() }
    $dest = $Archive.CreateEntry("$Name.$Suffix.cid",$level).Open()
    try { $dest.Write([Text.Encoding]::ASCII.GetBytes($Id),0,32) } finally { $dest.Dispose() }
}

$zip = [IO.Compression.ZipFile]::OpenRead($original.FullName)
try {
    if ($zip.Entries.Count -ne 6) { throw 'Use a package-aware export for a city with extra assets.' }
    $digest = Get-PlannerDigest (Read-PlannerEntry $zip SaveGameData)
    if ($digest -ne (Get-FileHash -LiteralPath (Join-Path $folder.FullName 'input.bin')).Hash) {
        throw 'Use the same detached package that started this session.'
    }
    $reader = [IO.StreamReader]::new((Read-PlannerEntry $zip SaveGameMetadata))
    try { $raw = $reader.ReadToEnd() } finally { $reader.Dispose() }
    $meta = $raw | ConvertFrom-Json
    if ($meta.prefabReferences.Count -or $dataId -eq $meta.saveGameData) { throw 'Check the template and export IDs.' }
    # Preserve unknown fields, mod information and numeric values verbatim.
    $raw = $raw.Replace($meta.saveGameData,$dataId).Replace($meta.preview,$textureId)
    $raw = $raw.Replace($meta.sessionGuid,[guid]::NewGuid().ToString('N')) -replace '("autoSave"\s*:\s*)true', '$1false'
    $utf8 = [Text.Encoding]::UTF8
    $bytes = [byte[]]($utf8.GetPreamble() + $utf8.GetBytes($raw))
    $output = [IO.File]::Open($target,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write)
    try {
        $archive = [IO.Compression.ZipArchive]::new($output,[IO.Compression.ZipArchiveMode]::Create,$true)
        try {
            Write-PlannerEntry $archive SaveGameData ([IO.File]::OpenRead($data)) $dataId
            Write-PlannerEntry $archive SaveGameMetadata ([IO.MemoryStream]::new($bytes)) $metadataId
            Write-PlannerEntry $archive Texture (Read-PlannerEntry $zip Texture) $textureId
        } finally { $archive.Dispose() }
    } finally { $output.Dispose() }
} finally { $zip.Dispose() }

$check = [IO.Compression.ZipFile]::OpenRead($target)
try {
    if ($check.Entries | Where-Object { $_.Length -ne $_.CompressedLength }) { throw 'Expected stored data.' }
    $digest = Get-PlannerDigest (Read-PlannerEntry $check SaveGameData)
    if ($digest -ne (Get-FileHash -LiteralPath $data).Hash) { throw 'Export data failed verification.' }
    $reader = [IO.StreamReader]::new((Read-PlannerEntry $check SaveGameMetadata))
    try { $info = $reader.ReadToEnd() | ConvertFrom-Json } finally { $reader.Dispose() }
    if ($info.autoSave -or $info.preview -ne $textureId -or $info.saveGameData -ne $dataId) { throw 'Check package references.' }
    foreach ($pair in @{ SaveGameData=$dataId; SaveGameMetadata=$metadataId; Texture=$textureId }.GetEnumerator()) {
        $reader = [IO.StreamReader]::new((Read-PlannerEntry $check "$($pair.Key).cid"))
        try { if ($reader.ReadToEnd() -ne $pair.Value) { throw "Wrong ID for $($pair.Key)" } } finally { $reader.Dispose() }
    }
    Write-Output "$target ($($info.cityName), $($info.population), data SHA256 $digest)"
} finally { $check.Dispose() }
