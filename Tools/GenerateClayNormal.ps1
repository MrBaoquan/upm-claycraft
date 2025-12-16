$width = 256
$height = 256
$projectRoot = Split-Path -Parent $PSScriptRoot
$targetPath = Join-Path $projectRoot "Assets/Resources/Textures/ClayRoughNormal.png"

Add-Type -AssemblyName System.Drawing
$bitmap = New-Object System.Drawing.Bitmap($width, $height)
$random = New-Object System.Random

for ($y = 0; $y -lt $height; $y++) {
    for ($x = 0; $x -lt $width; $x++) {
        $nx = (($random.NextDouble() * 2.0) - 1.0) * 0.35
        $ny = (($random.NextDouble() * 2.0) - 1.0) * 0.35
        $nz = [Math]::Sqrt([Math]::Max(0.0001, 1.0 - ($nx * $nx + $ny * $ny)))

        $r = [int]((($nx * 0.5) + 0.5) * 255)
        $g = [int]((($ny * 0.5) + 0.5) * 255)
        $b = [int]((($nz * 0.5) + 0.5) * 255)

        $color = [System.Drawing.Color]::FromArgb(255, $r, $g, $b)
        $bitmap.SetPixel($x, $y, $color)
    }
}

$bitmap.Save($targetPath, [System.Drawing.Imaging.ImageFormat]::Png)
$bitmap.Dispose()
Write-Host "Normal map saved to $targetPath"
