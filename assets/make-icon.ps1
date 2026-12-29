# Draws app.ico: a replay arrow around a red record dot.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

function New-Picture([int]$n) {
    $bitmap = New-Object Drawing.Bitmap $n, $n
    $g = [Drawing.Graphics]::FromImage($bitmap)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.ScaleTransform($n / 256, $n / 256)

    $tile = New-Object Drawing.Drawing2D.GraphicsPath
    foreach ($corner in @(8, 8, 180), @(136, 8, 270), @(136, 136, 0), @(8, 136, 90)) { $tile.AddArc($corner[0], $corner[1], 112, 112, $corner[2], 90) }
    $tile.CloseFigure()
    $back = New-Object Drawing.Drawing2D.LinearGradientBrush (New-Object Drawing.Point 0, 0), (New-Object Drawing.Point 0, 256), ([Drawing.Color]::FromArgb(52, 58, 72)), ([Drawing.Color]::FromArgb(22, 25, 33))
    $g.FillPath($back, $tile)

    # Small sizes need a thicker line to stay readable.
    $width = if ($n -le 24) { 26 } else { 20 }
    $pen = New-Object Drawing.Pen ([Drawing.Color]::White), $width
    $g.DrawArc($pen, 54, 54, 148, 148, 270, 290)
    $points = [Drawing.PointF[]]@((New-Object Drawing.PointF 132, 20), (New-Object Drawing.PointF 132, 88), (New-Object Drawing.PointF 82, 54))
    $g.FillPolygon([Drawing.Brushes]::White, $points)
    $g.FillEllipse((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(229, 57, 53))), 90, 90, 76, 76)
    $g.Dispose()
    $bitmap
}

# Uncompressed pictures for the small sizes, because some programs cannot read PNG in those.
function Get-Bytes($bitmap) {
    $out = New-Object IO.MemoryStream
    $n = $bitmap.Width
    if ($n -eq 256) { $bitmap.Save($out, [Drawing.Imaging.ImageFormat]::Png); return , $out.ToArray() }
    $w = New-Object IO.BinaryWriter $out
    $maskRow = [int][Math]::Ceiling($n / 32) * 4
    $w.Write([int]40); $w.Write([int]$n); $w.Write([int]($n * 2)); $w.Write([int16]1); $w.Write([int16]32)
    $w.Write([int]0); $w.Write([int]($n * $n * 4 + $maskRow * $n)); $w.Write((New-Object byte[] 16))
    for ($y = $n - 1; $y -ge 0; $y--) { for ($x = 0; $x -lt $n; $x++) { $w.Write([int]$bitmap.GetPixel($x, $y).ToArgb()) } }
    $w.Write((New-Object byte[] ($maskRow * $n)))
    , $out.ToArray()
}

$sizes = 16, 20, 24, 32, 48, 64, 256
$images = @{}
foreach ($n in $sizes) { $images[$n] = Get-Bytes (New-Picture $n) }
$file = New-Object IO.MemoryStream
$w = New-Object IO.BinaryWriter $file
$w.Write([int16]0); $w.Write([int16]1); $w.Write([int16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
foreach ($n in $sizes) {
    $w.Write([byte]($n % 256)); $w.Write([byte]($n % 256)); $w.Write([int16]0); $w.Write([int16]1); $w.Write([int16]32)
    $w.Write([int]$images[$n].Length); $w.Write([int]$offset)
    $offset += $images[$n].Length
}
foreach ($n in $sizes) { $w.Write([byte[]]$images[$n]) }
[IO.File]::WriteAllBytes("$PSScriptRoot\app.ico", $file.ToArray())
