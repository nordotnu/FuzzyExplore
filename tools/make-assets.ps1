# Draws every image FuzzyExplore needs from one piece of vector-style artwork:
#   src\Assets\app.ico          exe / tray / window icon (16-256 px)
#   msix\Assets\*.png           MSIX package logos, every scale + taskbar target sizes
#   store\logos\*.png           Partner Center listing art (logo, box art, poster)
# Run with Windows PowerShell:  powershell -ExecutionPolicy Bypass -File tools\make-assets.ps1
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)

$Blue = [System.Drawing.Color]::FromArgb(255, 0x3B, 0x8C, 0xFF)
$Violet = [System.Drawing.Color]::FromArgb(255, 0x5B, 0x4B, 0xF0)

function New-RoundedPath([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = [Math]::Min($r * 2, [Math]::Min($w, $h))
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function New-Canvas([int]$w, [int]$h) {
    $bmp = New-Object System.Drawing.Bitmap $w, $h, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'; $g.InterpolationMode = 'HighQualityBicubic'
    $g.TextRenderingHint = 'AntiAliasGridFit'
    $g.Clear([System.Drawing.Color]::Transparent)
    return @{ Bitmap = $bmp; Graphics = $g }
}

# The magnifier glyph inside a square of side $s at ($x,$y).
function Draw-Glyph($g, [float]$x, [float]$y, [float]$s) {
    $stroke = [Math]::Max(1.6, $s * 0.105)
    $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::White), $stroke
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
    $cx = $x + $s * 0.44; $cy = $y + $s * 0.44; $r = $s * 0.20
    $g.DrawEllipse($pen, ($cx - $r), ($cy - $r), (2 * $r), (2 * $r))
    $hx = $cx + $r * 0.72; $hy = $cy + $r * 0.72
    $g.DrawLine($pen, $hx, $hy, ($x + $s * 0.74), ($y + $s * 0.74))
    $pen.Dispose()
}

# The app icon (rounded gradient square + glyph) in a square of side $s at ($x,$y).
function Draw-Icon($g, [float]$x, [float]$y, [float]$s) {
    $pad = [Math]::Max(0.5, $s * 0.04)
    $rect = New-Object System.Drawing.RectangleF ($x + $pad), ($y + $pad), ($s - 2 * $pad), ($s - 2 * $pad)
    $bg = New-RoundedPath $rect.X $rect.Y $rect.Width $rect.Height ($s * 0.22)
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, $Blue, $Violet, 45.0
    $g.FillPath($grad, $bg)
    $hl = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, ([System.Drawing.Color]::FromArgb(60, 255, 255, 255)), ([System.Drawing.Color]::FromArgb(0, 255, 255, 255)), 90.0
    $g.FillPath($hl, $bg)
    Draw-Glyph $g $x $y $s
    $grad.Dispose(); $hl.Dispose(); $bg.Dispose()
}

function Save-Png($canvas, [string]$path) {
    New-Item -ItemType Directory -Force (Split-Path -Parent $path) | Out-Null
    $canvas.Graphics.Dispose()
    $canvas.Bitmap.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $canvas.Bitmap.Dispose()
}

# Icon centered on a transparent w x h canvas, sized to $fraction of the shorter side.
function Write-Logo([string]$path, [int]$w, [int]$h, [double]$fraction) {
    $c = New-Canvas $w $h
    $s = [Math]::Round([Math]::Min($w, $h) * $fraction)
    Draw-Icon $c.Graphics (($w - $s) / 2) (($h - $s) / 2) $s
    Save-Png $c $path
}

# ---- app.ico -------------------------------------------------------------------------------------
$icoSizes = 16, 20, 24, 32, 40, 48, 64, 256
$pngs = foreach ($s in $icoSizes) {
    $c = New-Canvas $s $s
    Draw-Icon $c.Graphics 0 0 $s
    $c.Graphics.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $c.Bitmap.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $c.Bitmap.Dispose()
    , $ms.ToArray()
}
$ico = Join-Path $root 'src\Assets\app.ico'
$fs = [System.IO.File]::Create($ico); $bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$icoSizes.Count)
$offset = 6 + 16 * $icoSizes.Count
for ($i = 0; $i -lt $icoSizes.Count; $i++) {
    $s = $icoSizes[$i]; $dim = if ($s -ge 256) { 0 } else { $s }
    $bw.Write([byte]$dim); $bw.Write([byte]$dim); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([UInt16]1); $bw.Write([UInt16]32); $bw.Write([UInt32]$pngs[$i].Length); $bw.Write([UInt32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $bw.Write($p) }
$bw.Close()

# ---- MSIX package logos ----------------------------------------------------------------------------
$assets = Join-Path $root 'msix\Assets'
if (Test-Path $assets) { Remove-Item $assets -Recurse -Force }
$scales = 100, 125, 150, 200, 400

foreach ($scale in $scales) {
    $f = $scale / 100
    # Square44x44: app list / taskbar / Start (icon nearly fills it)
    $n = [int][Math]::Round(44 * $f); Write-Logo "$assets\Square44x44Logo.scale-$scale.png" $n $n 1.0
    # StoreLogo: shown by the Store and installer
    $n = [int][Math]::Round(50 * $f); Write-Logo "$assets\StoreLogo.scale-$scale.png" $n $n 1.0
    # Tiles (Windows 10 Start): icon centered with breathing room
    $n = [int][Math]::Round(71 * $f); Write-Logo "$assets\SmallTile.scale-$scale.png" $n $n 0.62
    $n = [int][Math]::Round(150 * $f); Write-Logo "$assets\Square150x150Logo.scale-$scale.png" $n $n 0.56
    $n = [int][Math]::Round(310 * $f); Write-Logo "$assets\LargeTile.scale-$scale.png" $n $n 0.5
    Write-Logo "$assets\Wide310x150Logo.scale-$scale.png" ([int][Math]::Round(310 * $f)) ([int][Math]::Round(150 * $f)) 0.56
}
# Exact pixel sizes for the taskbar, Alt+Tab, Start list and file icons (plated and unplated)
foreach ($t in 16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 256) {
    Write-Logo "$assets\Square44x44Logo.targetsize-$t.png" $t $t 1.0
    Write-Logo "$assets\Square44x44Logo.targetsize-$($t)_altform-unplated.png" $t $t 1.0
    Write-Logo "$assets\Square44x44Logo.targetsize-$($t)_altform-lightunplated.png" $t $t 1.0
}

# ---- Store listing art -----------------------------------------------------------------------------
$store = Join-Path $root 'store\logos'
Write-Logo "$store\StoreLogo-300x300.png" 300 300 0.92

function Write-BoxArt([string]$path, [int]$w, [int]$h) {
    $c = New-Canvas $w $h; $g = $c.Graphics
    $full = New-Object System.Drawing.RectangleF 0, 0, $w, $h
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush $full, $Blue, $Violet, 45.0
    $g.FillRectangle($grad, $full)
    $glow = New-Object System.Drawing.Drawing2D.LinearGradientBrush $full, ([System.Drawing.Color]::FromArgb(50, 255, 255, 255)), ([System.Drawing.Color]::FromArgb(0, 255, 255, 255)), 90.0
    $g.FillRectangle($glow, $full)
    $s = [Math]::Min($w, $h) * 0.5
    Draw-Glyph $g (($w - $s) / 2) ($h * 0.40 - $s / 2) $s
    $font = New-Object System.Drawing.Font 'Segoe UI Semibold', ([float]($w * 0.085)), ([System.Drawing.FontStyle]::Regular), ([System.Drawing.GraphicsUnit]::Pixel)
    $sub = New-Object System.Drawing.Font 'Segoe UI', ([float]($w * 0.04)), ([System.Drawing.FontStyle]::Regular), ([System.Drawing.GraphicsUnit]::Pixel)
    $fmt = New-Object System.Drawing.StringFormat; $fmt.Alignment = 'Center'
    $white = [System.Drawing.Brushes]::White
    $soft = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(215, 255, 255, 255))
    $g.DrawString('FuzzyExplore', $font, $white, (New-Object System.Drawing.RectangleF 0, ($h * 0.66), $w, ($w * 0.12)), $fmt)
    $g.DrawString('Fuzzy finder for File Explorer', $sub, $soft, (New-Object System.Drawing.RectangleF 0, ($h * 0.66 + $w * 0.115), $w, ($w * 0.07)), $fmt)
    Save-Png $c $path
}
Write-BoxArt "$store\BoxArt-1080x1080.png" 1080 1080
Write-BoxArt "$store\Poster-720x1080.png" 720 1080

"Assets written: $((Get-ChildItem $assets).Count) package logos, app.ico, $((Get-ChildItem $store).Count) store logos"
