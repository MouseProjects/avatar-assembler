# Makes the files the installer needs (launcher exe, wizard pictures). Run before compiling Installer\Mouseembler.iss.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$build = Join-Path $root 'build'
New-Item -ItemType Directory -Force $build | Out-Null
Add-Type -AssemblyName System.Drawing

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $csc /nologo /target:winexe "/out:$build\Mouseembler.exe" "/win32icon:$root\App\Mouseembler.ico" /r:System.Windows.Forms.dll "$root\Installer\MouseemblerLauncher.cs"
if ($LASTEXITCODE -ne 0) { throw 'Launcher did not compile' }

# Flat purple panels with the mouse picture, for the installer's side and header images.
$src = [System.Drawing.Image]::FromFile("$root\App\Assets\icon.png")
foreach ($spec in @(@('wizard-large.bmp', 410, 797, 300), @('wizard-small.bmp', 138, 140, 120))) {
    $bmp = New-Object System.Drawing.Bitmap $spec[1], $spec[2]
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    # The app's colours: dark purple, the picture in a lavender frame, a yellow highlight bar.
    $g.Clear([System.Drawing.Color]::FromArgb(74, 44, 122)); $g.InterpolationMode = 'HighQualityBicubic'
    $s = $spec[3]; $x = [int](($spec[1] - $s) / 2); $y = [int](($spec[2] - $s) / 2)
    $f = [int][Math]::Max(3, $s / 50)
    $g.FillRectangle((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(185, 156, 228))), $x - $f, $y - $f, $s + 2 * $f, $s + 2 * $f)
    $g.DrawImage($src, $x, $y, $s, $s)
    $g.FillRectangle((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(242, 205, 96))), 0, $spec[2] - [int][Math]::Max(6, $spec[2] / 60), $spec[1], [int][Math]::Max(6, $spec[2] / 60))
    $g.Dispose()
    $bmp.Save((Join-Path $build $spec[0]), [System.Drawing.Imaging.ImageFormat]::Bmp); $bmp.Dispose()
}
$src.Dispose()
Write-Host "Ready in $build"
