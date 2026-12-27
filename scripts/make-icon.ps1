# Generates src/AutoClicker.App/Assets/app.ico - the Keyline brand icon.
# Run with Windows PowerShell (powershell.exe) so System.Drawing is available:
#   powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/make-icon.ps1
#
# Design: a flat Workbench "terminal editor" tile in the dark palette (#0D1117
# canvas, #131922 title strip, #344154 hairline border) with a monospace
# JetBrains Mono Bold "K" in primary ink (#E6EDF3) followed by a solid cyan
# underscore cursor (#22D3EE). The motif reads as the ASCII prompt "K_" - Keyline
# as a command-line/coding tool - and keeps the brand's cyan keyline as the
# cursor at the baseline. No gradients, sheen, shadows, or glow. All geometry is
# defined in normalized tile coordinates and drawn at each target size so every
# frame (16 px tray/titlebar through 256 px) stays crisp. At 32 px and above the
# title strip gets three tiny window dots; below that the strip collapses to a
# clean hairline so the K and cursor stay legible. Frames are PNG-encoded in
# the ICO container; the area outside the rounded tile is transparent.

Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = 'Stop'

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256

# --- Brand palette (matches docs/WORKBENCH.md dark theme) -------------------
$colCanvas      = [System.Drawing.Color]::FromArgb(255, 13, 17, 23)     # #0D1117
$colSurfaceAlt  = [System.Drawing.Color]::FromArgb(255, 19, 25, 34)     # #131922
$colBorder      = [System.Drawing.Color]::FromArgb(255, 52, 65, 84)     # #344154
$colDivider     = [System.Drawing.Color]::FromArgb(255, 34, 44, 57)     # #222C39
$colText        = [System.Drawing.Color]::FromArgb(255, 230, 237, 243)  # #E6EDF3
$colAccent      = [System.Drawing.Color]::FromArgb(255, 34, 211, 238)   # #22D3EE

# --- Monospace "K" outline from the bundled JetBrains Mono Bold -------------
$fontDir = Join-Path $PSScriptRoot '..\src\AutoClicker.App\Assets\Fonts'
$kFontPath = Join-Path $fontDir 'JetBrainsMono-Bold.ttf'
if (-not (Test-Path $kFontPath)) {
    throw "Missing bundled font: $kFontPath"
}
$fontCollection = New-Object System.Drawing.Text.PrivateFontCollection
$fontCollection.AddFontFile($kFontPath)
$monoFamily = $fontCollection.Families[0]

function New-GlyphOutline {
    param([string]$Text, [single]$EmSize)
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $format = [System.Drawing.StringFormat]::GenericTypographic.Clone()
    $format.FormatFlags = $format.FormatFlags -bor [System.Drawing.StringFormatFlags]::NoClip
    $path.AddString($Text, $monoFamily, [int][System.Drawing.FontStyle]::Bold, $EmSize, (New-Object System.Drawing.PointF(0, 0)), $format)
    $bounds = $path.GetBounds()
    $matrix = New-Object System.Drawing.Drawing2D.Matrix
    $matrix.Translate([single](-$bounds.X), [single](-$bounds.Y))
    $path.Transform($matrix)
    $matrix.Dispose()
    $format.Dispose()
    return $path
}

$kOutline = New-GlyphOutline 'K' 256
$kBounds = $kOutline.GetBounds()

function New-RoundedRectPath {
    param([single]$X, [single]$Y, [single]$W, [single]$H, [single]$R)
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = [single]($R * 2)
    if ($d -gt $W) { $d = $W }
    if ($d -gt $H) { $d = $H }
    $path.AddArc($X, $Y, $d, $d, 180, 90)
    $path.AddArc($X + $W - $d, $Y, $d, $d, 270, 90)
    $path.AddArc($X + $W - $d, $Y + $H - $d, $d, $d, 0, 90)
    $path.AddArc($X, $Y + $H - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

$images = @()

foreach ($size in $sizes) {
    $s = [single]$size
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    # --- Flat rounded tile --------------------------------------------------
    $radius = [single](0.20 * $s)
    $tile = New-RoundedRectPath 0 0 $s $s $radius
    $canvasBrush = New-Object System.Drawing.SolidBrush($colCanvas)
    $g.FillPath($canvasBrush, $tile)
    $canvasBrush.Dispose()

    # --- Editor title strip -------------------------------------------------
    $stripHeight = [single](0.185 * $s)
    $g.SetClip($tile)
    $stripBrush = New-Object System.Drawing.SolidBrush($colSurfaceAlt)
    $g.FillRectangle($stripBrush, 0, 0, $s, $stripHeight)
    $stripBrush.Dispose()

    $dividerWidth = [single]([Math]::Max(1.0, 0.016 * $s))
    $dividerPen = New-Object System.Drawing.Pen($colDivider, $dividerWidth)
    $g.DrawLine($dividerPen, 0, $stripHeight, $s, $stripHeight)
    $dividerPen.Dispose()

    if ($size -ge 32) {
        # Three small window dots, centered in the title strip.
        $dotR = [single](0.026 * $s)
        $dotBrush = New-Object System.Drawing.SolidBrush($colBorder)
        foreach ($cx in @(0.155, 0.265, 0.375)) {
            $g.FillEllipse($dotBrush, [single](($cx * $s) - $dotR), [single]((0.0925 * $s) - $dotR), [single]($dotR * 2), [single]($dotR * 2))
        }
        $dotBrush.Dispose()
    }
    $g.ResetClip()

    # --- Hairline border ----------------------------------------------------
    $borderWidth = [single]([Math]::Max(1.0, 0.014 * $s))
    $borderInset = [single]($borderWidth / 2)
    $borderPath = New-RoundedRectPath $borderInset $borderInset ([single]($s - $borderWidth)) ([single]($s - $borderWidth)) ([single]($radius - $borderInset))
    $borderPen = New-Object System.Drawing.Pen($colBorder, $borderWidth)
    $g.DrawPath($borderPen, $borderPath)
    $borderPen.Dispose()
    $borderPath.Dispose()

    # --- Monospace "K" ------------------------------------------------------
    # Sits in the content area below the title strip, slightly left of center
    # to leave room for the cyan cursor cell.
    $kTop = [single](0.275 * $s)
    $kHeight = [single](0.48 * $s)
    $kLeft = [single](0.175 * $s)
    $kScale = [single]($kHeight / $kBounds.Height)
    $kPath = $kOutline.Clone()
    $kMatrix = New-Object System.Drawing.Drawing2D.Matrix
    $kMatrix.Translate($kLeft, $kTop)
    $kMatrix.Scale($kScale, $kScale)
    $kPath.Transform($kMatrix)
    $kMatrix.Dispose()
    $kBrush = New-Object System.Drawing.SolidBrush($colText)
    $g.FillPath($kBrush, $kPath)
    $kBrush.Dispose()
    $kPath.Dispose()

    # --- Cyan underscore cursor (the "keyline") -----------------------------
    # Baseline-aligned with the K so the mark reads as the prompt "K_".
    # Slightly taller on 16-20 px frames so it survives tray downscaling.
    $cursorLeft = [single](0.625 * $s)
    $cursorWidth = [single](0.215 * $s)
    $cursorHeight = [single]($(if ($size -le 20) { 0.145 } else { 0.108 }) * $s)
    $cursorTop = [single](($kTop + $kHeight) - $cursorHeight)
    $cursorBrush = New-Object System.Drawing.SolidBrush($colAccent)
    $g.FillRectangle($cursorBrush, $cursorLeft, $cursorTop, $cursorWidth, $cursorHeight)
    $cursorBrush.Dispose()

    $tile.Dispose()

    # --- Encode PNG frame ---------------------------------------------------
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $images += ,@($size, $ms.ToArray())
    $ms.Dispose()
    $g.Dispose()
    $bmp.Dispose()
}

# --- Write multi-size ICO (PNG-compressed frames) ---------------------------
$outDir = Join-Path $PSScriptRoot '..\src\AutoClicker.App\Assets'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
$icoPath = Join-Path $outDir 'app.ico'
$fs = [System.IO.File]::Create($icoPath)
$bw = New-Object System.IO.BinaryWriter($fs)
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$images.Count)
$offset = 6 + (16 * $images.Count)
foreach ($img in $images) {
    $size = $img[0]; $data = $img[1]
    $dim = [byte]$(if ($size -ge 256) { 0 } else { $size })
    $bw.Write($dim)
    $bw.Write($dim)
    $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([UInt16]1); $bw.Write([UInt16]32)
    $bw.Write([UInt32]$data.Length); $bw.Write([UInt32]$offset)
    $offset += $data.Length
}
foreach ($img in $images) { $bw.Write([byte[]]$img[1]) }
$bw.Dispose(); $fs.Dispose()

$kOutline.Dispose()
$fontCollection.Dispose()
Get-Item $icoPath | Select-Object FullName, Length
