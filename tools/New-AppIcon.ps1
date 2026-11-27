# Generates src/StepsRecorder.Presentation/Assets/StepsRecorder.ico (original artwork for this project).
# Design: a light window frame with three "step" lines and a red record dot. Run with PowerShell 7 on Windows.
param([string]$Output = (Join-Path $PSScriptRoot '..\src\StepsRecorder.Presentation\Assets\StepsRecorder.ico'))

Add-Type -AssemblyName System.Drawing
$sizes = 16, 24, 32, 48, 256
$pngs = @()
foreach ($s in $sizes) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)
    $f = $s / 16.0
    # Window frame
    $frame = New-Object System.Drawing.RectangleF (1 * $f), (2 * $f), (13 * $f), (11 * $f)
    $g.FillRectangle((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 250, 250, 250))), $frame)
    $g.FillRectangle((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 43, 87, 151))), (1 * $f), (2 * $f), (13 * $f), (2.2 * $f))
    $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 26, 58, 107)), ([Math]::Max(1, 0.8 * $f))
    $g.DrawRectangle($pen, $frame.X, $frame.Y, $frame.Width, $frame.Height)
    # Step lines
    $line = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 120, 120, 120))
    foreach ($i in 0..2) { $g.FillRectangle($line, (3 * $f), ((5.6 + 2.2 * $i) * $f), ((6 - $i) * $f), ([Math]::Max(1, 1.1 * $f))) }
    # Record dot
    $dot = New-Object System.Drawing.RectangleF (8.6 * $f), (8.6 * $f), (6.8 * $f), (6.8 * $f)
    $g.FillEllipse((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 224, 16, 16))), $dot)
    $g.DrawEllipse((New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 138, 0, 0)), ([Math]::Max(1, 0.7 * $f))), $dot)
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    $pngs += , $ms.ToArray()
}

$out = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter $out
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $len = $pngs[$i].Length
    $w.Write([byte]($(if ($s -ge 256) { 0 } else { $s }))); $w.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
    $w.Write([byte]0); $w.Write([byte]0); $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$len); $w.Write([uint32]$offset)
    $offset += $len
}
foreach ($p in $pngs) { $w.Write($p) }
$w.Flush()
New-Item -ItemType Directory -Force (Split-Path $Output) | Out-Null
[System.IO.File]::WriteAllBytes($Output, $out.ToArray())
"Wrote $Output"
