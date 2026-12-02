# 生成应用图标：Assets\app-icon.png (1024x1024) 与多尺寸 Assets\app.ico
Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$assets = Join-Path $root 'Assets'
New-Item -ItemType Directory -Force $assets | Out-Null

function New-RoundRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function Draw-Icon([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)
    $s = $size / 1024.0

    # 背景：圆角方块 + 主题紫渐变
    $bg = New-RoundRect (32 * $s) (32 * $s) (960 * $s) (960 * $s) (224 * $s)
    $rect = New-Object System.Drawing.RectangleF 0, 0, $size, $size
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, ([System.Drawing.Color]::FromArgb(255, 0x62, 0x63, 0xCC)), ([System.Drawing.Color]::FromArgb(255, 0x38, 0x39, 0x96)), 55
    $g.FillPath($grad, $bg)

    # 三行待办：圆圈 + 横条
    $rows = @(300, 512, 724)
    for ($i = 0; $i -lt 3; $i++) {
        $cy = $rows[$i] * $s
        $cx = 310 * $s
        $r = 64 * $s
        $alpha = if ($i -eq 0) { 255 } else { 170 }
        $white = [System.Drawing.Color]::FromArgb($alpha, 255, 255, 255)

        if ($i -eq 0) {
            $fill = New-Object System.Drawing.SolidBrush $white
            $g.FillEllipse($fill, $cx - $r, $cy - $r, 2 * $r, 2 * $r)
            $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 0x46, 0x47, 0xAE)), (26 * $s)
            $pen.StartCap = 'Round'; $pen.EndCap = 'Round'; $pen.LineJoin = 'Round'
            $pts = [System.Drawing.PointF[]]@(
                (New-Object System.Drawing.PointF ($cx - 30 * $s), $cy),
                (New-Object System.Drawing.PointF ($cx - 6 * $s), ($cy + 26 * $s)),
                (New-Object System.Drawing.PointF ($cx + 34 * $s), ($cy - 24 * $s)))
            $g.DrawLines($pen, $pts)
        } else {
            $pen = New-Object System.Drawing.Pen $white, (26 * $s)
            $g.DrawEllipse($pen, $cx - $r + 13 * $s, $cy - $r + 13 * $s, 2 * $r - 26 * $s, 2 * $r - 26 * $s)
        }

        $barLen = if ($i -eq 0) { 400 } elseif ($i -eq 1) { 340 } else { 250 }
        $bar = New-RoundRect (430 * $s) ($cy - 34 * $s) ($barLen * $s) (68 * $s) (34 * $s)
        $barBrush = New-Object System.Drawing.SolidBrush $white
        $g.FillPath($barBrush, $bar)
    }

    $g.Dispose()
    return $bmp
}

# 1024 PNG
$big = Draw-Icon 1024
$big.Save((Join-Path $assets 'app-icon.png'), [System.Drawing.Imaging.ImageFormat]::Png)

# 多尺寸 ICO（PNG 压缩格式）
$sizes = 16, 24, 32, 48, 64, 128, 256
$pngs = foreach ($sz in $sizes) {
    $src = Draw-Icon 1024
    $bmp = New-Object System.Drawing.Bitmap $sz, $sz
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.InterpolationMode = 'HighQualityBicubic'; $g.PixelOffsetMode = 'HighQuality'; $g.SmoothingMode = 'HighQuality'
    $g.DrawImage($src, 0, 0, $sz, $sz)
    $g.Dispose(); $src.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    ,@($sz, $ms.ToArray())
}

$out = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter $out
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$pngs.Count)
$offset = 6 + 16 * $pngs.Count
foreach ($p in $pngs) {
    $sz = $p[0]; $data = $p[1]
    $dim = if ($sz -ge 256) { 0 } else { $sz }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$data.Length); $w.Write([uint32]$offset)
    $offset += $data.Length
}
foreach ($p in $pngs) { $w.Write($p[1]) }
[System.IO.File]::WriteAllBytes((Join-Path $assets 'app.ico'), $out.ToArray())
"done"
