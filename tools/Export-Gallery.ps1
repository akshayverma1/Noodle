# Convert the full in-game frames to a review set. Never replace the approved artwork.
param([Parameter(Mandatory = $true)][string]$Session,
    [ValidatePattern('^[a-z]+$')][string]$TurbineView = 'east')
$ErrorActionPreference = 'Stop'
$root = Join-Path $PSScriptRoot '..'
$run = Get-Item -LiteralPath $Session
if ($run.Name -notmatch '^NoodleSmoke-[0-9a-f]{32}$' -or
    $run.Parent.FullName -ne (Resolve-Path (Join-Path $root 'artifacts\sessions')).Path -or
    ($run.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
    !(Select-String -LiteralPath (Join-Path $run.FullName 'Noodle.log') -Pattern '\] +PASS gallery\s*$' -Quiet)) {
    throw 'Choose a completed Gallery run in artifacts\sessions.'
}
$names = '01-Charlotte-Turbine', '01b-Charlotte-Overhead', '02-Freehand', '03-Connect', '04-Parallel', '05-Split-and-Merge',
    '06-Ramps', '07-Best-Fit-Loop', '08-Move', '09-Smooth'
$turbine = if ($TurbineView -eq 'main') {'01'} else {"01-$TurbineView"}
if ($TurbineView -in 'rejected','plan' -or !(Test-Path -LiteralPath (Join-Path $run.FullName "Gallery\$turbine.png") -PathType Leaf)) {
    throw "Missing or rejected turbine view $turbine."
}
if (!(Test-Path -LiteralPath (Join-Path $run.FullName 'Gallery\01-plan.png') -PathType Leaf)) {
    throw 'Choose a gallery run with the overhead view.'
}
$dir = Join-Path $run.FullName 'Exports'
$null = New-Item -ItemType Directory -Path $dir
Add-Type -AssemblyName System.Drawing
$codec = [Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() | Where-Object MimeType -EQ 'image/jpeg'
$settings = [Drawing.Imaging.EncoderParameters]::new(1)
$settings.Param[0] = [Drawing.Imaging.EncoderParameter]::new([Drawing.Imaging.Encoder]::Quality, [long]93)
try {
    foreach ($name in $names) {
        $number = $name.Substring(0,2)
        if ($name.StartsWith('01b-')) { $number = '01-plan' }
        elseif ($number -eq '01') { $number = $turbine }
        $source = Join-Path $run.FullName "Gallery\$number.png"
        $image = [Drawing.Image]::FromFile($source)
        try {
            if ($image.Width * 9 -ne $image.Height * 16) { throw "Check the aspect ratio of $source" }
            $width = [Math]::Min($image.Width, 2560)
            $height = [int]($width * 9 / 16)
            $frame = [Drawing.Bitmap]::new($width, $height)
            try {
                $g = [Drawing.Graphics]::FromImage($frame)
                try {
                    $g.InterpolationMode = 'HighQualityBicubic'
                    $g.PixelOffsetMode = 'HighQuality'
                    $g.DrawImage($image, 0, 0, $width, $height)
                } finally { $g.Dispose() }
                $frame.Save((Join-Path $dir "$name.jpg"), $codec, $settings)
            } finally { $frame.Dispose() }
        } finally { $image.Dispose() }
    }
} finally { $settings.Dispose() }
Copy-Item -LiteralPath (Join-Path $root 'assets\Screenshots\Diagram\Noodle-Clothoids.png') -Destination (Join-Path $dir '10-Clothoids.png')
Write-Output "Review the $($names.Count + 1) files in $dir before copying them to assets\Paradox-Mods\Screenshots."
