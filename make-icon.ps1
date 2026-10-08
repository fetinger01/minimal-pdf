# Generates app.ico (a plain document glyph) with PNG-compressed entries at several sizes.
Add-Type -AssemblyName System.Drawing
function Draw([int]$size) {
  $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
  $g.Clear([System.Drawing.Color]::Transparent)
  $s = $size / 32.0
  $path = New-Object System.Drawing.Drawing2D.GraphicsPath
  $pts = [System.Drawing.PointF[]]@(
    (New-Object System.Drawing.PointF (7*$s), (3*$s)),
    (New-Object System.Drawing.PointF (19*$s), (3*$s)),
    (New-Object System.Drawing.PointF (25*$s), (9*$s)),
    (New-Object System.Drawing.PointF (25*$s), (29*$s)),
    (New-Object System.Drawing.PointF (7*$s), (29*$s)))
  $path.AddPolygon($pts)
  $fill = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 250, 250, 250))
  $g.FillPath($fill, $path)
  $penW = [Math]::Max(1.0, 1.3*$s)
  $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 60, 60, 60)), $penW
  $pen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
  $g.DrawPath($pen, $path)
  $fold = [System.Drawing.PointF[]]@(
    (New-Object System.Drawing.PointF (19*$s), (3*$s)),
    (New-Object System.Drawing.PointF (19*$s), (9*$s)),
    (New-Object System.Drawing.PointF (25*$s), (9*$s)))
  $g.DrawLines($pen, $fold)
  $lp = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 160, 160, 160)), ([Math]::Max(1.0, 1.5*$s))
  $lp.StartCap = [System.Drawing.Drawing2D.LineCap]::Round; $lp.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
  foreach ($y in 14, 18, 22) { $g.DrawLine($lp, [single](11*$s), [single]($y*$s), [single](21*$s), [single]($y*$s)) }
  $g.Dispose()
  return $bmp
}
$sizes = @(16, 20, 24, 32, 40, 48, 64, 128, 256)
$pngs = New-Object System.Collections.ArrayList
foreach ($sz in $sizes) {
  $b = Draw $sz
  $ms = New-Object System.IO.MemoryStream
  $b.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
  $b.Dispose()
  [void]$pngs.Add($ms.ToArray())
}
$out = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter $out
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
  $sz = $sizes[$i]; $dim = if ($sz -ge 256) { 0 } else { $sz }
  $bw.Write([byte]$dim); $bw.Write([byte]$dim); $bw.Write([byte]0); $bw.Write([byte]0)
  $bw.Write([uint16]1); $bw.Write([uint16]32)
  $bw.Write([uint32]$pngs[$i].Length); $bw.Write([uint32]$offset)
  $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $bw.Write([byte[]]$p) }
$bw.Flush()
[System.IO.File]::WriteAllBytes((Join-Path $PSScriptRoot "app.ico"), $out.ToArray())
Write-Host ("app.ico written: " + $out.Length + " bytes")
