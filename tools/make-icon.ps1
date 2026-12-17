# Draws the app icon in the Malthen family style: a brand-colour squircle with a soft top-left light,
# one large cream symbol filling the tile, one coloured detail. Here: a sesame seed with a keyhole (open sesame), on teal.
# Each size is drawn at 4x and downsampled. Run once; the output is committed.
param([string]$Out = "$PSScriptRoot\..\src\Sesame\Assets\sesame.ico")

Add-Type -AssemblyName System.Drawing

function C($a, $r, $g, $b) { [System.Drawing.Color]::FromArgb($a, $r, $g, $b) }
function P([double]$x, [double]$y, [double]$s) { New-Object System.Drawing.PointF ([single]($x * $s)), ([single]($y * $s)) }

function Squircle([single]$m, [single]$w, [single]$d) {
    # The family's plate, as on Kestrel, Dusk and Lupa: a superellipse |x|^p + |y|^p = 1 (p = 3.4), not a rounded square.
    $sq = New-Object System.Drawing.Drawing2D.GraphicsPath
    $r = $w / 2; $c = $m + $r; $p = 3.4; $n = 240
    $pts = for ($i = 0; $i -lt $n; $i++) {
        $a = 2 * [Math]::PI * $i / $n; $co = [Math]::Cos($a); $si = [Math]::Sin($a)
        New-Object System.Drawing.PointF ([single]($c + $r * [Math]::Sign($co) * [Math]::Pow([Math]::Abs($co), 2 / $p))), ([single]($c + $r * [Math]::Sign($si) * [Math]::Pow([Math]::Abs($si), 2 / $p)))
    }
    $sq.AddPolygon([System.Drawing.PointF[]]$pts); $sq
}

function Seed([double]$s, [double]$dy) {
    # A sesame seed: a narrow oval, pointed at the top, round at the bottom. Coordinates in 0..1.
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $p.AddBezier((P 0.5 (0.10+$dy) $s), (P 0.60 (0.20+$dy) $s), (P 0.75 (0.40+$dy) $s), (P 0.75 (0.60+$dy) $s))
    $p.AddBezier((P 0.75 (0.60+$dy) $s), (P 0.75 (0.80+$dy) $s), (P 0.64 (0.90+$dy) $s), (P 0.5 (0.90+$dy) $s))
    $p.AddBezier((P 0.5 (0.90+$dy) $s), (P 0.36 (0.90+$dy) $s), (P 0.25 (0.80+$dy) $s), (P 0.25 (0.60+$dy) $s))
    $p.AddBezier((P 0.25 (0.60+$dy) $s), (P 0.25 (0.40+$dy) $s), (P 0.40 (0.20+$dy) $s), (P 0.5 (0.10+$dy) $s))
    $p.CloseFigure()
    # Seeds are drawn leaning, which also tells them apart from a drop.
    $m = New-Object System.Drawing.Drawing2D.Matrix
    $m.RotateAt(-18, (P 0.5 0.52 $s)); $p.Transform($m); $p
}

function New-Frame([int]$size) {
    $s = $size * 4
    $big = New-Object System.Drawing.Bitmap $s, $s
    $g = [System.Drawing.Graphics]::FromImage($big)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)
    $tiny = $size -le 24

    $m = [single]($s * 0.045); $w = [single]($s - 2 * $m)
    $sq = Squircle $m $w ([single]($s * 0.45))
    $rect = New-Object System.Drawing.RectangleF 0, 0, $s, $s
    $bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, (C 255 72 178 166), (C 255 18 92 86), 60
    $g.FillPath($bg, $sq)
    # Soft light from the top left, clipped to the tile
    $g.SetClip($sq)
    $glow = New-Object System.Drawing.Drawing2D.GraphicsPath
    $glow.AddEllipse([single](-0.35 * $s), [single](-0.45 * $s), [single](1.1 * $s), [single](1.0 * $s))
    $gb = New-Object System.Drawing.Drawing2D.PathGradientBrush $glow
    $gb.CenterPoint = (P 0.12 0.05 $s); $gb.CenterColor = (C 70 255 255 255); $gb.SurroundColors = @((C 0 255 255 255))
    $g.FillPath($gb, $glow)
    $g.ResetClip()

    # The symbol sits inside the plate's margin: scaled about the centre so the seed's tip clears the edge.
    $g.TranslateTransform([single]($s / 2), [single]($s / 2)); $g.ScaleTransform([single]0.86, [single]0.86); $g.TranslateTransform([single](-$s / 2), [single](-$s / 2))
    # Soft shadow, then the keep in cream
    if (-not $tiny) {
        $sh = Seed $s 0.025
        $g.FillPath((New-Object System.Drawing.SolidBrush (C 60 6 40 36)), $sh)
    }
    $keep = Seed $s 0
    $cream = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, (C 255 255 251 244), (C 255 238 228 210), 90
    $g.FillPath($cream, $keep)

    # The keyhole: the one coloured detail
    $hole = New-Object System.Drawing.SolidBrush (C 255 22 104 97)
    $r = if ($tiny) { 0.085 } else { 0.07 }
    $g.FillEllipse($hole, [single]((0.5 - $r) * $s), [single]((0.56 - $r) * $s), [single](2 * $r * $s), [single](2 * $r * $s))
    $k = New-Object System.Drawing.Drawing2D.GraphicsPath
    $kw = if ($tiny) { 0.045 } else { 0.035 }
    $k.AddPolygon(@((P (0.5 - $kw) 0.575 $s), (P (0.5 + $kw) 0.575 $s), (P (0.5 + $kw + 0.02) 0.74 $s), (P (0.5 - $kw - 0.02) 0.74 $s)))
    $g.FillPath($hole, $k)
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

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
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
[System.IO.File]::WriteAllBytes((Join-Path (Split-Path $Out) 'sesame.png'), $frames[-1])
"wrote $Out"
