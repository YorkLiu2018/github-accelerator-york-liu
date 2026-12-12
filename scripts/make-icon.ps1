$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

function New-RoundedRectPath([System.Drawing.RectangleF]$rect, [float]$radius) {
    $path = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $d = $radius * 2
    $path.AddArc($rect.X, $rect.Y, $d, $d, 180, 90)
    $path.AddArc($rect.Right - $d, $rect.Y, $d, $d, 270, 90)
    $path.AddArc($rect.Right - $d, $rect.Bottom - $d, $d, $d, 0, 90)
    $path.AddArc($rect.X, $rect.Bottom - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function New-IconPngFile([int]$size, [string]$path) {
    $bmp = [System.Drawing.Bitmap]::new($size, $size)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try {
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.Clear([System.Drawing.Color]::Transparent)

        $pad = [Math]::Max(1, [int]($size * 0.03))
        $rect = [System.Drawing.RectangleF]::new($pad, $pad, $size - 2 * $pad, $size - 2 * $pad)
        $radius = [float]($size * 0.22)
        $shape = New-RoundedRectPath $rect $radius
        $brush = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(255, 35, 134, 54))
        $g.FillPath($brush, $shape)
        $brush.Dispose()
        $shape.Dispose()

        $bolt = @(
            [System.Drawing.PointF]::new(0.585 * $size, 0.09 * $size),
            [System.Drawing.PointF]::new(0.275 * $size, 0.555 * $size),
            [System.Drawing.PointF]::new(0.475 * $size, 0.555 * $size),
            [System.Drawing.PointF]::new(0.405 * $size, 0.91 * $size),
            [System.Drawing.PointF]::new(0.735 * $size, 0.43 * $size),
            [System.Drawing.PointF]::new(0.525 * $size, 0.43 * $size)
        )
        $white = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::White)
        $g.FillPolygon($white, $bolt)
        $white.Dispose()

        $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    }
    finally {
        $g.Dispose()
        $bmp.Dispose()
    }
}

$sizes = @(16, 32, 48, 64, 128, 256)
$tempDir = Join-Path $env:TEMP ("ghaccel-icon-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $tempDir | Out-Null

try {
    $pngData = @()
    foreach ($s in $sizes) {
        $pngPath = Join-Path $tempDir "$s.png"
        New-IconPngFile $s $pngPath
        $pngData += , [System.IO.File]::ReadAllBytes($pngPath)
    }

    $outDir = Join-Path $PSScriptRoot "..\src\GitHubAccelerator.App\assets"
    New-Item -ItemType Directory -Force -Path $outDir | Out-Null
    $outPath = Join-Path $outDir "app.ico"

    $fs = [System.IO.File]::Create($outPath)
    $bw = [System.IO.BinaryWriter]::new($fs)
    try {
        $bw.Write([UInt16]0)
        $bw.Write([UInt16]1)
        $bw.Write([UInt16]$sizes.Count)

        $offset = 6 + 16 * $sizes.Count
        for ($i = 0; $i -lt $sizes.Count; $i++) {
            $s = $sizes[$i]
            $data = [byte[]]$pngData[$i]
            $dim = if ($s -ge 256) { 0 } else { $s }
            $bw.Write([byte]$dim)
            $bw.Write([byte]$dim)
            $bw.Write([byte]0)
            $bw.Write([byte]0)
            $bw.Write([UInt16]1)
            $bw.Write([UInt16]32)
            $bw.Write([UInt32]$data.Length)
            $bw.Write([UInt32]$offset)
            $offset += $data.Length
        }

        foreach ($data in $pngData) {
            $bw.Write([byte[]]$data)
        }
    }
    finally {
        $bw.Dispose()
        $fs.Dispose()
    }

    Write-Output "wrote $outPath ($([System.IO.File]::ReadAllBytes($outPath).Length) bytes)"
}
finally {
    Remove-Item -Recurse -Force $tempDir -ErrorAction SilentlyContinue
}
