#Requires -Version 7.2
# Draw the lock and five blades separately so small tray sizes stay legible.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
$root=Split-Path -Parent $PSScriptRoot
$folder=Join-Path $root 'SimpleFans'
$palette=[ordered]@{
    fan=@('#009FE1','#0069B9')
    warm=@('#E88308','#BA4B00')
    hot=@('#EB3247','#AB1431')
}
foreach($mode in $palette.Keys) {
    $body=[Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml($palette[$mode][0]))
    $wing=[Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml($palette[$mode][1]))
    $images=@()
    foreach($size in @(16,20,24,32,40,48,64,128,256)) {
        $small=$size -lt 32
        $scale=$small ? 10 : 4
        $px=$scale*$size
        $image=[Drawing.Bitmap]::new($px,$px,[Drawing.Imaging.PixelFormat]::Format32bppPArgb)
        $g=[Drawing.Graphics]::FromImage($image)
        $g.SmoothingMode='AntiAlias'
        $g.ScaleTransform($px/100.0,$px/100.0)
        $tail=[Drawing.Drawing2D.GraphicsPath]::new()
        $tail.AddBezier(54,44,63,28,82,36,99,30)
        $tail.AddBezier(99,30,91,50,84,53,75,56)
        $tail.AddBezier(75,56,70,58,72,67,64,75)
        $tail.CloseFigure()
        $g.FillPath($wing,$tail)
        $tail.Dispose()
        $x=$small ? 38 : 35.5
        $r=$small ? 36.5 : 34
        $y=61
        $g.TranslateTransform($x,$y)
        $stroke=[Drawing.Pen]::new($body,($small ? 12 : 9.5))
        $arch=[Drawing.Drawing2D.GraphicsPath]::new()
        $arch.AddLine(-16,-21,-16,-35)
        $arch.AddArc(-16,-51,32,32,180,180)
        $arch.AddLine(16,-35,16,-21)
        $g.DrawPath($stroke,$arch)
        $stroke.Dispose()
        $arch.Dispose()
        $g.FillEllipse($body,-$r,-$r,2*$r,2*$r)
        $g.ScaleTransform($r/34,$r/34)
        $blade=[Drawing.Drawing2D.GraphicsPath]::new()
        $blade.AddBezier(-7,-5,-10,-14,-10,-26,-2,-26)
        $blade.AddBezier(-2,-26,5,-26,11,-24,11,-20)
        $blade.AddBezier(11,-20,11,-17,4,-16,3,-7)
        $blade.AddLine(3,-7,0,0)
        $blade.CloseFigure()
        $g.FillEllipse([Drawing.Brushes]::White,-8.7,-8.7,17.4,17.4)
        for($i=0;$i -lt 5;$i++) {
            $g.FillPath([Drawing.Brushes]::White,$blade)
            $g.RotateTransform(72)
        }
        $g.FillEllipse($body,-5.4,-5.4,10.8,10.8)
        $blade.Dispose()
        $g.Dispose()
        $icon=[Drawing.Bitmap]::new($size,$size,[Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $scaled=[Drawing.Graphics]::FromImage($icon)
        $scaled.InterpolationMode='HighQualityBicubic'
        $scaled.PixelOffsetMode='HighQuality'
        $scaled.DrawImage($image,0,0,$size,$size)
        $memory=[IO.MemoryStream]::new()
        $icon.Save($memory,[Drawing.Imaging.ImageFormat]::Png)
        $images+=[PSCustomObject]@{Size=$size;Bytes=$memory.ToArray()}
        $memory.Dispose()
        $scaled.Dispose()
        $icon.Dispose()
        $image.Dispose()
    }
    $body.Dispose()
    $wing.Dispose()
    $out=[IO.BinaryWriter]::new([IO.File]::Create((Join-Path $folder "$mode.ico")))
    try {
        $out.Write([uint16]0)
        $out.Write([uint16]1)
        $out.Write([uint16]$images.Count)
        $offset=6+16*$images.Count
        foreach($item in $images) {
            $edge=[byte]($item.Size%256)
            $out.Write($edge)
            $out.Write($edge)
            $out.Write([uint16]0)
            $out.Write([uint16]1)
            $out.Write([uint16]32)
            $out.Write([uint32]$item.Bytes.Length)
            $out.Write([uint32]$offset)
            $offset+=$item.Bytes.Length
        }
        foreach($item in $images) { $out.Write([byte[]]$item.Bytes) }
    } finally { $out.Dispose() }
}
