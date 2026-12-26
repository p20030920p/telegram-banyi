$ErrorActionPreference='Stop'
Add-Type -AssemblyName PresentationCore, WindowsBase, PresentationFramework
New-Item -ItemType Directory -Force -Path "$PSScriptRoot\Assets" | Out-Null
$colors=[Windows.Media.BrushConverter]::new()
function Draw-Glyph([Windows.Media.DrawingContext]$ctx,[string]$fill,[string]$path) {
    $ctx.DrawGeometry($colors.ConvertFromString($fill),$null,[Windows.Media.Geometry]::Parse($path))
}
$images=@()
$sizes=@(16,20,24,32,40,48,64,128,256)
foreach ($size in $sizes) {
    $visual=[Windows.Media.DrawingVisual]::new()
    $ctx=$visual.RenderOpen()
    $ctx.PushTransform([Windows.Media.ScaleTransform]::new($size/64.0,$size/64.0))
    Draw-Glyph $ctx '#13B8A1' 'M 46 23 L 51 23 Q 62 23 62 34 L 62 48 Q 62 57 53 57 L 53 62 Q 53 64 51 63 L 41 57 L 28 57 Q 20 57 20 50 L 36 36 Z'
    $bg=[Windows.Media.LinearGradientBrush]::new([Windows.Media.Color]::FromRgb(49,172,254),[Windows.Media.Color]::FromRgb(21,97,211),70.0)
    $ctx.DrawGeometry($bg,$null,[Windows.Media.Geometry]::Parse('M 14 3 L 41 3 Q 53 3 53 15 L 53 34 Q 53 46 41 46 L 23 46 L 12 54 Q 9 56 9 52 L 9 45 Q 2 43 2 34 L 2 15 Q 2 3 14 3 Z'))
    $pen=[Windows.Media.Pen]::new([Windows.Media.Brushes]::White,4.0)
    $pen.StartLineCap='Round';$pen.EndLineCap='Round';$pen.LineJoin='Round'
    foreach($path in @('M 26 12 L 28 15','M 15 18 L 40 18','M 34 19 Q 31 31 16 37','M 21 23 Q 25 33 39 37')) {
       $ctx.DrawGeometry($null,$pen,[Windows.Media.Geometry]::Parse($path))
    }
    $ctx.Pop();$ctx.Close()
    $bitmap=[Windows.Media.Imaging.RenderTargetBitmap]::new($size,$size,96,96,[Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $encoder=[Windows.Media.Imaging.PngBitmapEncoder]::new()
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $stream=[IO.MemoryStream]::new()
    $encoder.Save($stream)
    if ($size -eq 128) { [IO.File]::WriteAllBytes("$PSScriptRoot\Assets\mark.png",$stream.ToArray()) }
    $images+=,($stream.ToArray())
    $stream.Dispose()
}
$ico=[IO.BinaryWriter]::new([IO.File]::Create("$PSScriptRoot\Assets\Banyi.ico"))
try {
    $ico.Write([uint16]0);$ico.Write([uint16]1);$ico.Write([uint16]$images.Count)
    $offset=6+16*$images.Count
    for ($i=0;$i -lt $images.Count;$i++) {
        $n=[byte]($sizes[$i] % 256)
        $ico.Write($n);$ico.Write($n);$ico.Write([uint16]0)
        $ico.Write([uint16]1);$ico.Write([uint16]32)
        $ico.Write([int]$images[$i].Length);$ico.Write([int]$offset)
        $offset+=$images[$i].Length
    }
    foreach ($data in $images){$ico.Write([byte[]]$data)}
} finally { $ico.Dispose() }
