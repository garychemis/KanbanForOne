# Run in Windows PowerShell / PowerShell -STA. Render each size directly from
# the same paths. Even coordinates in the 32-unit grid keep the 16 px gutters crisp.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore, WindowsBase, PresentationFramework
[xml]$svg = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'kanban41.svg') -Encoding UTF8 -Raw
$art = [Windows.Media.DrawingGroup]::new()
$context = $art.Open()
try {
    foreach ($part in $svg.svg.path) {
        $color = [Windows.Media.ColorConverter]::ConvertFromString($part.fill)
        $context.DrawGeometry([Windows.Media.SolidColorBrush]::new($color), $null, [Windows.Media.Geometry]::Parse($part.d))
    }
} finally { $context.Close() }
$art.Freeze()

function Get-KanbanFrame([int]$size) {
    $visual = [Windows.Media.DrawingVisual]::new()
    $dc = $visual.RenderOpen()
    $dc.PushTransform([Windows.Media.ScaleTransform]::new($size / 32.0, $size / 32.0))
    $dc.DrawDrawing($art)
    $dc.Pop()
    $dc.Close()
    $bitmap = [Windows.Media.Imaging.RenderTargetBitmap]::new($size,$size,96,96,[Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $encoder = [Windows.Media.Imaging.PngBitmapEncoder]::new()
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $stream = [IO.MemoryStream]::new()
    try {
        $encoder.Save($stream)
        return ,$stream.ToArray()
    } finally { $stream.Dispose() }
}

[IO.File]::WriteAllBytes((Join-Path $PSScriptRoot 'icon-transparent.png'), (Get-KanbanFrame 1024))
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
