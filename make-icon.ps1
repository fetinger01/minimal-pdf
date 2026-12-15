# Generates app.ico (a red page with a darker folded corner) with PNG-compressed entries at several sizes,
# and assets\minimal-pdf.png, the same picture at 256 pixels, which package managers show.
Add-Type -AssemblyName System.Drawing
$red  = [System.Drawing.Color]::FromArgb(255, 228, 103, 74)   # the page: #E4674A, the coral of minimalsoftware.org
$deep = [System.Drawing.Color]::FromArgb(255, 180, 71, 45)    # the folded corner: #B4472D
function Snap([double]$v) { return [int][Math]::Round($v, [MidpointRounding]::AwayFromZero) }
function Draw([int]$size) {
  $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
  $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::Half
  $g.Clear([System.Drawing.Color]::Transparent)
  # The page is 20 by 28 on a grid of 32. At every size its width and height are even numbers of pixels and it sits
  # in the middle, so its four sides fall between pixels and stay sharp. Only the fold and the corners are smoothed.
  $s = $size / 32.0
  $h = 2 * (Snap (14 * $s))
  $w = 2 * (Snap ($h * 5 / 14.0))
  [single]$x0 = ($size - $w) / 2
  [single]$y0 = ($size - $h) / 2
  [single]$x1 = $x0 + $w
  [single]$y1 = $y0 + $h
  [single]$r  = 1.5 * $s                 # the radius of the round corners
  [single]$d  = 2 * $r
  [single]$xf = $x1 - (Snap (6.5 * $s))  # where the fold meets the top side
  [single]$yf = $y0 + ($x1 - $xf)        # and the right side
  [single]$xa = $x0 + $r
  [single]$xb = $x1 - $d
  [single]$yb = $y1 - $d
  [single]$yr = $y1 - $r
  [single]$a0 = 0
  [single]$a90 = 90
  [single]$a180 = 180
  $page = New-Object System.Drawing.Drawing2D.GraphicsPath
  $page.AddLine($xa, $y0, $xf, $y0)
  $page.AddLine($xf, $y0, $x1, $yf)
  $page.AddLine($x1, $yf, $x1, $yr)
  $page.AddArc($xb, $yb, $d, $d, $a0, $a90)
  $page.AddArc($x0, $yb, $d, $d, $a90, $a90)
  $page.AddArc($x0, $y0, $d, $d, $a180, $a90)
  $page.CloseFigure()
  $fill = New-Object System.Drawing.SolidBrush $red
  $g.FillPath($fill, $page)
  # The folded corner lies on the page, under the cut.
  [single]$xc = $xf + $r
  [single]$yc = $yf - $d
  $fold = New-Object System.Drawing.Drawing2D.GraphicsPath
  $fold.AddLine($xf, $y0, $x1, $yf)
  $fold.AddLine($x1, $yf, $xc, $yf)
  $fold.AddArc($xf, $yc, $d, $d, $a90, $a90)
  $fold.CloseFigure()
  $shade = New-Object System.Drawing.SolidBrush $deep
  $g.FillPath($shade, $fold)
  $shade.Dispose(); $fill.Dispose(); $fold.Dispose(); $page.Dispose()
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
$big = $pngs[$sizes.Count - 1]
[System.IO.File]::WriteAllBytes((Join-Path $PSScriptRoot "assets\minimal-pdf.png"), [byte[]]$big)
Write-Host ("assets\minimal-pdf.png written: " + $big.Length + " bytes")
