# Draws the ScreenFit icon (a monitor whose bottom strip is black, with an arrow lifting the picture up)
# and writes it as a multi-size .ico file.
param([string]$Out = (Join-Path $PSScriptRoot '..\assets\ScreenFit.ico'))

Add-Type -AssemblyName System.Drawing

function New-RoundRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = [Math]::Max(0.5, $r * 2)
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function Draw-Icon([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)
    $u = $s / 32.0

    $frame = [System.Drawing.Color]::FromArgb(255, 38, 44, 54)
    $frameBrush = New-Object System.Drawing.SolidBrush $frame

    # stand
    $g.FillRectangle($frameBrush, [float](13 * $u), [float](23 * $u), [float](6 * $u), [float](4 * $u))
    $g.FillPath($frameBrush, (New-RoundRect (8 * $u) (26.5 * $u) (16 * $u) (3 * $u) (1.2 * $u)))

    # body
    $g.FillPath($frameBrush, (New-RoundRect (1 * $u) (2.5 * $u) (30 * $u) (21.5 * $u) (2.6 * $u)))

    # screen: blue picture on top, black dead strip at the bottom
    $sx = 3 * $u; $sy = 4.5 * $u; $sw = 26 * $u; $sh = 17.5 * $u
    $split = $sy + $sh * 0.66
    $blue = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.PointF $sx, $sy), (New-Object System.Drawing.PointF $sx, $split), ([System.Drawing.Color]::FromArgb(255, 82, 170, 255)), ([System.Drawing.Color]::FromArgb(255, 20, 98, 214))
    $g.FillRectangle($blue, [float]$sx, [float]$sy, [float]$sw, [float]($split - $sy))
    $g.FillRectangle([System.Drawing.Brushes]::Black, [float]$sx, [float]$split, [float]$sw, [float]($sy + $sh - $split))

    # amber line where the picture now ends
    $lineW = [float][Math]::Max(1.0, 1.3 * $u)
    $amber = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 255, 196, 0)), $lineW
    $g.DrawLine($amber, [float]$sx, [float]$split, [float]($sx + $sw), [float]$split)

    # white arrow pointing up in the picture
    $cx = 16 * $u
    $arrow = New-Object System.Drawing.Pen ([System.Drawing.Color]::White), ([float][Math]::Max(1.2, 2.4 * $u))
    $arrow.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $arrow.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $arrow.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
    $top = 7 * $u; $bottom = $split - 2.2 * $u
    $g.DrawLine($arrow, [float]$cx, [float]$bottom, [float]$cx, [float]$top)
    $g.DrawLines($arrow, [System.Drawing.PointF[]]@(
        (New-Object System.Drawing.PointF ($cx - 4.2 * $u), ($top + 4.2 * $u)),
        (New-Object System.Drawing.PointF $cx, $top),
        (New-Object System.Drawing.PointF ($cx + 4.2 * $u), ($top + 4.2 * $u))))

    $g.Dispose()
    return $bmp
}

# classic bitmap icon entry (32-bit BGRA, bottom-up, followed by an empty AND mask)
function Get-DibBytes([System.Drawing.Bitmap]$bmp) {
    $s = $bmp.Width
    $rect = New-Object System.Drawing.Rectangle 0, 0, $s, $s
    $data = $bmp.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $stride = $data.Stride
    $raw = New-Object byte[] ($stride * $s)
    [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $raw, 0, $raw.Length)
    $bmp.UnlockBits($data)
    $maskRow = [int]([Math]::Ceiling($s / 32.0) * 4)
    $ms = New-Object System.IO.MemoryStream
    $bw = New-Object System.IO.BinaryWriter $ms
    $bw.Write([int]40); $bw.Write([int]$s); $bw.Write([int]($s * 2))
    $bw.Write([int16]1); $bw.Write([int16]32); $bw.Write([int]0)
    $bw.Write([int]($s * $s * 4 + $maskRow * $s)); $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0)
    for ($y = $s - 1; $y -ge 0; $y--) { $bw.Write($raw, $y * $stride, $s * 4) }
    $bw.Write((New-Object byte[] ($maskRow * $s)))
    $bw.Flush()
    return ,$ms.ToArray()
}

function Get-PngBytes([System.Drawing.Bitmap]$bmp) {
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    return ,$ms.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 256
$images = @()
foreach ($s in $sizes) {
    $bmp = Draw-Icon $s
    if ($s -ge 256) { $images += ,(Get-PngBytes $bmp) } else { $images += ,(Get-DibBytes $bmp) }
    $bmp.Dispose()
}

$dir = Split-Path -Parent $Out
if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Force $dir | Out-Null }
$fs = [System.IO.File]::Create($Out)
$bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]
    $bw.Write([byte]($s % 256)); $bw.Write([byte]($s % 256)); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([UInt16]1); $bw.Write([UInt16]32)
    $bw.Write([UInt32]$images[$i].Length); $bw.Write([UInt32]$offset)
    $offset += $images[$i].Length
}
foreach ($img in $images) { $bw.Write($img) }
$bw.Flush(); $bw.Close()
Write-Output "Icon written: $Out"
