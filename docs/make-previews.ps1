# Renders the README preview mockups (docs\images\preview-*.png) with neutral sample data.
# Layout and labels follow the XAML views; coordinates are in DIPs, drawn at 4x and
# scaled down to 2x. The audio and settings tabs are shown as a tall window, without scrolling.
# Usage: powershell -ExecutionPolicy Bypass -File docs\make-previews.ps1
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$images = Join-Path $PSScriptRoot 'images'
$icon = New-Object Drawing.Icon((Join-Path (Split-Path $PSScriptRoot -Parent) 'src\SonosWindowsBridge.App\Assets\app.ico'), 64, 64)
$appIcon = $icon.ToBitmap()
$dot = [string][char]0xB7
$accent = '#60CDFF'

function Color([string]$hex, [int]$alpha = 255) {
    [Drawing.Color]::FromArgb($alpha, [Drawing.ColorTranslator]::FromHtml($hex))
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

function Box([float]$x, [float]$y, [float]$w, [float]$h, [float]$r, $fill, $stroke) {
    $path = New-RoundPath $x $y $w $h $r
    if ($fill) { $brush = New-Object Drawing.SolidBrush($fill); $g.FillPath($brush, $path); $brush.Dispose() }
    if ($stroke) { $pen = New-Object Drawing.Pen($stroke, 1); $g.DrawPath($pen, $path); $pen.Dispose() }
    $path.Dispose()
}

function Card([float]$x, [float]$y, [float]$w, [float]$h) { Box $x $y $w $h 8 (Color '#ffffff' 13) (Color '#000000' 70) }

# Align: 0 left, 1 centre, 2 right. The text is vertically centred on $cy.
function Text([string]$text, [float]$x, [float]$cy, [float]$size = 14, [string]$family = 'Segoe UI', $color = (Color '#ffffff'), [int]$align = 0) {
    $font = New-Object Drawing.Font($family, $size, [Drawing.FontStyle]::Regular, [Drawing.GraphicsUnit]::Pixel)
    $format = [Drawing.StringFormat]::GenericTypographic.Clone()
    $format.Alignment = @('Near', 'Center', 'Far')[$align]
    $format.LineAlignment = 'Center'
    $format.FormatFlags = $format.FormatFlags -bor [Drawing.StringFormatFlags]::MeasureTrailingSpaces
    $brush = New-Object Drawing.SolidBrush($color)
    $g.DrawString($text, $font, $brush, [float]$x, [float]$cy, $format)
    $brush.Dispose(); $font.Dispose(); $format.Dispose()
}
function Strong([string]$text, [float]$x, [float]$cy, [float]$size = 14) { Text $text $x $cy $size 'Segoe UI Semibold' }
function Hint([string]$text, [float]$x, [float]$cy, [int]$align = 0) { Text $text $x $cy 12 'Segoe UI' (Color '#ffffff' 180) $align }
function Mono([string]$text, [float]$x, [float]$cy, [int]$align = 0) { Text $text $x $cy 12 'Consolas' (Color '#ffffff' 200) $align }
function Glyph([int]$code, [float]$cx, [float]$cy, [float]$size = 14, $color = (Color '#ffffff')) {
    Text ([string][char]$code) $cx $cy $size $script:iconFont $color 1
}

function Button([string]$text, [float]$x, [float]$y, [float]$w, [switch]$Primary, [switch]$Disabled) {
    if ($Primary) {
        Box $x $y $w 32 4 (Color $accent) $null
        Text $text ($x + $w / 2) ($y + 16) 14 'Segoe UI' (Color '#000000') 1
    }
    else {
        $alpha = if ($Disabled) { 90 } else { 255 }
        Box $x $y $w 32 4 (Color '#ffffff' 16) (Color '#ffffff' 22)
        Text $text ($x + $w / 2) ($y + 16) 14 'Segoe UI' (Color '#ffffff' $alpha) 1
    }
}

function IconButton([int]$code, [float]$x, [float]$y, [switch]$Disabled) {
    $alpha = if ($Disabled) { 90 } else { 255 }
    Box $x $y 38 27 4 (Color '#ffffff' 16) (Color '#ffffff' 22)
    Glyph $code ($x + 19) ($y + 13.5) 14 (Color '#ffffff' $alpha)
}

function Combo([string]$header, [string]$value, [float]$x, [float]$y, [float]$w) {
    Text $header $x ($y + 9)
    Box $x ($y + 22) $w 32 4 (Color '#ffffff' 16) (Color '#ffffff' 22)
    Text $value ($x + 12) ($y + 38)
    Glyph 0xE70D ($x + $w - 18) ($y + 38) 12 (Color '#ffffff' 180)
}

# $value is the thumb position from 0 to 1.
function Slider([float]$x, [float]$cy, [float]$w, [float]$value, [switch]$Disabled) {
    $fill = if ($Disabled) { Color '#ffffff' 60 } else { Color $accent }
    Box $x ($cy - 2) $w 4 2 (Color '#ffffff' 110) $null
    $at = $x + 9 + ($w - 18) * $value
    if ($value -gt 0) { Box $x ($cy - 2) ([Math]::Max(4, $at - $x)) 4 2 $fill $null }
    $outer = New-Object Drawing.SolidBrush((Color '#454545'))
    $inner = New-Object Drawing.SolidBrush($(if ($Disabled) { Color '#808080' } else { Color $accent }))
    $g.FillEllipse($outer, $at - 9, $cy - 9, 18, 18)
    $g.FillEllipse($inner, $at - 5, $cy - 5, 10, 10)
    $outer.Dispose(); $inner.Dispose()
}

function Toggle([float]$x, [float]$y, [bool]$on, [string]$state = '') {
    if ($on) { Box $x $y 40 20 10 (Color $accent) $null; $knob = Color '#000000'; $at = $x + 23 }
    else { Box $x $y 40 20 10 $null (Color '#ffffff' 140); $knob = Color '#ffffff' 200; $at = $x + 5 }
    $brush = New-Object Drawing.SolidBrush($knob)
    $g.FillEllipse($brush, [float]$at, [float]($y + 4), 12, 12)
    $brush.Dispose()
    if (-not $state) { $state = if ($on) { 'On' } else { 'Off' } }
    Text $state ($x + 52) ($y + 10)
}

# Fills from the left like LevelMeter.xaml; $level and $peak from 0 to 1.
function Meter([float]$x, [float]$cy, [float]$w, [float]$level, [float]$peak) {
    Box $x ($cy - 4) $w 8 2 (Color '#ffffff' 40) $null
    $rect = New-Object Drawing.RectangleF($x, ($cy - 4), $w, 8)
    $brush = New-Object Drawing.Drawing2D.LinearGradientBrush($rect, (Color '#2EA043'), (Color '#F85149'), 0.0)
    $blend = New-Object Drawing.Drawing2D.ColorBlend
    $blend.Colors = [Drawing.Color[]]@((Color '#2EA043'), (Color '#3FB950'), (Color '#E3B341'), (Color '#F85149'))
    $blend.Positions = [single[]]@(0, 0.7, 0.85, 1)
    $brush.InterpolationColors = $blend
    $g.FillRectangle($brush, $x, $cy - 4, $w * $level, 8)
    $brush.Dispose()
    $hold = New-Object Drawing.SolidBrush((Color '#ffffff'))
    $g.FillRectangle($hold, $x + $w * $peak - 2, $cy - 4, 2, 8)
    $hold.Dispose()
}

function Meters([float]$x, [float]$y, [float]$w) {
    foreach ($row in @(@('L', 0, 0.72, 0.83, '-9.8 dB'), @('R', 20, 0.67, 0.79, '-11.6 dB'))) {
        $cy = $y + $row[1]
        Text $row[0] $x $cy
        Meter ($x + 20) $cy ($w - 92) $row[2] $row[3]
        Mono $row[4] ($x + $w) $cy 2
    }
}

# Mica-like window with soft tint, title bar and caption buttons.
function New-Window([int]$width, [int]$height, [string]$title, [switch]$Flyout) {
    $bitmap = New-Object Drawing.Bitmap((4 * $width), (4 * $height), [Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $script:g = [Drawing.Graphics]::FromImage($bitmap)
    $g.ScaleTransform(4, 4)
    $g.SmoothingMode = 'AntiAlias'
    $g.InterpolationMode = 'HighQualityBicubic'
    $g.PixelOffsetMode = 'HighQuality'
    $g.TextRenderingHint = 'AntiAliasGridFit'
    $installed = (New-Object Drawing.Text.InstalledFontCollection).Families.Name
    $script:iconFont = if ($installed -contains 'Segoe Fluent Icons') { 'Segoe Fluent Icons' } else { 'Segoe MDL2 Assets' }

    $rect = New-Object Drawing.Rectangle(0, 0, $width, $height)
    $shape = New-RoundPath 0.5 0.5 ($width - 1) ($height - 1) 8
    $back = New-Object Drawing.Drawing2D.LinearGradientBrush($rect, (Color '#222427'), (Color '#1c1d22'), 60.0)
    $g.FillPath($back, $shape)
    $g.SetClip($shape)
    foreach ($glow in @(@(0.05, 0.0, '#2f7f66', 40), @(1.0, 1.0, '#3a63b8', 34))) {
        $size = [Math]::Max($width, $height)
        $path = New-Object Drawing.Drawing2D.GraphicsPath
        $path.AddEllipse([float]($width * $glow[0] - $size * 0.6), [float]($height * $glow[1] - $size * 0.6), [float]($size * 1.2), [float]($size * 1.2))
        $light = New-Object Drawing.Drawing2D.PathGradientBrush($path)
        $light.CenterColor = Color $glow[2] $glow[3]
        $light.SurroundColors = [Drawing.Color[]]@((Color $glow[2] 0))
        $g.FillPath($light, $path)
        $light.Dispose(); $path.Dispose()
    }
    $g.ResetClip()
    $edge = New-Object Drawing.Pen((Color '#ffffff' 36), 1)
    $g.DrawPath($edge, $shape)
    $edge.Dispose(); $back.Dispose(); $shape.Dispose()

    if (-not $Flyout) {
        $g.DrawImage($appIcon, 14, 10, 16, 16)
        Text $title 40 18 12
        Glyph 0xE921 ($width - 115) 18 10
        Glyph 0xE922 ($width - 69) 18 10
        Glyph 0xE8BB ($width - 23) 18 10
    }
    return $bitmap
}

function Save-Window($bitmap, [string]$name) {
    $g.Dispose()
    $width = [int]($bitmap.Width / 2); $height = [int]($bitmap.Height / 2)
    $target = New-Object Drawing.Bitmap($width, $height, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $out = [Drawing.Graphics]::FromImage($target)
    $out.InterpolationMode = 'HighQualityBicubic'
    $out.PixelOffsetMode = 'HighQuality'
    $out.DrawImage($bitmap, 0, 0, $width, $height)
    $out.Dispose(); $bitmap.Dispose()
    $target.Save((Join-Path $images $name), [Drawing.Imaging.ImageFormat]::Png)
    $target.Dispose()
}

# TransportPanel.xaml, streaming state. Wide: room selection and button share one row.
function Transport([float]$x, [float]$y, [float]$w, [switch]$Stacked) {
    Strong 'DESKTOP-PC' $x ($y + 10)
    Hint "Entire Windows system sound $dot WAV" $x ($y + 28)
    if ($Stacked) {
        Combo 'Room or group' 'Living Room + Kitchen' $x ($y + 44) $w
        Button 'Stop streaming' $x ($y + 106) $w -Primary
        $status = $y + 154
    }
    else {
        Combo 'Room or group' 'Living Room + Kitchen' $x ($y + 49) ($w - 232)
        Button 'Stop streaming' ($x + $w - 224) ($y + 71) 224 -Primary
        $status = $y + 129
    }
    $green = New-Object Drawing.SolidBrush((Color '#6CCB5F'))
    $g.FillEllipse($green, $x, $status - 5, 10, 10)
    $green.Dispose()
    Strong ('Live {0} WAV 24-bit' -f [char]0x2013) ($x + 18) $status
    Hint "WAV processed $dot 24-bit $dot 48 kHz $dot connected" $x ($status + 19)
}

# VolumePanel.xaml: no frame, "Individual rooms" collapsed.
function Volumes([float]$x, [float]$y, [float]$w) {
    Strong 'Group volume' $x ($y + 10)
    IconButton 0xE74F $x ($y + 26)
    Slider ($x + 50) ($y + 39) ($w - 106) 0.24
    Text '24 %' ($x + $w) ($y + 40) 14 'Segoe UI' (Color '#ffffff') 2
    Text 'Individual rooms' $x ($y + 74)
    Glyph 0xE70D ($x + $w - 20) ($y + 74) 12
}

function Tabs([float]$y, [int]$selected) {
    $x = 24
    $i = 0
    $font = New-Object Drawing.Font('Segoe UI', 14, [Drawing.FontStyle]::Regular, [Drawing.GraphicsUnit]::Pixel)
    foreach ($tab in 'Rooms and groups', 'Audio and sound', 'Settings and diagnostics') {
        $width = $g.MeasureString($tab, $font, 1000, [Drawing.StringFormat]::GenericTypographic).Width
        Text $tab $x ($y + 10) 14 'Segoe UI' (Color '#ffffff' $(if ($i -eq $selected) { 255 } else { 190 }))
        if ($i -eq $selected) { Box $x ($y + 25) $width 3 1.5 (Color $accent) $null }
        $x += $width + 24
        $i++
    }
    $font.Dispose()
}

# Main window as the app opens it (client area 884 x 752); 24 px on both sides.
function New-Main([int]$selected, [int]$height = 752) {
    $bitmap = New-Window 884 $height 'Sonos Windows Bridge'
    Card 24 44 836 178
    Transport 37 55 810
    Tabs 246 $selected
    return $bitmap
}

# --- Rooms and groups ---
$window = New-Main 0
Volumes 24 288 836
Strong 'Playback' 24 388
$top = 408
foreach ($group in @(@('Living Room + Kitchen', 'Playing', $true), @('Office', 'Stopped', $false))) {
    # The selected target is only tinted.
    if ($group[2]) { Box 24 $top 836 47 8 (Color '#ffffff' 14) $null }
    Card 24 $top 836 47
    Text $group[0] 37 ($top + 15)
    Hint $group[1] 37 ($top + 33)
    IconButton 0xE768 717 ($top + 10) -Disabled:$group[2]
    IconButton 0xE769 763 ($top + 10) -Disabled:(-not $group[2])
    IconButton 0xE71A 809 ($top + 10) -Disabled:(-not $group[2])
    $top += 55
}
Strong 'Rooms' 24 535
$top = 556
foreach ($room in @(
        @('Living Room', "Home theater, 3 devices $dot Group: Living Room + Kitchen", $true),
        @('Kitchen', "Single speaker $dot Group: Living Room + Kitchen", $true),
        @('Office', "Stereo pair $dot Not grouped", $false))) {
    Card 24 $top 836 47
    Strong $room[0] 37 ($top + 15)
    Hint $room[1] 37 ($top + 33)
    Button 'Add to group' 617 ($top + 8) 118 -Disabled:$room[2]
    Button 'Leave group' 743 ($top + 8) 104 -Disabled:(-not $room[2])
    $top += 55
}
Save-Window $window 'preview-rooms.png'

# --- Audio and sound ---
$window = New-Main 1 1224
Card 24 288 411 233
Strong 'Audio source' 37 308
Combo 'Capture' 'All Windows sound' 37 330 385
Meters 37 407 385
Text 'Mute PC while streaming' 37 457
Toggle 37 480 $true

Card 24 530 411 128
Text 'Stream output gain' 37 550
Slider 37 579 311 0.333
Mono '+8,0 dB' 422 579 2
Hint 'At 0 dB with the EQ off the signal stays untouched.' 37 608
Hint 'The limiter only acts above 0 dBFS. The value is stored' 37 624
Hint 'separately for playback device and system sound/app.' 37 640

Card 448 288 412 442
Strong 'Sound' 461 308
Text 'Equalizer' 461 335
Toggle 461 358 $false
$top = 402
foreach ($band in 'Bass (dB)', 'Mids (dB)', 'Treble (dB)') {
    Text $band 461 $top 14 'Segoe UI' (Color '#ffffff' 90)
    Slider 461 ($top + 29) 386 0.5 -Disabled
    $top += 59
}
Text ('Balance (left {0} right)' -f [char]0x2013) 461 579
Slider 461 608 386 0.5
Text 'Pre-amp gain (dB)' 461 638
Slider 461 667 386 0.667
Button 'Reset sound' 461 687 112

Card 24 739 836 235
Strong 'Sonos sound' 37 759
Text 'Living Room' 37 785
Text 'Loudness' 37 808; Toggle 37 820 $true
Text 'Night mode' 157 808; Toggle 157 820 $false
Text 'Speech enhancement' 277 808; Toggle 277 820 $false
Text 'Kitchen' 37 861
Text 'Loudness' 37 884; Toggle 37 896 $true
Text 'Volume compensation at start' 37 929
Slider 37 949 734 0
Mono '+0' 847 940 2
Hint 'Raises the Sonos group volume by this value at start and subtracts it again on stop. Applies from the next start.' 37 964

Card 24 982 836 170
Strong 'Format and latency' 37 1002
foreach ($radio in @(@(37, 'Lossless WAV (ultra low latency)', $true), @(447, 'AAC (high stability)', $false))) {
    $ring = New-Object Drawing.SolidBrush($(if ($radio[2]) { Color $accent } else { Color '#ffffff' 140 }))
    $g.FillEllipse($ring, [float]$radio[0], 1018, 20, 20)
    $ring.Dispose()
    $core = New-Object Drawing.SolidBrush((Color '#222427'))
    if ($radio[2]) { $g.FillEllipse($core, [float]($radio[0] + 5), 1023, 10, 10) } else { $g.FillEllipse($core, [float]($radio[0] + 1), 1019, 18, 18) }
    $core.Dispose()
    Text $radio[1] ($radio[0] + 28) 1028
}
Text '24-bit instead of 16-bit' 37 1055
Toggle 37 1068 $true
Text 'Buffer' 37 1099
Slider 37 1116 670 0.143
Mono 'Buffer: 300 ms' 847 1108 2
Box 37 1128 810 3 1.5 (Color '#ffffff' 60) $null
Box 37 1128 160 3 1.5 (Color $accent) $null
Mono 'Buffer fill: 296 ms' 37 1141

Card 24 1160 836 48
Text 'Surround downmix (5.1 / 7.1)' 41 1184
Glyph 0xE70D 836 1184 12
Save-Window $window 'preview-audio.png'

# --- Settings and diagnostics ---
$window = New-Main 2 1424
Card 24 288 836 222
Strong 'General' 37 308
Text 'Start with Windows' 37 334; Toggle 37 346 $true
Text 'Start minimized to the tray' 200 334; Toggle 200 346 $true
Text 'Reconnect automatically (applies from the next start)' 415 334; Toggle 415 346 $true
Combo 'Language' 'Same as Windows' 37 376 399
Combo 'Default room' 'Living Room' 448 376 399
Hint 'Takes effect after restarting the app.' 37 446
Button 'Show the introduction again' 37 464 200

Card 24 518 836 144
Strong 'Updates' 37 538
Text 'Check GitHub for updates automatically' 37 564
Toggle 37 576 $true
Button 'Check for updates now' 37 604 170
Text "Installed: 1.0.0 $dot GitHub: 1.0.0 (up to date)" 219 620
Hint 'The check only reads release information from api.github.com. No personal data is sent.' 37 648

Card 24 670 836 192
Strong 'Network and firewall' 37 690
Text "This PC: 192.168.1.20 $dot Sonos player: 192.168.1.30" 37 716
Text 'Streaming port (applies from the next start)' 37 742
Box 37 755 810 32 4 (Color '#ffffff' 16) (Color '#ffffff' 22)
Text '51400' 49 771
Text 'Firewall: incoming connections on TCP 51400 are allowed.' 37 805
Button 'Allow in firewall' 37 820 130 -Disabled
Button 'Check again' 175 820 110

Card 24 870 836 308
Strong 'Diagnostics' 37 890
Button 'Open log folder' 37 906 130
Button 'Copy diagnostics' 175 906 140
Mono '10:15:42  Diagnostics copied to the clipboard.' 49 962

Card 24 1186 836 222
Strong 'About & privacy' 37 1206
Text 'Sonos Windows Bridge 1.0.0' 37 1236
Button 'Show release notes' 235 1220 150
Text 'Runs locally: no cloud, no account, no telemetry. The only internet access is the optional GitHub update check' 37 1268
Text 'and update downloads you start. Settings and logs are stored only in %AppData%\SonosWindowsBridge\.' 37 1287
Text 'Open source under the MIT License.' 37 1314
Text ('{0} 2026 Damon C. Wohlgemuth-Link' -f [char]0xA9) 37 1340
Text 'https://github.com/dwohlgemuth-link' 37 1364 14 'Segoe UI' (Color $accent)
Hint 'Sonos is a registered trademark of Sonos, Inc. This project is independent open-source software and is not affiliated with Sonos, Inc.' 37 1390
Save-Window $window 'preview-settings.png'

# --- Tray flyout (FlyoutWindow.cs: 380 x 620) ---
$window = New-Window 380 620 '' -Flyout
Transport 16 16 348 -Stacked
Volumes 16 220 348
Strong 'Audio source' 16 334
Combo 'Capture' 'All Windows sound' 16 354 348
Meters 16 430 348
Text 'Mute PC while streaming' 16 480
Toggle 16 496 $true
Save-Window $window 'preview-tray.png'

$appIcon.Dispose(); $icon.Dispose()
Write-Host 'Preview mockups written.'
