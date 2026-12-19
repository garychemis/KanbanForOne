# Run in Windows PowerShell / PowerShell -STA. The optical master below 32 px
# has wider gutters than the full-size artwork, keeping columns distinct in the tray.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore, WindowsBase, PresentationFramework
$master = Join-Path $PSScriptRoot 'icon-transparent.png'
[xml]$svg = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'kanban41.svg') -Encoding UTF8 -Raw
$palette = @{}
foreach ($definition in $svg.svg.defs.linearGradient) {
    $brush = [Windows.Media.LinearGradientBrush]::new()
    $brush.StartPoint = [Windows.Point]::Parse("$($definition.x1),$($definition.y1)")
    $brush.EndPoint = [Windows.Point]::Parse("$($definition.x2),$($definition.y2)")
    foreach ($stop in $definition.stop) {
        $color = [Windows.Media.ColorConverter]::ConvertFromString($stop.'stop-color')
        $position = [double]::Parse($stop.offset, [Globalization.CultureInfo]::InvariantCulture)
        $brush.GradientStops.Add([Windows.Media.GradientStop]::new($color, $position))
    }
    $palette["url(#$($definition.id))"] = $brush
}

function Get-KanbanFrame([int]$size) {
    if ($size -le 32) {
        $visual = [Windows.Media.DrawingVisual]::new()
        $dc = $visual.RenderOpen()
        $dc.PushTransform([Windows.Media.ScaleTransform]::new($size / 32.0, $size / 32.0))
        foreach ($part in $svg.svg.path) {
            $fill = $palette[$part.fill]
            if (-not $fill) {
                $fill = [Windows.Media.SolidColorBrush]::new([Windows.Media.ColorConverter]::ConvertFromString($part.fill))
            }
            $dc.DrawGeometry($fill, $null, [Windows.Media.Geometry]::Parse($part.d))
        }
        $dc.Pop()
        $dc.Close()
        $bitmap = [Windows.Media.Imaging.RenderTargetBitmap]::new($size,$size,96,96,[Windows.Media.PixelFormats]::Pbgra32)
        $bitmap.Render($visual)
    } else {
        $bitmap = [Windows.Media.Imaging.BitmapImage]::new()
        $bitmap.BeginInit()
        $bitmap.CacheOption = [Windows.Media.Imaging.BitmapCacheOption]::OnLoad
        $bitmap.UriSource = [Uri]::new($master, [UriKind]::Absolute)
        $bitmap.DecodePixelWidth = $size
        $bitmap.DecodePixelHeight = $size
        $bitmap.EndInit()
    }
    $encoder = [Windows.Media.Imaging.PngBitmapEncoder]::new()
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $stream = [IO.MemoryStream]::new()
    try {
        $encoder.Save($stream)
        return ,$stream.ToArray()
    } finally { $stream.Dispose() }
}

$sizes = @(16,20,24,32,40,48,64,96,128,256)
$frames = @{}
foreach ($size in $sizes) { $frames[$size] = Get-KanbanFrame $size }

# ICONDIR and one ICONDIRENTRY per PNG. A zero dimension denotes 256.
$out = [IO.MemoryStream]::new()
$writer = [IO.BinaryWriter]::new($out)
try {
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    foreach ($size in $sizes) {
        $edge = [byte]($size % 256)
        $writer.Write($edge)
        $writer.Write($edge)
        $writer.Write([uint16]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([uint32]$frames[$size].Length)
        $writer.Write([uint32]$offset)
        $offset += $frames[$size].Length
    }
    foreach ($size in $sizes) { $writer.Write([byte[]]$frames[$size]) }
    $writer.Flush()
    [IO.File]::WriteAllBytes((Join-Path $PSScriptRoot 'icon-transparent.ico'), $out.ToArray())
} finally {
    $writer.Dispose()
    $out.Dispose()
}
