# Regenerates assets\app-icon.ico from assets\app-icon.png (the raw source image).
# Run from anywhere: `powershell -NoProfile -ExecutionPolicy Bypass -File .\assets\generate-icon.ps1`
# Produces a multi-resolution (16/32/48/64/256) PNG-compressed ICO embedded as the
# ApplicationIcon of both exes and used as the installer's SetupIconFile.
Add-Type -AssemblyName System.Drawing

$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$src = Join-Path $here "app-icon.png"
$dst = Join-Path $here "app-icon.ico"
$sizes = @(16, 32, 48, 64, 256)

$source = [System.Drawing.Image]::FromFile($src)
$streams = New-Object System.Collections.Generic.List[System.Byte[]]

foreach ($s in $sizes) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)
    $g.DrawImage($source, 0, 0, $s, $s)
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $streams.Add($ms.ToArray())
    $ms.Dispose()
    $bmp.Dispose()
}
$source.Dispose()

$count = $streams.Count
$headerSize = 6 + (16 * $count)
$iconData = New-Object System.Collections.Generic.List[System.Byte]
$iconData.Add(0); $iconData.Add(0)
$iconData.Add(1); $iconData.Add(0)
$iconData.Add([byte]$count); $iconData.Add(0)

$offset = $headerSize
for ($i = 0; $i -lt $count; $i++) {
    $s = $sizes[$i]
    $png = $streams[$i]
    $dim = if ($s -ge 256) { 0 } else { $s }
    $iconData.Add([byte]$dim); $iconData.Add([byte]$dim)
    $iconData.Add(0); $iconData.Add(0)
    $iconData.Add(1); $iconData.Add(0)
    $iconData.Add(32); $iconData.Add(0)
    $iconData.Add([byte]($png.Length -band 0xFF))
    $iconData.Add([byte](($png.Length -shr 8) -band 0xFF))
    $iconData.Add([byte](($png.Length -shr 16) -band 0xFF))
    $iconData.Add([byte](($png.Length -shr 24) -band 0xFF))
    $iconData.Add([byte]($offset -band 0xFF))
    $iconData.Add([byte](($offset -shr 8) -band 0xFF))
    $iconData.Add([byte](($offset -shr 16) -band 0xFF))
    $iconData.Add([byte](($offset -shr 24) -band 0xFF))
    $offset += $png.Length
}
foreach ($png in $streams) {
    $iconData.AddRange([byte[]]$png)
}

[System.IO.File]::WriteAllBytes($dst, $iconData.ToArray())
Write-Output "Regenerated $dst ($count sizes)"
