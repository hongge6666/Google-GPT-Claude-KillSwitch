$ErrorActionPreference = 'Stop'
$srcDir = $PSScriptRoot
$outDir = Split-Path $srcDir -Parent
$icoPath = Join-Path $srcDir 'guard.ico'
$outExe = Join-Path $outDir 'GoogleGPTGuard.exe'
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'

if (-not (Test-Path -LiteralPath $csc)) {
    throw "csc.exe not found at $csc"
}

# 1. Generate a crisp blue shield icon (.ico containing 256x256 PNG)
Add-Type -AssemblyName System.Drawing
$size = 256
$bmp = New-Object System.Drawing.Bitmap $size, $size
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.Clear([System.Drawing.Color]::Transparent)

# Shield outer path
$path = New-Object System.Drawing.Drawing2D.GraphicsPath
$path.AddPolygon(@(
    [System.Drawing.PointF]::new(128, 16),
    [System.Drawing.PointF]::new(226, 54),
    [System.Drawing.PointF]::new(212, 152),
    [System.Drawing.PointF]::new(128, 240),
    [System.Drawing.PointF]::new(44, 152),
    [System.Drawing.PointF]::new(30, 54)
))
$brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
    [System.Drawing.Point]::new(0, 0),
    [System.Drawing.Point]::new(256, 256),
    [System.Drawing.Color]::FromArgb(255, 59, 130, 246),
    [System.Drawing.Color]::FromArgb(255, 29, 78, 216)
)
$g.FillPath($brush, $path)
$penBorder = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 191, 219, 254)), 8
$g.DrawPath($penBorder, $path)

# Checkmark inside shield
$penCheck = New-Object System.Drawing.Pen ([System.Drawing.Color]::White), 20
$penCheck.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
$penCheck.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
$penCheck.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
$g.DrawLines($penCheck, @(
    [System.Drawing.PointF]::new(82, 128),
    [System.Drawing.PointF]::new(116, 164),
    [System.Drawing.PointF]::new(178, 96)
))

$ms = New-Object System.IO.MemoryStream
$bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
$pngBytes = $ms.ToArray()
$ms.Dispose(); $g.Dispose(); $bmp.Dispose(); $path.Dispose(); $brush.Dispose(); $penBorder.Dispose(); $penCheck.Dispose()

$fs = [System.IO.File]::Create($icoPath)
$bw = New-Object System.IO.BinaryWriter $fs
# ICONDIR header (6 bytes)
$bw.Write([uint16]0)
$bw.Write([uint16]1)
$bw.Write([uint16]1)
# ICONDIRENTRY (16 bytes)
$bw.Write([byte]0)   # 0 means 256px
$bw.Write([byte]0)
$bw.Write([byte]0)
$bw.Write([byte]0)
$bw.Write([uint16]1)
$bw.Write([uint16]32)
$bw.Write([uint32]$pngBytes.Length)
$bw.Write([uint32]22)
$bw.Write($pngBytes)
$bw.Flush()
$bw.Close()
$fs.Close()

# 2. Compile single-file standalone EXE
$manifest = Join-Path $srcDir 'app.manifest'
$csCore = Join-Path $srcDir 'GuardCore.cs'
$csForm = Join-Path $srcDir 'MainForm.cs'

& $csc /nologo /target:winexe /optimize+ /platform:anycpu `
    /win32manifest:"$manifest" `
    /win32icon:"$icoPath" `
    /r:System.dll `
    /r:System.Drawing.dll `
    /r:System.Windows.Forms.dll `
    /r:System.Web.Extensions.dll `
    /out:"$outExe" `
    "$csCore" "$csForm"

if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed with exit code $LASTEXITCODE"
}

$fi = Get-Item -LiteralPath $outExe
Write-Output ("BUILD_OK: " + $fi.FullName + " (" + [math]::Round($fi.Length / 1KB, 1) + " KB)")
