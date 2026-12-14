# Generates assets\ALEFirewall.ico and assets\ALEFirewall-shield.png.
#
# The mark is a shield drawn as an explicit vector path rather than an icon-font
# glyph. Two reasons:
#
#   * Icon fonts differ between Windows builds ("Segoe Fluent Icons" vs the older
#     "Segoe MDL2 Assets") and their glyphs carry large ascent/descent padding,
#     so MeasureString/DrawString "centring" lands the shape visibly off-centre.
#   * The app header draws the same geometry as a XAML Path, so the exe icon and
#     the in-app badge are identical by construction rather than by tuning.
#
# Geometry lives in a 24x24 design space; everything below scales from it.

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$root = Split-Path -Parent $PSScriptRoot
$outDir = Join-Path $env:TEMP ('alefirewall-icon-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $outDir | Out-Null

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256

# Windows 11 accent blue, slightly deeper at the bottom for depth.
$topColor = [System.Drawing.Color]::FromArgb(255, 0x2C, 0x8C, 0xE8)
$bottomColor = [System.Drawing.Color]::FromArgb(255, 0x0A, 0x5C, 0xC8)

# Keep these numbers identical to the Path data in MainWindow.xaml.
$design = 24.0

function New-ShieldPath {
    param([double]$Scale, [double]$OffsetX, [double]$OffsetY)

    $sx = { param($v) [float]($OffsetX + $v * $Scale) }
    $sy = { param($v) [float]($OffsetY + $v * $Scale) }

    $path = [System.Drawing.Drawing2D.GraphicsPath]::new()

    # Top centre, rounded shoulders, straight flanks, curved bottom tip.
    $path.AddBezier(
        (& $sx 12),   (& $sy 2.0),
        (& $sx 14.6), (& $sy 3.4),
        (& $sx 17.6), (& $sy 4.4),
        (& $sx 20.4), (& $sy 4.8))
    $path.AddLine((& $sx 20.4), (& $sy 4.8), (& $sx 20.4), (& $sy 10.8))
    $path.AddBezier(
        (& $sx 20.4), (& $sy 10.8),
        (& $sx 20.4), (& $sy 16.2),
        (& $sx 16.9), (& $sy 20.2),
        (& $sx 12),   (& $sy 22.0))
    $path.AddBezier(
        (& $sx 12),   (& $sy 22.0),
        (& $sx 7.1),  (& $sy 20.2),
        (& $sx 3.6),  (& $sy 16.2),
        (& $sx 3.6),  (& $sy 10.8))
    $path.AddLine((& $sx 3.6), (& $sy 10.8), (& $sx 3.6), (& $sy 4.8))
    $path.AddBezier(
        (& $sx 3.6),  (& $sy 4.8),
        (& $sx 6.4),  (& $sy 4.4),
        (& $sx 9.4),  (& $sy 3.4),
        (& $sx 12),   (& $sy 2.0))
    $path.CloseFigure()

    return $path
}

# ---------------------------------------------------------------------------
# Step 1: bare mark on transparency (the app header binds to this file).
# ---------------------------------------------------------------------------
$markSize = 256
$markBmp = [System.Drawing.Bitmap]::new($markSize, $markSize, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$markG = [System.Drawing.Graphics]::FromImage($markBmp)
$markG.Clear([System.Drawing.Color]::Transparent)
$markG.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias

$markScale = ($markSize * 0.86) / $design
$markOffset = ($markSize - $design * $markScale) / 2.0
$markPath = New-ShieldPath -Scale $markScale -OffsetX $markOffset -OffsetY $markOffset
$markPen = [System.Drawing.Pen]::new([System.Drawing.Color]::White, [float](1.85 * $markScale))
$markPen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
$markPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
$markPen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round

$markG.DrawPath($markPen, $markPath)
$markG.Dispose()
$markPath.Dispose()
$markPen.Dispose()

$markFile = Join-Path $root 'assets\ALEFirewall-shield.png'
New-Item -ItemType Directory -Force -Path (Split-Path $markFile) | Out-Null
$markBmp.Save($markFile, [System.Drawing.Imaging.ImageFormat]::Png)
$markBmp.Dispose()
Write-Output ("wrote " + $markFile)

# ---------------------------------------------------------------------------
# Step 2: tiles at every icon size.
# ---------------------------------------------------------------------------
foreach ($size in $sizes) {
    $s = [float]$size
    $bmp = [System.Drawing.Bitmap]::new([int]$size, [int]$size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    # Rounded square: Win11 uses roughly a 22% corner radius at these sizes.
    $inset = [float][Math]::Max(0.5, $s * 0.02)
    $radius = [float]($s * 0.22)
    $d = [float]($radius * 2.0)
    $rect = [System.Drawing.RectangleF]::new(
        $inset, $inset,
        [float]($s - 2.0 * $inset),
        [float]($s - 2.0 * $inset))

    $tile = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $tile.AddArc($rect.X, $rect.Y, $d, $d, 180, 90)
    $tile.AddArc([float]($rect.Right - $d), $rect.Y, $d, $d, 270, 90)
    $tile.AddArc([float]($rect.Right - $d), [float]($rect.Bottom - $d), $d, $d, 0, 90)
    $tile.AddArc($rect.X, [float]($rect.Bottom - $d), $d, $d, 90, 90)
    $tile.CloseFigure()

    $brush = [System.Drawing.Drawing2D.LinearGradientBrush]::new($rect, $topColor, $bottomColor, 90.0)
    $g.FillPath($brush, $tile)

    # The design box itself is centred on the tile, so the drawn shield is
    # centred too — no optical nudging required.
    $scale = ($s * 0.70) / $design
    $offset = ($s - $design * $scale) / 2.0
    $shield = New-ShieldPath -Scale $scale -OffsetX $offset -OffsetY $offset

    $pen = [System.Drawing.Pen]::new([System.Drawing.Color]::White, [float][Math]::Max(1.1, 1.85 * $scale))
    $pen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
    $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round

    $g.DrawPath($pen, $shield)

    $g.Dispose()
    $bmp.Save((Join-Path $outDir ("icon-{0}.png" -f $size)), [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    $tile.Dispose()
    $brush.Dispose()
    $shield.Dispose()
    $pen.Dispose()
}

# ---------------------------------------------------------------------------
# Step 3: assemble a multi-resolution ICO with PNG frames.
# ---------------------------------------------------------------------------
$frames = @()
foreach ($size in $sizes) {
    $frames += ,([System.IO.File]::ReadAllBytes((Join-Path $outDir ("icon-{0}.png" -f $size))))
}

$count = $sizes.Count
$ms = [System.IO.MemoryStream]::new()
$bw = [System.IO.BinaryWriter]::new($ms)

$bw.Write([uint16]0)
$bw.Write([uint16]1)
$bw.Write([uint16]$count)

$offset = 6 + 16 * $count
for ($i = 0; $i -lt $count; $i++) {
    $size = $sizes[$i]
    $data = $frames[$i]
    $dim = if ($size -ge 256) { 0 } else { $size }
    $bw.Write([byte]$dim)
    $bw.Write([byte]$dim)
    $bw.Write([byte]0)
    $bw.Write([byte]0)
    $bw.Write([uint16]1)
    $bw.Write([uint16]32)
    $bw.Write([uint32]$data.Length)
    $bw.Write([uint32]$offset)
    $offset += $data.Length
}
foreach ($data in $frames) { $bw.Write($data) }
$bw.Flush()

$icoPath = Join-Path $root 'assets\ALEFirewall.ico'
[System.IO.File]::WriteAllBytes($icoPath, $ms.ToArray())
$bw.Dispose()
$ms.Dispose()
Remove-Item -Recurse -Force $outDir

Write-Output ("wrote " + $icoPath + " (" + (Get-Item $icoPath).Length + " bytes)")
