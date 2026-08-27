# Generate app icon (256px PNG + PNG-embedded ICO) using System.Drawing (ASCII-only)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$assets = "$root\src\Whotfisusingmyport.App\Assets"
New-Item -ItemType Directory -Force -Path $assets | Out-Null

Add-Type -AssemblyName System.Drawing

$size = 256
$bmp = New-Object System.Drawing.Bitmap $size, $size
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.Clear([System.Drawing.Color]::FromArgb(30, 42, 56))

# two nodes + connecting arrow (mini topology)
$c1 = New-Object System.Drawing.Point 64, 128
$c2 = New-Object System.Drawing.Point 192, 128
$nodeBrush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(91, 141, 239))
$accentBrush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(126, 200, 111))
$linePen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(200, 200, 210)), 10
$g.DrawLine($linePen, $c1.X + 40, $c1.Y, $c2.X - 40, $c2.Y)

# arrowhead at c2
$arrowPen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(200, 200, 210)), 10
$g.DrawLine($arrowPen, $c2.X - 40, $c2.Y, $c2.X - 70, $c2.Y - 26)
$g.DrawLine($arrowPen, $c2.X - 40, $c2.Y, $c2.X - 70, $c2.Y + 26)

# node circles with border
$borderPen = New-Object System.Drawing.Pen ([System.Drawing.Color]::White), 6
$g.FillEllipse($nodeBrush, 24, 88, 80, 80)
$g.DrawEllipse($borderPen, 24, 88, 80, 80)
$g.FillEllipse($accentBrush, 152, 88, 80, 80)
$g.DrawEllipse($borderPen, 152, 88, 80, 80)

# port label on right node
$font = New-Object System.Drawing.Font "Consolas", 18, ([System.Drawing.FontStyle]::Bold)
$textBrush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::White)
$sf = New-Object System.Drawing.StringFormat
$sf.Alignment = [System.Drawing.StringAlignment]::Center
$sf.LineAlignment = [System.Drawing.StringAlignment]::Center
$g.DrawString(":8080", $font, $textBrush, (New-Object System.Drawing.RectangleF 136, 176, 112, 40), $sf)

$g.Dispose()

$pngPath = "$assets\app.png"
$bmp.Save($pngPath, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()

# PNG-embedded ICO (single 256x256 frame, Windows Vista+ style)
$png = [System.IO.File]::ReadAllBytes($pngPath)
$ms = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter($ms)
$bw.Write([uint16]0)    # reserved
$bw.Write([uint16]1)    # type: icon
$bw.Write([uint16]1)    # count
$bw.Write([byte]0)      # width 0 = 256
$bw.Write([byte]0)      # height 0 = 256
$bw.Write([byte]0)      # colors
$bw.Write([byte]0)      # reserved
$bw.Write([uint16]1)    # planes
$bw.Write([uint16]32)   # bit count
$bw.Write([uint32]$png.Length)
$bw.Write([uint32]22)   # offset
$bw.Write($png)
$bw.Flush()
[System.IO.File]::WriteAllBytes("$assets\app.ico", $ms.ToArray())
$bw.Dispose(); $ms.Dispose()

Write-Host "icons: $assets\app.png ($((Get-Item $pngPath).Length) B)  app.ico ($((Get-Item "$assets\app.ico").Length) B)"
