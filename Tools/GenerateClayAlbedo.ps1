$width = 512
$height = 512
$packageRoot = Split-Path -Parent $PSScriptRoot
$textureDir = Join-Path $packageRoot "Assets/Resources/Textures"
if (!(Test-Path $textureDir)) {
    New-Item -ItemType Directory -Path $textureDir | Out-Null
}
$targetPath = Join-Path $textureDir "ClayBaseAlbedo.png"

Add-Type -AssemblyName System.Drawing
$bitmap = New-Object System.Drawing.Bitmap($width, $height)
$random = New-Object System.Random

$baseColor = @{ R = 0.63; G = 0.41; B = 0.28 }

for ($y = 0; $y -lt $height; $y++) {
    $v = $y / ($height - 1.0)
    for ($x = 0; $x -lt $width; $x++) {
        $u = $x / ($width - 1.0)

        $noise = (($random.NextDouble() * 2.0) - 1.0) * 0.06
        $ring = [Math]::Sin(($v * 40.0) + ($u * 6.0)) * 0.03
        $edge = (1.0 - [Math]::Pow([Math]::Abs($v - 0.5) * 2.0, 1.5)) * 0.04
        $mix = $noise + $ring + $edge

        $r = [Math]::Min([Math]::Max($baseColor.R + $mix, 0.0), 1.0)
        $g = [Math]::Min([Math]::Max($baseColor.G + ($mix * 0.8), 0.0), 1.0)
        $b = [Math]::Min([Math]::Max($baseColor.B + ($mix * 0.6), 0.0), 1.0)

        $color = [System.Drawing.Color]::FromArgb(255, [int]($r * 255), [int]($g * 255), [int]($b * 255))
        $bitmap.SetPixel($x, $y, $color)
    }
}

$bitmap.Save($targetPath, [System.Drawing.Imaging.ImageFormat]::Png)
$bitmap.Dispose()
Write-Host "Clay albedo saved to $targetPath"
