# Draws the app icon (a keep with a bright keyhole, teal stone, on a slate squircle)
# into a multi-size .ico and a 256 px PNG. Each size is drawn at 4x and downsampled.
# Run once; the output is committed.
param([string]$Out = "$PSScriptRoot\..\src\Bastion\Assets\bastion.ico")

Add-Type -AssemblyName System.Drawing

function P([double]$x, [double]$y, [double]$s) { New-Object System.Drawing.PointF ([single]($x * $s)), ([single]($y * $s)) }

function Draw-Tower($g, [double]$s, [bool]$tiny) {
    $hi = [System.Drawing.Color]::FromArgb(255, 94, 200, 189)
    $lo = [System.Drawing.Color]::FromArgb(255, 31, 122, 113)
    $rect = New-Object System.Drawing.RectangleF 0, 0, $s, $s
    $stone = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, $hi, $lo, 90
    $t = New-Object System.Drawing.Drawing2D.GraphicsPath
    # Body with a slight batter (wider at the base); coordinates in 0..1.
    $t.AddPolygon(@((P 0.335 0.36 $s), (P 0.665 0.36 $s), (P 0.69 0.78 $s), (P 0.31 0.78 $s)))
    $g.FillPath($stone, $t)
    # Parapet and three merlons
    $g.FillRectangle($stone, [single](0.29 * $s), [single](0.30 * $s), [single](0.42 * $s), [single](0.07 * $s))
    foreach ($x in 0.29, 0.455, 0.62) { $g.FillRectangle($stone, [single]($x * $s), [single](0.215 * $s), [single](0.09 * $s), [single](0.10 * $s)) }
    # The keyhole: the one bright point, like Kestrel's eye
    $light = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 236, 250, 247))
    $r = if ($tiny) { 0.075 } else { 0.06 }
    $g.FillEllipse($light, [single]((0.5 - $r) * $s), [single]((0.53 - $r) * $s), [single](2 * $r * $s), [single](2 * $r * $s))
    $k = New-Object System.Drawing.Drawing2D.GraphicsPath
    $k.AddPolygon(@((P 0.47 0.54 $s), (P 0.53 0.54 $s), (P 0.555 0.68 $s), (P 0.445 0.68 $s)))
    $g.FillPath($light, $k)
}

function New-Frame([int]$size) {
    $s = $size * 4
    $big = New-Object System.Drawing.Bitmap $s, $s
    $g = [System.Drawing.Graphics]::FromImage($big)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)

    $m = [single]($s * 0.01); $w = [single]($s - 2 * $m); $d = [single]($s * 0.45)
    $sq = New-Object System.Drawing.Drawing2D.GraphicsPath
    $sq.AddArc($m, $m, $d, $d, 180, 90); $sq.AddArc($m + $w - $d, $m, $d, $d, 270, 90)
    $sq.AddArc($m + $w - $d, $m + $w - $d, $d, $d, 0, 90); $sq.AddArc($m, $m + $w - $d, $d, $d, 90, 90)
    $sq.CloseFigure()
    $rect = New-Object System.Drawing.RectangleF 0, 0, $s, $s
    $bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, ([System.Drawing.Color]::FromArgb(255, 44, 54, 74)), ([System.Drawing.Color]::FromArgb(255, 16, 20, 30)), 90
    $g.FillPath($bg, $sq)
    $g.TranslateTransform([single]($s / 2), [single]($s / 2)); $g.ScaleTransform(1.12, 1.12); $g.TranslateTransform([single](-$s / 2), [single](-$s / 2))
    # Faint sky ring behind the bird
    $ring = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(40, 79, 179, 169)), ([single]($s * 0.02))
    $g.DrawEllipse($ring, [single]($s * 0.14), [single]($s * 0.14), [single]($s * 0.72), [single]($s * 0.72))

    Draw-Tower $g $s ($size -le 24)
    $g.Dispose()

    $small = New-Object System.Drawing.Bitmap $size, $size
    $g2 = [System.Drawing.Graphics]::FromImage($small)
    $g2.InterpolationMode = 'HighQualityBicubic'
    $g2.DrawImage($big, 0, 0, $size, $size)
    $g2.Dispose(); $big.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $small.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $small.Dispose()
    , $ms.ToArray()
}

$sizes = 16, 24, 32, 48, 64, 128, 256
$frames = $sizes | ForEach-Object { , (New-Frame $_) }
New-Item -ItemType Directory -Force (Split-Path $Out) | Out-Null
$fs = [System.IO.File]::Create($Out); $bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $sz = $sizes[$i]; $b = if ($sz -ge 256) { 0 } else { $sz }
    $bw.Write([byte]$b); $bw.Write([byte]$b); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32); $bw.Write([uint32]$frames[$i].Length); $bw.Write([uint32]$offset)
    $offset += $frames[$i].Length
}
foreach ($f in $frames) { $bw.Write($f) }
$bw.Close()
[System.IO.File]::WriteAllBytes((Join-Path (Split-Path $Out) 'bastion.png'), $frames[-1])
"wrote $Out"
