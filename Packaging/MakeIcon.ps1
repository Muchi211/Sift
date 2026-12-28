$ErrorActionPreference="Stop"
Add-Type -AssemblyName System.Drawing
# The icon is drawn at each target size from the same original vector paths.
$images = [System.Collections.Generic.List[byte[]]]::new()
$pixelSizes = @(16,20,24,32,40,48,64,128,256)
foreach($n in $pixelSizes) {
    $bmp=[Drawing.Bitmap]::new($n,$n,[Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g=[Drawing.Graphics]::FromImage($bmp)
    $g.Clear([Drawing.Color]::Transparent)
    $g.SmoothingMode=[Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode=[Drawing.Drawing2D.PixelOffsetMode]::Half
    $g.ScaleTransform($n/256.0,$n/256.0)
    $shape=[Drawing.Drawing2D.GraphicsPath]::new()
    $shape.AddArc(10,10,104,104,180,90)
    $shape.AddArc(142,10,104,104,270,90)
    $shape.AddArc(142,142,104,104,0,90)
    $shape.AddArc(10,142,104,104,90,90)
    $shape.CloseFigure()
    $fill=[Drawing.Drawing2D.LinearGradientBrush]::new([Drawing.Rectangle]::new(10,10,236,236),[Drawing.Color]::FromArgb(255,45,61,92),[Drawing.Color]::FromArgb(255,15,20,32),65.0)
    $g.FillPath($fill,$shape)
    $ring=[Drawing.Pen]::new([Drawing.Color]::White,16.0)
    $ring.StartCap=[Drawing.Drawing2D.LineCap]::Round
    $ring.EndCap=[Drawing.Drawing2D.LineCap]::Round
    $g.DrawArc($ring,58,58,140,140,21,238)
    $sky=[Drawing.Pen]::new([Drawing.Color]::FromArgb(255,133,188,255),17.0)
    $sky.StartCap=[Drawing.Drawing2D.LineCap]::Round
    $sky.EndCap=[Drawing.Drawing2D.LineCap]::Round
    $g.DrawLine($sky,129,127,192,65)
    $g.DrawLine($sky,145,65,192,65)
    $g.DrawLine($sky,192,65,192,112)
    $m=[IO.MemoryStream]::new()
    $bmp.Save($m,[Drawing.Imaging.ImageFormat]::Png)
    $images.Add($m.ToArray())
    $g.Dispose();$ring.Dispose();$sky.Dispose();$fill.Dispose();$shape.Dispose();$m.Dispose();$bmp.Dispose()
}
[IO.File]::WriteAllBytes((Join-Path $PSScriptRoot '../Sift/SiftMark.png'), $images[$pixelSizes.IndexOf(64)])
$icon=Join-Path $PSScriptRoot '../Sift/Sift.ico'
$out=[IO.BinaryWriter]::new([IO.File]::Create($icon))
try {
    $out.Write([ushort]0); $out.Write([ushort]1); $out.Write([ushort]$images.Count)
    $offset=6+16*$images.Count
    for($i=0;$i -lt $images.Count;$i++){
        $size=[byte]($pixelSizes[$i]%256)
        $out.Write($size);$out.Write($size);$out.Write([ushort]0);$out.Write([ushort]1);$out.Write([ushort]32)
        $out.Write([int]$images[$i].Length);$out.Write([int]$offset)
        $offset+=$images[$i].Length
    }
    foreach($image in $images){$out.Write($image)}
} finally {$out.Dispose()}
