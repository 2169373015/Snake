$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$outDir   = 'C:\Tanchi-2.3.26'
$icoPath  = Join-Path $outDir 'snake.ico'
$prevPath = 'C:\Users\lanxx\Doubao\chats\2026-11-28\new-chat\贪吃蛇\icon-preview.png'

function New-RoundedRectPath([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function New-IconBitmap([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode     = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode   = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)
    $s = $size / 256.0
    $g.ScaleTransform($s, $s)

    # 背景圆角方块
    $bg = New-RoundedRectPath 8 8 240 240 36
    $bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.PointF(0, 0)),
        (New-Object System.Drawing.PointF(256, 256)),
        [System.Drawing.Color]::FromArgb(255, 26, 40, 68),
        [System.Drawing.Color]::FromArgb(255, 7, 10, 18))
    $g.FillPath($bgBrush, $bg)

    # 背景网格点
    $dot = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(26, 90, 150, 220))
    for ($y = 34; $y -lt 240; $y += 28) {
        for ($x = 34; $x -lt 240; $x += 28) {
            $g.FillRectangle($dot, $x, $y, 2, 2)
        }
    }

    # 内发光描边
    $bgPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(120, 90, 235, 180), 3)
    $g.DrawPath($bgPen, $bg)

    # 蛇身 S 曲线
    $pts = [System.Drawing.PointF[]]@(
        (New-Object System.Drawing.PointF(70, 190)),
        (New-Object System.Drawing.PointF(96, 138)),
        (New-Object System.Drawing.PointF(156, 158)),
        (New-Object System.Drawing.PointF(186, 108)),
        (New-Object System.Drawing.PointF(148, 74))
    )
    $sp = New-Object System.Drawing.Drawing2D.GraphicsPath
    $sp.AddCurve($pts, 0.55)

    # 外发光
    $glowPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(45, 110, 245, 165), 46)
    $glowPen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
    $glowPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $glowPen.EndCap   = [System.Drawing.Drawing2D.LineCap]::Round
    $g.DrawPath($glowPen, $sp)

    # 主体渐变
    $snakeBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.PointF(70, 190)),
        (New-Object System.Drawing.PointF(148, 74)),
        [System.Drawing.Color]::FromArgb(255, 22, 120, 92),
        [System.Drawing.Color]::FromArgb(255, 128, 250, 160))
    $blend = New-Object System.Drawing.Drawing2D.ColorBlend
    $blend.Colors = [System.Drawing.Color[]]@(
        [System.Drawing.Color]::FromArgb(255, 20, 112, 92),
        [System.Drawing.Color]::FromArgb(255, 52, 205, 124),
        [System.Drawing.Color]::FromArgb(255, 132, 252, 165))
    $blend.Positions = [single[]]@(0.0, 0.6, 1.0)
    $snakeBrush.InterpolationColors = $blend

    $bodyPen = New-Object System.Drawing.Pen($snakeBrush, 34)
    $bodyPen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
    $bodyPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $bodyPen.EndCap   = [System.Drawing.Drawing2D.LineCap]::Round
    $g.DrawPath($bodyPen, $sp)

    # 蛇身高光
    $hiPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(60, 255, 255, 255), 10)
    $hiPen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
    $hiPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $hiPen.EndCap   = [System.Drawing.Drawing2D.LineCap]::Round
    $g.DrawPath($hiPen, $sp)

    # 蛇头
    $head = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 150, 255, 180))
    $g.FillEllipse($head, 148 - 25, 74 - 25, 50, 50)
    $eyeW = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 245, 252, 255))
    $g.FillEllipse($eyeW, 148 - 17, 74 - 16, 15, 15)
    $g.FillEllipse($eyeW, 148 + 2, 74 - 16, 15, 15)
    $eyeP = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 16, 26, 40))
    $g.FillEllipse($eyeP, 148 - 11, 74 - 12, 8, 8)
    $g.FillEllipse($eyeP, 148 + 8, 74 - 12, 8, 8)

    # 果实
    $appleBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.PointF(206, 172)),
        (New-Object System.Drawing.PointF(206, 214)),
        [System.Drawing.Color]::FromArgb(255, 255, 200, 120),
        [System.Drawing.Color]::FromArgb(255, 226, 78, 54))
    $g.FillEllipse($appleBrush, 206 - 21, 192 - 21, 42, 42)
    $hl = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(150, 255, 250, 230))
    $g.FillEllipse($hl, 206 - 13, 192 - 15, 12, 12)

    $g.Dispose()
    return $bmp
}

# 预览图
$b256 = New-IconBitmap 256
$b256.Save($prevPath, [System.Drawing.Imaging.ImageFormat]::Png)

# 打包 ICO（多尺寸 PNG 压缩条目）
$sizes = @(256, 64, 48, 32, 16)
$datas = @()
foreach ($sz in $sizes) {
    $b = New-IconBitmap $sz
    $ms = New-Object System.IO.MemoryStream
    $b.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $datas += ,$ms.ToArray()
    $ms.Dispose()
    $b.Dispose()
}

$fs = [System.IO.File]::Create($icoPath)
$bw = New-Object System.IO.BinaryWriter($fs)
$bw.Write([byte]0); $bw.Write([byte]0)
$bw.Write([byte]1); $bw.Write([byte]0)
$bw.Write([uint16]$sizes.Count)

$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $sz = $sizes[$i]
    $wb = if ($sz -ge 256) { 0 } else { $sz }
    $bw.Write([byte]$wb); $bw.Write([byte]$wb)
    $bw.Write([byte]0);   $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([uint32]$datas[$i].Length)
    $bw.Write([uint32]$offset)
    $offset += $datas[$i].Length
}
foreach ($d in $datas) { $bw.Write($d) }
$bw.Flush(); $bw.Dispose(); $fs.Dispose()

"ICON_OK " + (Get-Item $icoPath).Length + " bytes"
