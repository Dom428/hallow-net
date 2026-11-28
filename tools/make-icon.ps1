# Draws src\hallow.ico (the app / tray icon): a lime pulse line over three signal bars on the Hallow dark tile. Run once; the .ico is committed.
Add-Type -AssemblyName System.Drawing
$sizes = 16, 20, 24, 32, 40, 48, 64, 256
$pngs = foreach ($s in $sizes) {
    $b = New-Object Drawing.Bitmap $s, $s
    $g = [Drawing.Graphics]::FromImage($b); $g.SmoothingMode = 'AntiAlias'; $g.Clear([Drawing.Color]::Transparent)
    $r = [single]($s * 0.22); $p = New-Object Drawing.Drawing2D.GraphicsPath
    $w = [single]($s - 1)
    $p.AddArc(0, 0, 2 * $r, 2 * $r, 180, 90); $p.AddArc($w - 2 * $r, 0, 2 * $r, 2 * $r, 270, 90); $p.AddArc($w - 2 * $r, $w - 2 * $r, 2 * $r, 2 * $r, 0, 90); $p.AddArc(0, $w - 2 * $r, 2 * $r, 2 * $r, 90, 90); $p.CloseFigure()
    $g.FillPath((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(0x21, 0x1B, 0x2A))), $p)
    $lime = [Drawing.Color]::FromArgb(0xA3, 0xE0, 0x48)
    $dim = [Drawing.Color]::FromArgb(0x66, 0xA3, 0xE0, 0x48)
    # three bars (dim), a pulse line across them (bright)
    $bw = [single]($s * 0.14)
    foreach ($i in 0..2) {
        $h = [single]($s * (0.22 + 0.17 * $i)); $x = [single]($s * (0.2 + 0.22 * $i)); $y = [single]($s * 0.8 - $h)
        $g.FillRectangle((New-Object Drawing.SolidBrush $dim), $x, $y, $bw, $h)
    }
    $pw = [single][Math]::Max(1.5, $s * 0.085)
    $pen = New-Object Drawing.Pen $lime, $pw; $pen.StartCap = 'Round'; $pen.EndCap = 'Round'; $pen.LineJoin = 'Round'
    $pts = @(
        (New-Object Drawing.PointF ([single]($s * 0.14)), ([single]($s * 0.55))),
        (New-Object Drawing.PointF ([single]($s * 0.36)), ([single]($s * 0.55))),
        (New-Object Drawing.PointF ([single]($s * 0.46)), ([single]($s * 0.26))),
        (New-Object Drawing.PointF ([single]($s * 0.58)), ([single]($s * 0.74))),
        (New-Object Drawing.PointF ([single]($s * 0.68)), ([single]($s * 0.48))),
        (New-Object Drawing.PointF ([single]($s * 0.86)), ([single]($s * 0.48))))
    $g.DrawLines($pen, [Drawing.PointF[]]$pts)
    $g.Dispose(); $ms = New-Object IO.MemoryStream; $b.Save($ms, [Drawing.Imaging.ImageFormat]::Png); $b.Dispose(); , $ms.ToArray()
}
$out = New-Object IO.MemoryStream; $bw2 = New-Object IO.BinaryWriter $out
$bw2.Write([uint16]0); $bw2.Write([uint16]1); $bw2.Write([uint16]$sizes.Count)
$off = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $bw2.Write([byte]($s % 256)); $bw2.Write([byte]($s % 256)); $bw2.Write([byte]0); $bw2.Write([byte]0)
    $bw2.Write([uint16]1); $bw2.Write([uint16]32); $bw2.Write([uint32]$pngs[$i].Length); $bw2.Write([uint32]$off); $off += $pngs[$i].Length
}
foreach ($p in $pngs) { $bw2.Write($p) }
[IO.File]::WriteAllBytes((Join-Path $PSScriptRoot '..\src\hallow.ico'), $out.ToArray())
"Wrote src\hallow.ico"
