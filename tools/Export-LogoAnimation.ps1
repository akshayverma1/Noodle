# Pack the supplied one-shot GIF into a single UI texture. The game never
# needs a GIF decoder. Re-run only when the original artwork changes.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$source = Join-Path $PSScriptRoot '..\assets\Logo\Single-Colour\Noodle-Micro-White-Once.gif'
$target = Join-Path $PSScriptRoot '..\src\Noodle.Mod\Icons\logo-animation.png'
$animation = [Drawing.Image]::FromFile($source)
try {
    $time = [Drawing.Imaging.FrameDimension]::Time
    $delays = $animation.GetPropertyItem(0x5100).Value
    if ($animation.GetFrameCount($time) -ne 120 -or $animation.Width -ne $animation.Height) {
        throw 'Expected 120 square frames. Check the dimensions in Bowl.'
    }
    $size = 96
    # Steam touches the upper edge in some frames. A transparent gap
    # keeps it out of the frame above at fractional UI scales.
    $row = $size + 6
    $sheet = [Drawing.Bitmap]::new(12 * $size, 10 * $row)
    $graphics = [Drawing.Graphics]::FromImage($sheet)
    try {
        $graphics.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $graphics.PixelOffsetMode = [Drawing.Drawing2D.PixelOffsetMode]::Half
        for ($i = 0; $i -lt 120; ++$i) {
            if ([BitConverter]::ToUInt32($delays, 4 * $i) -ne 2) { throw "Expected a 20 ms delay on frame $i." }
            $null = $animation.SelectActiveFrame($time, $i)
            $graphics.DrawImage($animation, [int]($i % 12 * $size), [int]([Math]::Floor($i / 12) * $row), $size, $size)
        }
        $sheet.Save($target, [Drawing.Imaging.ImageFormat]::Png)
    } finally {
        $graphics.Dispose()
        $sheet.Dispose()
    }
} finally { $animation.Dispose() }
