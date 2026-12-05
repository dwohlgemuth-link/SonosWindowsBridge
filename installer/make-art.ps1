# Renders the installer wizard bitmaps and the GitHub banner from the application icon.
# Usage: powershell -ExecutionPolicy Bypass -File installer\make-art.ps1
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$root = Split-Path $PSScriptRoot -Parent
$ico = [IO.File]::ReadAllBytes((Join-Path $root 'src\SonosWindowsBridge.App\Assets\app.ico'))

# The 256 px entry of the .ico is a PNG; use it as the high resolution source.
$icon = $null
for ($i = 0; $i -lt [BitConverter]::ToUInt16($ico, 4); $i++) {
    $entry = 6 + 16 * $i
    $length = [BitConverter]::ToInt32($ico, $entry + 8)
    $offset = [BitConverter]::ToInt32($ico, $entry + 12)
    if ($ico[$offset] -eq 0x89) {
        $icon = [Drawing.Image]::FromStream((New-Object IO.MemoryStream(, [byte[]]$ico[$offset..($offset + $length - 1)])))
    }
}
if (-not $icon) { throw 'app.ico has no PNG entry.' }

# Everything is drawn in logical units on a supersampled canvas and scaled down bicubically.
function New-Canvas([int]$width, [int]$height, [double]$scale = 1, [int]$samples = 2) {
    $w = [int][Math]::Floor($width * $scale); $h = [int][Math]::Floor($height * $scale)
    $bitmap = New-Object Drawing.Bitmap(($w * $samples), ($h * $samples), [Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($bitmap)
    $g.SmoothingMode = 'AntiAlias'
    $g.InterpolationMode = 'HighQualityBicubic'
    $g.PixelOffsetMode = 'HighQuality'
    $g.TextRenderingHint = 'AntiAliasGridFit'
    $g.ScaleTransform([float]($w * $samples / $width), [float]($h * $samples / $height))
    return $bitmap, $g, $w, $h
}

function Save-Scaled($bitmap, $g, [int]$width, [int]$height, [string]$path, $format) {
    $g.Dispose()
    $target = New-Object Drawing.Bitmap($width, $height, [Drawing.Imaging.PixelFormat]::Format24bppRgb)
    $out = [Drawing.Graphics]::FromImage($target)
    $out.InterpolationMode = 'HighQualityBicubic'
    $out.PixelOffsetMode = 'HighQuality'
    $out.CompositingQuality = 'HighQuality'
    $wrap = New-Object Drawing.Imaging.ImageAttributes
    $wrap.SetWrapMode([Drawing.Drawing2D.WrapMode]::TileFlipXY)
    $out.DrawImage($bitmap, (New-Object Drawing.Rectangle(0, 0, $width, $height)), 0, 0, $bitmap.Width, $bitmap.Height, [Drawing.GraphicsUnit]::Pixel, $wrap)
    $wrap.Dispose(); $out.Dispose(); $bitmap.Dispose()
    $target.Save($path, $format)
    $target.Dispose()
}

function Color([int]$alpha, [string]$hex) {
    [Drawing.Color]::FromArgb($alpha, [Drawing.ColorTranslator]::FromHtml($hex))
}

function Add-Glow($g, [float]$x, [float]$y, [float]$rx, [float]$ry, [string]$hex, [int]$alpha) {
    $path = New-Object Drawing.Drawing2D.GraphicsPath
    $path.AddEllipse($x - $rx, $y - $ry, 2 * $rx, 2 * $ry)
    $light = New-Object Drawing.Drawing2D.PathGradientBrush($path)
    $light.CenterColor = Color $alpha $hex
    $light.SurroundColors = [Drawing.Color[]]@((Color 0 $hex))
    $g.FillPath($light, $path)
    $light.Dispose(); $path.Dispose()
}

# Dark studio background: diagonal gradient plus two soft tinted glows.
function Add-Background($g, [int]$width, [int]$height) {
    $rect = New-Object Drawing.Rectangle(0, 0, $width, $height)
    $brush = New-Object Drawing.Drawing2D.LinearGradientBrush($rect, (Color 255 '#1e2024'), (Color 255 '#101114'), 70.0)
    $g.FillRectangle($brush, $rect)
    $brush.Dispose()
    $size = [Math]::Max($width, $height)
    Add-Glow $g ($width * 0.10) ($height * 0.12) ($size * 0.55) ($size * 0.55) '#1f9d63' 34
    Add-Glow $g ($width * 0.96) ($height * 0.94) ($size * 0.55) ($size * 0.55) '#2d6cdf' 28
}

function New-RoundPath([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $path = New-Object Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $path.AddArc($x, $y, $d, $d, 180, 90)
    $path.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $path.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $path.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

# Mica-like card with a fine light edge and the free-standing icon in its centre.
function Add-IconCard($g, [float]$x, [float]$y, [float]$size, [float]$iconSize, [float]$radius, [float]$line) {
    Add-Glow $g ($x + $size / 2) ($y + $size / 2) ($size * 0.85) ($size * 0.85) '#3fbf86' 38
    $path = New-RoundPath $x $y $size $size $radius
    $rect = New-Object Drawing.RectangleF($x, $y, $size, $size)
    $fill = New-Object Drawing.Drawing2D.LinearGradientBrush($rect, (Color 255 '#2b2e33'), (Color 255 '#1a1b1f'), 60.0)
    $g.FillPath($fill, $path)
    $edge = New-Object Drawing.Drawing2D.LinearGradientBrush($rect, (Color 80 '#ffffff'), (Color 22 '#ffffff'), 90.0)
    $pen = New-Object Drawing.Pen($edge, $line)
    $g.DrawPath($pen, $path)
    $pen.Dispose(); $edge.Dispose(); $fill.Dispose(); $path.Dispose()
    $at = ($size - $iconSize) / 2
    $g.DrawImage($icon, [float]($x + $at), [float]($y + $at), $iconSize, $iconSize)
}

function Add-Text($g, [string]$text, [string]$family, [float]$px, $color, [float]$x, [float]$y, [float]$w, [float]$h, [string]$align = 'Near') {
    $font = New-Object Drawing.Font($family, $px, [Drawing.FontStyle]::Regular, [Drawing.GraphicsUnit]::Pixel)
    $brush = New-Object Drawing.SolidBrush($color)
    $format = [Drawing.StringFormat]::GenericTypographic.Clone()
    $format.Alignment = $align
    $format.LineAlignment = 'Center'
    $g.DrawString($text, $font, $brush, (New-Object Drawing.RectangleF($x, $y, $w, $h)), $format)
    $format.Dispose(); $brush.Dispose(); $font.Dispose()
}

$bmp = [Drawing.Imaging.ImageFormat]::Bmp

# Wizard side image (welcome and finished page), one file per DPI step.
foreach ($scale in 100, 125, 150, 175, 200) {
    $bitmap, $g, $w, $h = New-Canvas 164 314 ($scale / 100) 4
    Add-Background $g 164 314
    Add-IconCard $g 32 62 100 64 20 0.8
    Add-Text $g 'Sonos Windows' 'Segoe UI Semibold' 15 (Color 240 '#ffffff') 0 208 164 20 'Center'
    Add-Text $g 'Bridge' 'Segoe UI Semibold' 15 (Color 240 '#ffffff') 0 228 164 20 'Center'
    $suffix = if ($scale -eq 100) { '' } else { "-$scale" }
    Save-Scaled $bitmap $g $w $h (Join-Path $PSScriptRoot "wizard-large$suffix.bmp") $bmp
}

# Small header image: dark tile with the icon on the white header of the modern wizard style.
foreach ($scale in 100, 125, 150, 175, 200) {
    $bitmap, $g, $w, $h = New-Canvas 55 55 ($scale / 100) 4
    $g.Clear([Drawing.Color]::White)
    $path = New-RoundPath 1.5 1.5 52 52 11
    $fill = New-Object Drawing.SolidBrush((Color 255 '#222529'))
    $g.FillPath($fill, $path)
    $fill.Dispose(); $path.Dispose()
    $g.DrawImage($icon, [float]9.5, [float]9.5, [float]36, [float]36)
    $suffix = if ($scale -eq 100) { '' } else { "-$scale" }
    Save-Scaled $bitmap $g $w $h (Join-Path $PSScriptRoot "wizard-small$suffix.bmp") $bmp
}

# GitHub banner: 2560 x 1280 supersampled down to 1280 x 640.
$bitmap, $g, $w, $h = New-Canvas 1280 640 1 2
Add-Background $g 1280 640
Add-IconCard $g 104 170 300 176 44 1
$left = 488
Add-Text $g 'Sonos Windows Bridge' 'Segoe UI Semibold' 66 (Color 255 '#ffffff') $left 150 780 90
Add-Text $g 'Lossless Windows 10/11 Audio Streaming' 'Segoe UI' 29 (Color 200 '#ffffff') $left 254 740 40
Add-Text $g '& Multiroom Control for Sonos' 'Segoe UI' 29 (Color 200 '#ffffff') $left 294 740 40
$pills = '24-Bit WAV & AAC', 'Per-App WASAPI', 'System-Tray Flyout', 'Multiroom & Home Theater'
for ($i = 0; $i -lt $pills.Count; $i++) {
    $x = $left + ($i % 2) * 316
    $y = 376 + [Math]::Floor($i / 2) * 62
    $path = New-RoundPath $x $y 300 48 24
    $fill = New-Object Drawing.SolidBrush((Color 16 '#ffffff'))
    $pen = New-Object Drawing.Pen((Color 42 '#ffffff'), 1)
    $g.FillPath($fill, $path)
    $g.DrawPath($pen, $path)
    $green = New-Object Drawing.SolidBrush((Color 255 '#4fd494'))
    $g.FillEllipse($green, [float]($x + 22), [float]($y + 21), 6, 6)
    Add-Text $g $pills[$i] 'Segoe UI' 20 (Color 228 '#ffffff') ($x + 40) ($y - 1) 256 48
    $green.Dispose(); $pen.Dispose(); $fill.Dispose(); $path.Dispose()
}
Save-Scaled $bitmap $g $w $h (Join-Path $root 'docs\images\banner.png') ([Drawing.Imaging.ImageFormat]::Png)

$icon.Dispose()
Write-Host 'Wizard bitmaps and banner written.'
