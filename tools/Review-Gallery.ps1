# Local comparison page. Keep the original PNGs in their capture sessions.
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$review = Join-Path $root 'artifacts\Gallery-Review'
$thumbs = Join-Path $review 'thumbnails'
$null = [IO.Directory]::CreateDirectory($thumbs)
Add-Type -AssemblyName System.Drawing
$labels = 'Turbine', 'Freehand', 'Connect', 'Parallel', 'Split and merge', 'Ramps', 'Return ramp', 'Move', 'Smooth'
$frames = foreach ($run in (Get-ChildItem (Join-Path $root 'artifacts\sessions') -Directory | Sort-Object CreationTime -Descending)) {
    $dir = Join-Path $run.FullName 'Gallery'
    if ($run.Name -notmatch '^NoodleSmoke-[0-9a-f]{32}$' -or !(Test-Path -LiteralPath $dir)) { continue }
    $log = Join-Path $run.FullName 'Noodle.log'
    $complete = (Test-Path -LiteralPath $log) -and (Select-String -LiteralPath $log -Pattern '\] +PASS gallery\s*$' -Quiet)
    $dev = Test-Path -LiteralPath (Join-Path $run.FullName 'Development.json')
    foreach ($frame in (Get-ChildItem -LiteralPath $dir -Filter '*.png' -File | Sort-Object Name)) {
        if ($frame.Name -notmatch '^0([1-9])(-[a-z]+)?\.png$') { continue }
        $shot = [int]$Matches[1]
        $variant = $Matches[2]
        $title = switch ($variant) {
            '-rejected' { 'Rejected' }
            '-preview' { 'Preview' }
            '-built' { 'Built' }
            '-plan' { 'Overhead' }
            { $_ -match '^-(wide|south|bridge|west|sweep|north|low|deck|east|balanced|framed|approach|crossing|span)$' } { "Camera / $($variant.Substring(1))" }
            default { if ($complete) {'Complete run'} else {'Trial'} }
        }
        $name = "$($run.Name)-$($frame.BaseName).jpg"
        $target = Join-Path $thumbs $name
        if (!(Test-Path -LiteralPath $target) -or (Get-Item -LiteralPath $target).LastWriteTimeUtc -lt $frame.LastWriteTimeUtc) {
            $photo = [Drawing.Image]::FromFile($frame.FullName)
            try {
                $small = $photo.GetThumbnailImage(768, [int](768 * $photo.Height / $photo.Width), $null, [IntPtr]::Zero)
                try { $small.Save($target, [Drawing.Imaging.ImageFormat]::Jpeg) } finally { $small.Dispose() }
            } finally { $photo.Dispose() }
        }
        $label = if ($dev -and $shot -in 1,6) { "Anarchy &middot; $title" } else { $title }
        $time = $run.CreationTime.ToString('dd MMM HH:mm:ss',[Globalization.CultureInfo]::InvariantCulture)
        $url = "../sessions/$($run.Name)/Gallery/$($frame.Name)"
        $caption = "$($labels[$shot-1]) $time $title"
        $html = "<a class='frame' href='$url' target='_blank' rel='noopener'><img src='thumbnails/$name' alt='$caption' loading='lazy'><strong>$time</strong> $label</a>"
        [PSCustomObject]@{Shot=$shot; Run=$run.Name; Html=$html}
    }
}
if (!$frames) {throw 'No gallery frames in artifacts/sessions.'}
$nav = foreach ($index in 1..9) { "<a href='#s$index'>0$index $($labels[$index-1])</a>" }
$sections = foreach ($index in 1..9) {
    $set = @($frames | Where-Object Shot -EQ $index)
    "<section id='s$index'><h2>0$index &nbsp; $($labels[$index-1]) <small>$($set.Count) captures</small></h2><div>$($set.Html -join [Environment]::NewLine)</div></section>"
}
$count = @($frames.Run | Sort-Object -Unique).Count
$html = @"
<!doctype html>
<html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>Noodle &middot; Capture history</title>
<style>
*{box-sizing:border-box}body{margin:auto;padding:2.5vw;max-width:1880px;background:#082f29;color:#fff3d9;font:16px/1.5 'Segoe UI',sans-serif}
h1,h2{font-weight:600;letter-spacing:-.03em;margin-bottom:.5rem}p,small{color:#bdd5ca}small{font:400 15px 'Segoe UI',sans-serif;margin-left:1rem}
nav{display:flex;gap:1.2rem;flex-wrap:wrap;padding:1rem 0;position:sticky;top:0;background:#082f29;border-bottom:1px solid #ffffff33}
a{color:#ffca28;text-decoration:none}a:hover,a:focus-visible{outline:2px solid currentColor;outline-offset:4px}
section{scroll-margin:5rem;margin:2rem 0}div{display:grid;grid-template-columns:repeat(auto-fit,minmax(min(420px,100%),1fr));gap:1.6rem}
.frame{color:#9fd6c3;font-size:14px}.frame strong{margin-right:.7rem;color:#fff3d9}img{display:block;width:100%;aspect-ratio:16/9;margin-bottom:.6rem;background:#07342f}
@media(max-width:950px){nav{position:static;gap:.8rem}section{scroll-margin:1rem}}
</style>
<h1>Noodle &middot; Capture history</h1>
<p>$($frames.Count) frames from $count sessions. Newest first within each shot. Select a frame to open its original PNG.<br>
Trial and rejected frames show work in progress. The cars were staged in a paused city.</p>
<nav>$($nav -join ' ')</nav>
$($sections -join [Environment]::NewLine)
</html>
"@
[IO.File]::WriteAllText((Join-Path $review 'index.html'),$html)
Write-Output "$($frames.Count) captures from $count sessions in $review"
