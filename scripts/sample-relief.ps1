# Convert only the pinned public, equirectangular relief dataset for the viewer.
[CmdletBinding()]param()
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$source=Join-Path $root 'local/ronin-tools/atlas/NE2_50M_SR_W.zip'
if((Get-FileHash -LiteralPath $source).Hash -ne '7E0E07089B699A3CCCAD98DD1B2446390D8E3F8C5006359D477A329CEBCAFAA9'){throw 'Check the map release first.'}
$target=Join-Path $root 'apps/scene/atlas'
[void][IO.Directory]::CreateDirectory($target)
if((Get-Item -LiteralPath $target).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Unexpected output location.'}
Add-Type -AssemblyName System.IO.Compression.FileSystem,System.Drawing
$archive=[IO.Compression.ZipFile]::OpenRead($source)
try{
    $entry=$archive.GetEntry('NE2_50M_SR_W/NE2_50M_SR_W.tif')
    if($entry.Length -ne 175041488){throw 'Missing relief grid.'}
    $buffer=[IO.MemoryStream]::new([int]$entry.Length)
    try{
        $grid=$entry.Open()
        try{$grid.CopyTo($buffer)}finally{$grid.Dispose()}
        $buffer.Position=0
        $map=[Drawing.Image]::FromStream($buffer)
        try{
            if($map.Width -ne 10800 -or $map.Height -ne 5400){throw 'Expected 1/30 degree cells.'}
            $codec=[Drawing.Imaging.ImageCodecInfo]::GetImageEncoders()|Where-Object MimeType -eq 'image/jpeg'
            foreach($width in 4096,1536){
                $bitmap=[Drawing.Bitmap]::new($width,($width/2),[Drawing.Imaging.PixelFormat]::Format24bppRgb)
                $pen=[Drawing.Graphics]::FromImage($bitmap)
                $quality=[Drawing.Imaging.EncoderParameters]::new(1)
                $attrs=[Drawing.Imaging.ImageAttributes]::new()
                try{
                    $pen.InterpolationMode=[Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
                    $pen.PixelOffsetMode=[Drawing.Drawing2D.PixelOffsetMode]::Half
                    $attrs.SetWrapMode([Drawing.Drawing2D.WrapMode]::TileFlipXY)
                    $rect=[Drawing.Rectangle]::new(0,0,$bitmap.Width,$bitmap.Height)
                    $pen.DrawImage($map,$rect,0,0,$map.Width,$map.Height,[Drawing.GraphicsUnit]::Pixel,$attrs)
                    $quality.Param[0]=[Drawing.Imaging.EncoderParameter]::new([Drawing.Imaging.Encoder]::Quality,[long]92)
                    $file=Join-Path $target "relief-$width.jpg"
                    if((Test-Path -LiteralPath $file) -and ((Get-Item -LiteralPath $file).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Linked file.'}
                    $bitmap.Save($file,$codec,$quality)
                    "$width $((Get-Item -LiteralPath $file).Length) $((Get-FileHash -LiteralPath $file).Hash)"
                }finally{$quality.Dispose();$attrs.Dispose();$pen.Dispose();$bitmap.Dispose()}
            }
        }finally{$map.Dispose()}
    }finally{$buffer.Dispose()}
}finally{$archive.Dispose()}
