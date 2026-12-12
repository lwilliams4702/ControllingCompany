Add-Type -AssemblyName System.Drawing
$icon=New-Object System.Drawing.Bitmap 256,256
$g=[System.Drawing.Graphics]::FromImage($icon)
$g.Clear([System.Drawing.Color]::FromArgb(20,21,22))
$g.TextRenderingHint=[System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit
$accent=New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255,94,38))
$font=New-Object System.Drawing.Font 'Arial Black',25,([System.Drawing.FontStyle]::Bold),([System.Drawing.GraphicsUnit]::Pixel)
$large=New-Object System.Drawing.Font 'Arial Black',38,([System.Drawing.FontStyle]::Bold),([System.Drawing.GraphicsUnit]::Pixel)
$small=New-Object System.Drawing.Font 'Consolas',16,([System.Drawing.FontStyle]::Bold),([System.Drawing.GraphicsUnit]::Pixel)
$g.FillRectangle($accent,17,17,222,8)
$g.DrawString('CONTROLLING',$font,[System.Drawing.Brushes]::WhiteSmoke,12,52)
$g.DrawString('COMPANY',$large,$accent,11,86)
$g.DrawString('DEAD CREW   /   08',$small,[System.Drawing.Brushes]::WhiteSmoke,16,152)
$g.SetClip([System.Drawing.Rectangle]::new(17,194,222,42))
for($x=-20;$x -lt 260;$x+=36){$g.FillPolygon($accent,[System.Drawing.Point[]]@([System.Drawing.Point]::new($x,236),[System.Drawing.Point]::new(($x+18),236),[System.Drawing.Point]::new(($x+42),194),[System.Drawing.Point]::new(($x+24),194)))}
$g.Dispose()
$icon.Save((Join-Path $PSScriptRoot 'icon.png'),[System.Drawing.Imaging.ImageFormat]::Png)
$font.Dispose(); $large.Dispose()
$small.Dispose()
$accent.Dispose()
$icon.Dispose()
$path=Join-Path $PSScriptRoot 'icon.png'
$png=[IO.File]::ReadAllBytes($path)
$clean=New-Object IO.MemoryStream
$clean.Write($png,0,8)
for($i=8;$i -lt $png.Length;){
    $length=12+[Net.IPAddress]::NetworkToHostOrder([BitConverter]::ToInt32($png,$i))
    if([Text.Encoding]::ASCII.GetString($png,$i+4,4) -in 'IHDR','IDAT','IEND'){$clean.Write($png,$i,$length)}
    $i+=$length
}
[IO.File]::WriteAllBytes($path,$clean.ToArray())
$clean.Dispose()

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
function Write-ModPackage([string]$name,[string]$docs){
    $out=Join-Path $PSScriptRoot "dist\$name.zip"
    $stream=[IO.File]::Open($out,[IO.FileMode]::Create)
    try{
        $zip=[IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Create)
        try{
            foreach($source in "dist\$name.dll","$docs\README.md","$docs\manifest.json","icon.png"){
                $entry=$zip.CreateEntry((Split-Path $source -Leaf))
                $entry.LastWriteTime=[DateTimeOffset]::new(2000,1,1,0,0,0,[TimeSpan]::Zero)
                $data=[IO.File]::ReadAllBytes((Resolve-Path $source).Path)
                $output=$entry.Open()
                try{$output.Write($data,0,$data.Length)}finally{$output.Dispose()}
            }
        }finally{$zip.Dispose()}
    }finally{$stream.Dispose()}
}
Write-ModPackage 'ControllingCompany' '.'
