using namespace System.Windows
using namespace System.Windows.Media
using namespace System.Windows.Media.Imaging

# Convert the full in-game frames to a review set. Never replace the approved artwork.
param([Parameter(Mandatory = $true)][string]$Session)
$ErrorActionPreference = 'Stop'
$root = Join-Path $PSScriptRoot '..'
$run = Get-Item -LiteralPath $Session
if ($run.Name -notmatch '^NoodleSmoke-[0-9a-f]{32}$' -or
    $run.Parent.FullName -ne (Resolve-Path (Join-Path $root 'artifacts\sessions')).Path -or
    ($run.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
    !(Select-String -LiteralPath (Join-Path $run.FullName 'Noodle.log') -Pattern '\] +PASS gallery\s*$' -Quiet)) {
    throw 'Choose a completed Gallery run in artifacts\sessions.'
}
. (Join-Path $PSScriptRoot 'GalleryShots.ps1')
$shots = Get-NoodleGalleryShots $root
if (!(Test-Path -LiteralPath (Join-Path $run.FullName 'Gallery\01-plan.png') -PathType Leaf)) {
    throw 'Choose a gallery run with the overhead view.'
}
$dir = Join-Path $run.FullName 'Exports'
if (Test-Path -LiteralPath $dir) { $dir += '-' + (Get-Date -Format 'yyyyMMdd-HHmmss') }
$null = New-Item -ItemType Directory -Path $dir
Add-Type -AssemblyName PresentationCore,WindowsBase,PresentationFramework

function New-OverlayType([string]$Text, [double]$Size, [string]$Face, [Brush]$Brush) {
    [FormattedText]::new($Text, [Globalization.CultureInfo]::InvariantCulture,
        [FlowDirection]::LeftToRight, [Typeface]::new($Face), $Size, $Brush, 1.0)
}

# All dimensions are in the same 768 x 432 view as the caption. These
# annotations sit beside (and point to) the road, leaving the lanes visible.
function Write-GalleryLabel($Context, $Text, $X, $Y, $TargetY) {
    $label = New-OverlayType $Text 15 'Segoe UI Semibold' ([Brush]'#FFF9ED')
    if ($TargetY) {
        $tip = [Point]::new($X,$TargetY)
        $marker = [Brush]'#FFD15A'
        $Context.DrawLine([Pen]::new($marker,1.5),[Point]::new($X,$Y),$tip)
        $Context.DrawEllipse($marker,[Pen]::new([Brush]'#082220',1),$tip,3.5,3.5)
    }
    $x0 = $X - $label.Width/2
    $Context.DrawRoundedRectangle([Brush]'#E2051B1C',$null,[Rect]::new(($x0-10),($Y-13),($label.Width+20),26),5,5)
    $Context.DrawText($label, [Point]::new($x0,($Y-11)))
}

# Lay out at the approximate width of the desktop listing. WPF renders the
# vectors at the actual export resolution, including the game's toolbar paths.
function Write-Overlay([DrawingContext]$Context, $Shot) {
    $ink = [Brush]'#FFF9ED'
    $gold = [Brush]'#FFD15A'
    $title = New-OverlayType $Shot.Title 27 'Segoe UI Bold' $gold
    # Fit the layout to the full paragraph. Fail visibly if it would cover a
    # junction, rather than dropping words or selecting individual sentences.
    $lines = switch ($Shot.Id) { '09' { 1 } '03' { 3 } '06' { 3 } default { 2 } }
    $copy = $Shot.Caption
    if ($Shot.Id -in '03','08') {
        $parts = $copy -split '(?<=[.!?]) +', $lines
        $copy = $parts -join "`n"
    }
    foreach ($size in 17,16.5,16,15.5,15) {
        $body = New-OverlayType $copy $size 'Segoe UI Semibold' $ink
        $body.MaxTextWidth = 720
        $body.LineHeight = 20
        if ($body.Height -le 20*$lines+1) { break }
    }
    if ($body.Height -gt 20*$lines+1 -or $title.Width -gt 660 -or $copy.Replace("`n",' ') -cne $Shot.Caption) {
        throw "Check the layout of $($Shot.Name). The full text must fit."
    }
    $Shot | Add-Member -NotePropertyName Overlay -NotePropertyValue $Shot.Caption
    $left = 24
    $top = 418 - $body.Height - 36
    $start = $top - 49
    if ($Shot.Id -in '02','03','04','05','07') { $start = $top - 19 }
    if ($Shot.Id -eq '09') { $start = 354 }
    $fade = [LinearGradientBrush]::new()
    $fade.StartPoint = [Point]::new(0,0)
    $fade.EndPoint = [Point]::new(0,1)
    $fade.GradientStops.Add([GradientStop]::new([Color]'#00051B1C',0))
    $fade.GradientStops.Add([GradientStop]::new([Color]'#C6051B1C',0.52))
    $fade.GradientStops.Add([GradientStop]::new([Color]'#F4051618',1))
    $Context.DrawRectangle($fade, $null, [Rect]::new(0,$start,768,(432-$start)))
    $pen = [Pen]::new($gold,2.25)
    $pen.StartLineCap = $pen.EndLineCap = 'Round'
    $pen.LineJoin = 'Round'
    $Context.PushTransform([TranslateTransform]::new($left,($top+8)))
    if ($Shot.Icon -eq 'turbine') {
        # Four turns around a central crossing.
        $turn = [Geometry]::Parse('M2 12 L8 12 C14 12 18 8 18 2')
        foreach ($angle in 0,90,180,270) {
            $Context.PushTransform([RotateTransform]::new($angle,12,12))
            $Context.DrawGeometry($null,$pen,$turn)
            $Context.Pop()
        }
    } else {
        $svg = [xml][IO.File]::ReadAllText((Join-Path $root "src\Noodle.Mod\Icons\$($Shot.Icon).svg"))
        foreach ($path in $svg.svg.path) {
            $Context.DrawGeometry($null,$pen,[Geometry]::Parse($path.d))
        }
    }
    $Context.Pop()
    $Context.DrawText($title, [Point]::new(($left+32),$top))
    $Context.DrawText($body, [Point]::new($left,($top+36)))
    switch ($Shot.Id) {
        '05' {
            Write-GalleryLabel $Context 'Divide' 121 197 245
            Write-GalleryLabel $Context 'Merge' 633 233 185
        }
        '06' {
            Write-GalleryLabel $Context '48 m parallel run' 174 305 273
            Write-GalleryLabel $Context '120 m taper' 496 131 177
        }
        '09' {
            Write-GalleryLabel $Context 'Before' 56 106
            Write-GalleryLabel $Context 'After' 56 320
        }
    }
}

foreach ($shot in $shots) {
    $number = if ($shot.Id -eq '01b') { '01-plan' } else { $shot.Id }
    $source = Join-Path $run.FullName "Gallery\$number.png"
    $image = [BitmapImage]::new()
    $image.BeginInit()
    $image.UriSource = [uri]$source
    $image.CacheOption = 'OnLoad'
    $image.EndInit()
    if ($image.PixelWidth * 9 -ne $image.PixelHeight * 16) { throw "Check the aspect ratio of $source" }
    $width = [Math]::Min($image.PixelWidth, 2560)
    $visual = [DrawingVisual]::new()
    [RenderOptions]::SetBitmapScalingMode($visual, 'HighQuality')
    $context = $visual.RenderOpen()
    try {
        $context.PushTransform([ScaleTransform]::new(($width/768),($width/768)))
        $context.DrawImage($image, [Rect]::new(0,0,768,432))
        Write-Overlay $context $shot
        $context.Pop()
    } finally { $context.Close() }
    $frame = [RenderTargetBitmap]::new($width,($width*9/16),96,96,[PixelFormats]::Pbgra32)
    $frame.Render($visual)
    $jpeg = [JpegBitmapEncoder]::new()
    $jpeg.QualityLevel = 94
    $jpeg.Frames.Add([BitmapFrame]::Create($frame))
    $stream = [IO.File]::Create((Join-Path $dir $shot.Name))
    try { $jpeg.Save($stream) } finally { $stream.Dispose() }
}
Copy-Item -LiteralPath (Join-Path $root 'assets\Screenshots\Diagram\Noodle-Clothoids.png') -Destination (Join-Path $dir '10-Clothoids.png')
[IO.File]::WriteAllText((Join-Path $dir 'gallery.json'), ($shots | ConvertTo-Json))
Write-Output "Review the $($shots.Count + 1) files in $dir before copying them to assets\Paradox-Mods\Screenshots."
