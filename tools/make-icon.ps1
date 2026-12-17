<#
.SYNOPSIS
    Draws WacUI's application icon (the "W" of the menu bar on a rounded tile) and writes it
    as a multi-size .ico, plus a 256 px PNG preview.
.DESCRIPTION
    Rendered with WPF, so the icon follows the same geometry as the logo in Theme.xaml
    (LogoGeometry). Run it again after changing the colours or the shape below; the outputs
    are committed.
.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools/make-icon.ps1
#>
[CmdletBinding()]
param(
    [string]$Output,
    [string]$Preview
)

$ErrorActionPreference = 'Stop'
# Windows PowerShell 5.1 leaves $PSScriptRoot empty in parameter defaults.
$assets = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\src\WacUI.App\Assets'))
if (-not $Output) { $Output = Join-Path $assets 'WacUI.ico' }
if (-not $Preview) { $Preview = Join-Path $assets 'WacUI-256.png' }
$Output = [IO.Path]::GetFullPath($Output)
$Preview = [IO.Path]::GetFullPath($Preview)
Add-Type -AssemblyName PresentationCore, PresentationFramework, WindowsBase

# Same path as LogoGeometry in src/WacUI.App/Themes/Theme.xaml (13 x 10 units).
$logo = [Windows.Media.Geometry]::Parse('M 1,2 L 4,12 L 7.5,5 L 11,12 L 14,2')
$top = [Windows.Media.Color]::FromRgb(0x5B, 0x7C, 0xF6)
$bottom = [Windows.Media.Color]::FromRgb(0xA8, 0x48, 0xD3)

function New-IconFrame([int]$size) {
    $visual = New-Object Windows.Media.DrawingVisual
    $dc = $visual.RenderOpen()

    # Tile: a small margin and Windows 11-like rounded corners, diagonal gradient.
    $margin = [Math]::Max(0.5, $size / 32.0)
    $tile = New-Object Windows.Rect($margin, $margin, ($size - 2 * $margin), ($size - 2 * $margin))
    $radius = $size * 0.22
    $fill = New-Object Windows.Media.LinearGradientBrush($top, $bottom, (New-Object Windows.Point(0, 0)), (New-Object Windows.Point(1, 1)))
    $dc.DrawRoundedRectangle($fill, $null, $tile, $radius, $radius)

    # Soft sheen on the upper half, as on the glass of the bars.
    $sheen = New-Object Windows.Media.LinearGradientBrush(
        [Windows.Media.Color]::FromArgb(0x38, 0xFF, 0xFF, 0xFF),
        [Windows.Media.Color]::FromArgb(0x00, 0xFF, 0xFF, 0xFF),
        90.0)
    $dc.DrawRoundedRectangle($sheen, $null, $tile, $radius, $radius)

    # The W, centred, 58 % of the tile wide; strokes never thinner than 1.6 px.
    $scale = $size * 0.58 / 13.0
    $geometry = $logo.Clone()
    $transform = New-Object Windows.Media.TransformGroup
    $transform.Children.Add((New-Object Windows.Media.TranslateTransform(-7.5, -7.0)))
    $transform.Children.Add((New-Object Windows.Media.ScaleTransform($scale, $scale)))
    $transform.Children.Add((New-Object Windows.Media.TranslateTransform(($size / 2.0), ($size / 2.0))))
    $geometry.Transform = $transform
    $pen = New-Object Windows.Media.Pen([Windows.Media.Brushes]::White, [Math]::Max(1.6, $size * 0.085))
    $pen.StartLineCap = 'Round'; $pen.EndLineCap = 'Round'; $pen.LineJoin = 'Round'
    $dc.DrawGeometry($null, $pen, $geometry)
    $dc.Close()

    $bitmap = New-Object Windows.Media.Imaging.RenderTargetBitmap($size, $size, 96, 96, [Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $encoder = New-Object Windows.Media.Imaging.PngBitmapEncoder
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $stream = New-Object IO.MemoryStream
    $encoder.Save($stream)
    return , $stream.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$frames = foreach ($s in $sizes) { , (New-IconFrame $s) }

New-Item -ItemType Directory -Force (Split-Path $Output), (Split-Path $Preview) | Out-Null
$file = New-Object IO.MemoryStream
$writer = New-Object IO.BinaryWriter($file)
$writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $dim = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
    $writer.Write([byte]$dim); $writer.Write([byte]$dim); $writer.Write([byte]0); $writer.Write([byte]0)
    $writer.Write([uint16]1); $writer.Write([uint16]32)
    $writer.Write([uint32]$frames[$i].Length); $writer.Write([uint32]$offset)
    $offset += $frames[$i].Length
}
foreach ($frame in $frames) { $writer.Write($frame) }
$writer.Flush()
[IO.File]::WriteAllBytes($Output, $file.ToArray())
[IO.File]::WriteAllBytes($Preview, $frames[-1])
Write-Host "Wrote $Output ($($sizes -join ', ') px) and $Preview"
