param(
    [string]$OutDir = (Join-Path $PSScriptRoot '..\assets')
)
Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

function New-RoundedRect([float]$x,[float]$y,[float]$w,[float]$h,[float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

$size = 256
$bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
$g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
$g.Clear([System.Drawing.Color]::Transparent)

# A soft iOS-style squircle. Cuewheel is a user-side control surface, so the
# mark is a wheel with one warm cue bead rather than a literal glove or robot.
$tile = New-RoundedRect 16 16 224 224 54
$bg1 = [System.Drawing.Color]::FromArgb(255, 58, 104, 255)
$bg2 = [System.Drawing.Color]::FromArgb(255, 105, 61, 242)
$bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.Rectangle 16,16,224,224), $bg1, $bg2, 45
$g.FillPath($bgBrush, $tile)

# Quiet top light.
$g.SetClip($tile)
$sheenRect = New-Object System.Drawing.Rectangle 16, 16, 224, 112
$sheen = New-Object System.Drawing.Drawing2D.LinearGradientBrush $sheenRect, ([System.Drawing.Color]::FromArgb(45,255,255,255)), ([System.Drawing.Color]::FromArgb(0,255,255,255)), 90
$g.FillRectangle($sheen, $sheenRect)

# A very soft bottom shade gives the tile depth without a bevel.
$shadeRect = New-Object System.Drawing.Rectangle 16, 178, 224, 62
$shade = New-Object System.Drawing.Drawing2D.LinearGradientBrush $shadeRect, ([System.Drawing.Color]::FromArgb(0,0,0,0)), ([System.Drawing.Color]::FromArgb(44,0,0,0)), 90
$g.FillRectangle($shade, $shadeRect)
$g.ResetClip()

# Wheel ring: a C with a deliberate gap at the upper right. The gap is the
# "cue" slot; the warm bead sits in it.
$ringRect = New-Object System.Drawing.Rectangle 70, 70, 116, 116
$ringShadowPen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(52, 0, 0, 0)), 29
$ringShadowPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
$ringShadowPen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
$g.DrawArc($ringShadowPen, 70, 71, 116, 116, 336, 312)

$ringBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.Rectangle 70,70,116,116),
    ([System.Drawing.Color]::FromArgb(255, 255, 255, 255)),
    ([System.Drawing.Color]::FromArgb(255, 216, 229, 255)), 90
$ringPen = New-Object System.Drawing.Pen $ringBrush, 28
$ringPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
$ringPen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
$g.DrawArc($ringPen, 70, 70, 116, 116, 336, 312)

# Cue bead.
$beadX = 166.5
$beadY = 85.0
$beadShadow = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(60, 0, 0, 0))
$g.FillEllipse($beadShadow, $beadX - 18, $beadY - 16, 38, 38)
$beadBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.Rectangle 148,67,38,38),
    ([System.Drawing.Color]::FromArgb(255, 255, 224, 150)),
    ([System.Drawing.Color]::FromArgb(255, 255, 184, 92)), 90
$g.FillEllipse($beadBrush, $beadX - 19, $beadY - 19, 38, 38)
$beadHighlight = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(105, 255, 255, 255))
$g.FillEllipse($beadHighlight, $beadX - 10, $beadY - 13, 12, 8)

# A hairline rim.
$rimPen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(38, 255, 255, 255)), 1.5
$g.DrawPath($rimPen, $tile)

$pngPath = Join-Path $OutDir 'app.png'
$bmp.Save($pngPath, [System.Drawing.Imaging.ImageFormat]::Png)

# Build a multi-size ICO. Frames use uncompressed 32-bit DIBs rather than
# PNG-compressed entries: System.Drawing (used by the tray icon) mis-decodes
# PNG frames on some Windows builds, while DIB frames render correctly in the
# tray, taskbar and Explorer.
function Get-IconFrame([int]$s, [System.Drawing.Bitmap]$source) {
    $small = New-Object System.Drawing.Bitmap $s, $s, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $sg = [System.Drawing.Graphics]::FromImage($small)
    $sg.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $sg.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $sg.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $sg.DrawImage($source, (New-Object System.Drawing.Rectangle 0, 0, $s, $s))
    $rect = New-Object System.Drawing.Rectangle 0, 0, $s, $s
    $locked = $small.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly,
        [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $stride = $locked.Stride
    $pixels = New-Object byte[] ($stride * $s)
    [System.Runtime.InteropServices.Marshal]::Copy($locked.Scan0, $pixels, 0, $pixels.Length)
    $small.UnlockBits($locked)

    $maskStride = [int]([Math]::Floor(($s + 31) / 32) * 4)
    $ms = New-Object System.IO.MemoryStream
    $bw = New-Object System.IO.BinaryWriter $ms
    $bw.Write([UInt32]40)          # BITMAPINFOHEADER
    $bw.Write([Int32]$s)           # width
    $bw.Write([Int32]($s * 2))     # XOR + AND height
    $bw.Write([UInt16]1)           # planes
    $bw.Write([UInt16]32)          # bpp
    $bw.Write([UInt32]0)           # BI_RGB
    $bw.Write([UInt32]($s * $s * 4))
    $bw.Write([Int32]0); $bw.Write([Int32]0)
    $bw.Write([UInt32]0); $bw.Write([UInt32]0)
    for ($y = $s - 1; $y -ge 0; $y--) {
        $bw.Write($pixels, $y * $stride, $s * 4)
    }
    for ($y = $s - 1; $y -ge 0; $y--) {
        $mask = New-Object byte[] $maskStride
        for ($x = 0; $x -lt $s; $x++) {
            $alpha = $pixels[$y * $stride + $x * 4 + 3]
            if ($alpha -lt 16) {
                $mask[[int][Math]::Floor($x / 8)] = $mask[[int][Math]::Floor($x / 8)] -bor (0x80 -shr ($x % 8))
            }
        }
        $bw.Write($mask, 0, $maskStride)
    }
    $bw.Flush()
    $bytes = $ms.ToArray()
    $bw.Close(); $ms.Dispose(); $sg.Dispose(); $small.Dispose()
    return ,$bytes
}

$sizes = @(16,24,32,48,64,128,256)
$frames = @()
foreach ($s in $sizes) {
    $frames += ,@($s, (Get-IconFrame $s $bmp))
}

$icoPath = Join-Path $OutDir 'app.ico'
$fs = [System.IO.File]::Create($icoPath)
$bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([UInt16]0)          # reserved
$bw.Write([UInt16]1)          # icon
$bw.Write([UInt16]$frames.Count)
$offset = 6 + (16 * $frames.Count)
foreach ($f in $frames) {
    $s = $f[0]; $data = $f[1]
    $bw.Write([Byte]($(if ($s -ge 256) {0} else {$s})))
    $bw.Write([Byte]($(if ($s -ge 256) {0} else {$s})))
    $bw.Write([Byte]0)
    $bw.Write([Byte]0)
    $bw.Write([UInt16]1)
    $bw.Write([UInt16]32)
    $bw.Write([UInt32]$data.Length)
    $bw.Write([UInt32]$offset)
    $offset += $data.Length
}
foreach ($f in $frames) { $bw.Write($f[1]) }
$bw.Flush(); $bw.Close(); $fs.Close()

$g.Dispose(); $bmp.Dispose(); $tile.Dispose(); $bgBrush.Dispose(); $sheen.Dispose(); $shade.Dispose()
$ringShadowPen.Dispose(); $ringPen.Dispose(); $ringBrush.Dispose(); $beadShadow.Dispose(); $beadBrush.Dispose()
$beadHighlight.Dispose(); $rimPen.Dispose()
Write-Output "Wrote $pngPath and $icoPath"
