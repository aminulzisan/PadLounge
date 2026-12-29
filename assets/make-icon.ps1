# Draws padlounge.ico and logo.png, a gamepad on dark graphite. Run it again only to change the icon.
Add-Type -AssemblyName System.Drawing
$out = New-Object IO.MemoryStream
$images = foreach ($size in 16, 20, 24, 32, 40, 48, 64, 128, 256) {
    $b = New-Object Drawing.Bitmap $size, $size
    $g = [Drawing.Graphics]::FromImage($b)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'
    $g.ScaleTransform($size / 256, $size / 256)
    $small = $size -le 24

    $p = New-Object Drawing.Drawing2D.GraphicsPath
    $r = 116
    $p.AddArc(4, 4, $r, $r, 180, 90); $p.AddArc(252 - $r, 4, $r, $r, 270, 90); $p.AddArc(252 - $r, 252 - $r, $r, $r, 0, 90); $p.AddArc(4, 252 - $r, $r, $r, 90, 90); $p.CloseFigure()
    $dark = [Drawing.Color]::FromArgb(255, 24, 26, 31)
    $back = New-Object Drawing.Drawing2D.LinearGradientBrush (New-Object Drawing.Point 0, 0), (New-Object Drawing.Point 0, 256), ([Drawing.Color]::FromArgb(255, 50, 54, 63)), $dark
    $g.FillPath($back, $p)

    # The same outline as the drawing in PadSetupScreen.cs, a little taller so it fills the square.
    $body = New-Object Drawing.Drawing2D.GraphicsPath
    $body.AddBezier(150, 92, 205, 82, 435, 82, 490, 92); $body.AddBezier(490, 92, 560, 102, 592, 175, 612, 292); $body.AddBezier(612, 292, 622, 352, 590, 388, 548, 374)
    $body.AddBezier(548, 374, 505, 360, 482, 302, 440, 290); $body.AddLine(440, 290, 200, 290); $body.AddBezier(200, 290, 158, 302, 135, 360, 92, 374)
    $body.AddBezier(92, 374, 50, 388, 18, 352, 28, 292); $body.AddBezier(28, 292, 48, 175, 80, 102, 150, 92); $body.CloseFigure()
    $wide = if ($small) { 226 } else { 200 }
    $fit = New-Object Drawing.Drawing2D.Matrix
    $fit.Translate(128, 131); $fit.Scale($wide / 584, $wide / 584 * 1.18); $fit.Translate(-320, -232)
    $body.Transform($fit)
    $g.FillPath([Drawing.Brushes]::White, $body)

    # Details are cut out in the background colour. The smallest sizes only have room for a bolder pair.
    $cut = New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(255, 36, 39, 46))
    $y = 114
    if ($small) {
        $g.FillRectangle($cut, 52, $y - 9, 54, 20); $g.FillRectangle($cut, 69, $y - 26, 20, 54)
        $g.FillEllipse($cut, 158, $y - 20, 40, 40)
    }
    else {
        $g.FillRectangle($cut, 62, $y - 6.5, 43, 13); $g.FillRectangle($cut, 77, $y - 21.5, 13, 43)
        foreach ($at in @(0, -16), @(16, 0), @(0, 16), @(-16, 0)) { $g.FillEllipse($cut, 172 + $at[0] - 7.5, $y + $at[1] - 7.5, 15, 15) }
    }
    $g.Dispose()

    $m = New-Object IO.MemoryStream
    if ($size -eq 256) { $b.Save($m, [Drawing.Imaging.ImageFormat]::Png); [IO.File]::WriteAllBytes("$PSScriptRoot\logo.png", $m.ToArray()) }
    else {
        # Small sizes are stored as plain bitmaps, which every part of Windows can read.
        $w = New-Object IO.BinaryWriter $m
        $mask = [int]([Math]::Ceiling($size / 32) * 4 * $size)
        $w.Write(40); $w.Write($size); $w.Write($size * 2); $w.Write([int16]1); $w.Write([int16]32); $w.Write(0); $w.Write($size * $size * 4 + $mask); 1..4 | ForEach-Object { $w.Write(0) }
        for ($y = $size - 1; $y -ge 0; $y--) { for ($x = 0; $x -lt $size; $x++) { $w.Write($b.GetPixel($x, $y).ToArgb()) } }
        $w.Write((New-Object byte[] $mask))
        $w.Flush()
    }
    $b.Dispose()
    [pscustomobject]@{ Size = $size; Bytes = $m.ToArray() }
}
$w = New-Object IO.BinaryWriter $out
$w.Write([int16]0); $w.Write([int16]1); $w.Write([int16]$images.Count)
$at = 6 + 16 * $images.Count
foreach ($i in $images) {
    $w.Write([byte]($i.Size % 256)); $w.Write([byte]($i.Size % 256)); $w.Write([int16]0); $w.Write([int16]1); $w.Write([int16]32); $w.Write($i.Bytes.Length); $w.Write($at)
    $at += $i.Bytes.Length
}
foreach ($i in $images) { $w.Write($i.Bytes) }
$w.Flush()
[IO.File]::WriteAllBytes("$PSScriptRoot\padlounge.ico", $out.ToArray())
