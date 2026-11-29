<#
  make-icon.ps1 - draws the NetCoffee icon (coffee cup with wifi steam on a rounded dark tile) and
  writes a multi-size app.ico (16, 20, 24, 32, 40, 48, 64, 128, 256 px) so it stays crisp everywhere:
  tray, title bar, taskbar, Desktop shortcut, Explorer tiles.

  Run:  powershell -NoProfile -ExecutionPolicy Bypass -File .\make-icon.ps1 [-PreviewDir <folder>]
  -PreviewDir also writes PNG previews of a few sizes there.
#>
param([string]$PreviewDir)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$App = Split-Path -Parent $MyInvocation.MyCommand.Path
$out = Join-Path $App 'app.ico'

function Draw-Icon([int]$s) {
    # Design is laid out on a 256-unit canvas and scaled to $s.
    $bmp = New-Object System.Drawing.Bitmap $s, $s, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.Clear([System.Drawing.Color]::Transparent)
    $k = $s / 256.0
    $g.ScaleTransform($k, $k)
    $small = $s -le 24

    # tile
    $tile = New-Object System.Drawing.Drawing2D.GraphicsPath
    $r = 58; $x0 = 10; $y0 = 10; $x1 = 246; $y1 = 246
    $tile.AddArc($x0, $y0, $r, $r, 180, 90); $tile.AddArc($x1 - $r, $y0, $r, $r, 270, 90)
    $tile.AddArc($x1 - $r, $y1 - $r, $r, $r, 0, 90); $tile.AddArc($x0, $y1 - $r, $r, $r, 90, 90); $tile.CloseFigure()
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.Point 0, 10), (New-Object System.Drawing.Point 0, 246),
        ([System.Drawing.Color]::FromArgb(48, 58, 72)), ([System.Drawing.Color]::FromArgb(17, 21, 26))
    $g.FillPath($grad, $tile)
    if (-not $small) { $g.DrawPath((New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(90, 105, 125)), 3), $tile) }

    $cream  = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(245, 234, 216))
    $creamD = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(214, 198, 174))
    $coffee = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(94, 56, 34))
    $shadow = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(70, 0, 0, 0))

    # saucer
    if (-not $small) {
        $g.FillEllipse($shadow, 50, 196, 140, 26)
        $g.FillEllipse($cream, 52, 192, 136, 24)
        $g.FillEllipse($creamD, 86, 196, 68, 12)
    }

    # cup body (slightly tapered)
    $cup = New-Object System.Drawing.Drawing2D.GraphicsPath
    $cup.AddLine(66, 112, 174, 112)
    $cup.AddLine(174, 112, 166, 178)
    $cup.AddArc(132, 164, 34, 34, 0, 90)
    $cup.AddLine(148, 198, 92, 198)
    $cup.AddArc(74, 164, 34, 34, 90, 90)
    $cup.AddLine(74, 178, 66, 112)
    $cup.CloseFigure()
    $g.FillPath($cream, $cup)
    # handle
    $hp = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(245, 234, 216)), 16
    $g.DrawArc($hp, 158, 120, 50, 50, 280, 160)
    # rim + coffee
    $g.FillEllipse($creamD, 64, 100, 112, 24)
    $g.FillEllipse($coffee, 74, 104, 92, 16)

    # steam as wifi arcs
    $sw = if ($small) { 22 } else { 16 }
    $sp = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(79, 163, 255)), $sw
    $sp.StartCap = 'Round'; $sp.EndCap = 'Round'
    $g.DrawArc($sp, 60, 26, 120, 120, 225, 90)
    $g.DrawArc($sp, 88, 54, 64, 64, 225, 90)
    $g.FillEllipse((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(79, 163, 255))), 110, 80, 20, 20)

    # status dot (bottom-right), like the live card
    if (-not $small) {
        $g.FillEllipse((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(17, 21, 26))), 176, 176, 56, 56)
        $g.FillEllipse((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(61, 220, 132))), 184, 184, 40, 40)
    }
    $g.Dispose()
    return $bmp
}

function Get-BmpEntry([System.Drawing.Bitmap]$bmp) {
    # 32bpp BI_RGB DIB (bottom-up BGRA) + empty AND mask, as ICO expects
    $w = $bmp.Width; $h = $bmp.Height
    $ms = New-Object System.IO.MemoryStream
    $bw = New-Object System.IO.BinaryWriter $ms
    $maskStride = [int][Math]::Ceiling($w / 32.0) * 4
    $bw.Write([int32]40); $bw.Write([int32]$w); $bw.Write([int32]($h * 2)); $bw.Write([int16]1); $bw.Write([int16]32)
    $bw.Write([int32]0); $bw.Write([int32]($w * $h * 4 + $maskStride * $h)); $bw.Write([int32]0); $bw.Write([int32]0); $bw.Write([int32]0); $bw.Write([int32]0)
    $rect = New-Object System.Drawing.Rectangle 0, 0, $w, $h
    $data = $bmp.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $row = New-Object byte[] ($w * 4)
    for ($y = $h - 1; $y -ge 0; $y--) {
        [System.Runtime.InteropServices.Marshal]::Copy([IntPtr]($data.Scan0.ToInt64() + $y * $data.Stride), $row, 0, $w * 4)
        $bw.Write($row)
    }
    $bmp.UnlockBits($data)
    $bw.Write((New-Object byte[] ($maskStride * $h)))
    $bw.Flush()
    return ,$ms.ToArray()
}

function Get-PngEntry([System.Drawing.Bitmap]$bmp) {
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    return ,$ms.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$entries = foreach ($s in $sizes) {
    $bmp = Draw-Icon $s
    if ($PreviewDir -and $s -in 16, 32, 48, 256) {
        New-Item -ItemType Directory -Force $PreviewDir | Out-Null
        $bmp.Save((Join-Path $PreviewDir "netcoffee-$s.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    }
    # Explorer shows a blank icon for ICOs with PNG frames below 256 px, so only the 256 px frame is PNG
    $bytes = if ($s -lt 256) { Get-BmpEntry $bmp } else { Get-PngEntry $bmp }
    $bmp.Dispose()
    @{ Size = $s; Bytes = $bytes }
}

$fs = [System.IO.File]::Create($out)
$w = New-Object System.IO.BinaryWriter $fs
$w.Write([int16]0); $w.Write([int16]1); $w.Write([int16]$entries.Count)
$offset = 6 + 16 * $entries.Count
foreach ($e in $entries) {
    $dim = if ($e.Size -ge 256) { 0 } else { $e.Size }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([int16]1); $w.Write([int16]32); $w.Write([int32]$e.Bytes.Length); $w.Write([int32]$offset)
    $offset += $e.Bytes.Length
}
foreach ($e in $entries) { $w.Write($e.Bytes) }
$w.Flush(); $fs.Close()
Write-Host "Wrote $out ($((Get-Item $out).Length) bytes, $($entries.Count) sizes)"
