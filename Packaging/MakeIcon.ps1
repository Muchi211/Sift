# Rebuild the native Windows icon family from the 256 px master. An optional
# large transparent square PNG is accepted when refreshing the artwork.
param([string]$Artwork = (Join-Path $PSScriptRoot 'SiftIcon.png'))
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
$master=[Drawing.Bitmap]::new((Resolve-Path -LiteralPath $Artwork).Path)
if($master.Width -ne $master.Height -or $master.Width -lt 256) { throw 'Expected square artwork at least 256 pixels wide.' }
$images = [System.Collections.Generic.List[byte[]]]::new()
$pixelSizes = @(16,20,24,32,40,48,64,128,256)
foreach($n in ($pixelSizes | Sort-Object -Descending)) {
    if ($n -eq 256 -and $master.Width -eq 256) {
        # Reuse the indexed master verbatim. It also fits Windows Explorer at high DPI.
        $images.Insert(0, [IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $Artwork).Path))
        continue
    }
    $bmp=[Drawing.Bitmap]::new($n,$n,[Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g=[Drawing.Graphics]::FromImage($bmp)
    $g.Clear([Drawing.Color]::Transparent)
    $g.PixelOffsetMode=[Drawing.Drawing2D.PixelOffsetMode]::Half
    $g.InterpolationMode=[Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.CompositingMode=[Drawing.Drawing2D.CompositingMode]::SourceCopy
    $g.DrawImage($master,0,0,$n,$n)
    $g.Dispose()
    $m=[IO.MemoryStream]::new()
    $bmp.Save($m,[Drawing.Imaging.ImageFormat]::Png)
    $images.Insert(0,$m.ToArray())
    $m.Dispose()
    $bmp.Dispose()
    if($n -eq 256 -and $master.Width -gt 256) {
        $master.Dispose()
        $source=Join-Path $PSScriptRoot 'SiftIcon.png'
        [IO.File]::WriteAllBytes($source,$images[0])
        $master=[Drawing.Bitmap]::new($source)
    }
}
$master.Dispose()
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
