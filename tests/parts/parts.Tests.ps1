# Checks which packages the Extra parts list offers. Run: pwsh tests/parts/parts.Tests.ps1 (Windows PowerShell works too).
$ErrorActionPreference = 'Stop'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("parts-test-" + [guid]::NewGuid().ToString('N'))
if (-not $env:APPDATA) { $env:APPDATA = $tmp; $env:LOCALAPPDATA = $tmp; $env:ProgramFiles = $tmp }
. (Join-Path $PSScriptRoot '../../App/Core.ps1')
$PartChoicesFile = Join-Path $tmp 'parts.json'
$failed = 0
function Check($what, $got, $want) { if ("$got" -ne "$want") { $script:failed++; Write-Host "FAILED ${what}: got '$got', wanted '$want'" } }
try {
    foreach ($f in 'Karin/Model/Karin_v1.2.unitypackage', 'Karin/Outfits/BunnyEarsDress.unitypackage', 'Karin/Accessories/WolfEars.zip',
        'Karin/Accessories/WolfEars.unitypackage', 'Karin/Accessories/Glasses.unitypackage', 'Karin/Hair/TwinTail.unitypackage',
        'Extras [new]/Ears/もふもふけもみみ＆しっぽ.unitypackage', 'Extras [new]/FoxTail.zip', 'Extras [new]/FoxTail_Texture.unitypackage',
        'Extras [new]/Collar.unitypackage', 'Extras [new]/readme.txt', 'Extras [new]/MarshmallowPB_v2.unitypackage', 'Extras [new]/Proj/Assets/x.txt',
        'Single/DemonHorns.unitypackage') {
        $p = Join-Path $tmp $f; New-Item -ItemType Directory -Force ([IO.Path]::GetDirectoryName($p)) | Out-Null; [IO.File]::WriteAllText($p, 'x')
    }
    $list = @(Get-PartCandidates (Join-Path $tmp 'Karin') @((Join-Path $tmp 'Extras [new]'), (Join-Path $tmp 'Single/DemonHorns.unitypackage'), (Join-Path $tmp 'gone')))
    $names = ($list | Sort-Object Name | ForEach-Object { "$($_.Name)=$($_.Slots)" }) -join ';'
    Check 'offered' $names ((@('Collar=', 'DemonHorns=horns', 'FoxTail=tail', 'TwinTail=hair', 'WolfEars=ears', 'もふもふけもみみ＆しっぽ=ears,tail') | Sort-Object { ($_ -split '=')[0] }) -join ';')
    Check 'extracted package wins over its zip' ([IO.Path]::GetExtension(($list | Where-Object Name -eq 'WolfEars').Path)) '.unitypackage'
    Check 'extra flag' (@($list | Where-Object Extra).Count) 4
    Check 'avatar folder added as an extra too: no doubles' (@(Get-PartCandidates (Join-Path $tmp 'Karin') @((Join-Path $tmp 'Karin/Accessories')) | Where-Object Name -eq 'WolfEars').Count) 1
    Check 'marshmallow not reported when there is none' $script:marshmallowSkipped 'False'
    $null = Get-PartCandidates '' @((Join-Path $tmp 'Extras [new]'))
    Check 'marshmallow reported when skipped' $script:marshmallowSkipped 'True'
    # A zip with another name than the package unpacked from it.
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    function New-Zip($path, $entries) {
        New-Item -ItemType Directory -Force (Split-Path -Parent $path) | Out-Null
        $z = [IO.Compression.ZipFile]::Open($path, 'Create')
        foreach ($n in $entries.Keys) { $s = $z.CreateEntry($n).Open(); $b = [byte[]]::new($entries[$n]); $s.Write($b, 0, $b.Length); $s.Dispose() }
        $z.Dispose()
    }
    $g = Join-Path $tmp 'Glasses'
    New-Zip (Join-Path $g 'Rimless_megane.zip') @{ 'x/Rimless glasses v2.unitypackage' = 321; 'x/Rimless_Texture.unitypackage' = 9 }
    New-Zip (Join-Path $g 'Butterfly_base.zip') @{ 'ButterflyGL.unitypackage' = 222 }
    New-Zip (Join-Path $g 'TwoThings.zip') @{ 'Rimless glasses v2.unitypackage' = 321; 'Other.unitypackage' = 5 }
    [IO.File]::WriteAllBytes((Join-Path $g 'Rimless glasses v2.unitypackage'), [byte[]]::new(321))
    [IO.File]::WriteAllBytes((Join-Path $g 'ButterflyGL.unitypackage'), [byte[]]::new(223))
    $gl = @(Get-PartCandidates '' @($g))
    Check 'zip and its unpacked package once' (($gl.Name | Sort-Object) -join ';') 'Butterfly_base;ButterflyGL;Rimless glasses v2;TwoThings'
    Check 'the zip is remembered' (($gl | Where-Object Name -eq 'Rimless glasses v2').Zips | Split-Path -Leaf) 'Rimless_megane.zip'
    # Folders that give nothing say why.
    New-Item -ItemType Directory -Force (Join-Path $tmp 'Packed'), (Join-Path $tmp 'Empty') | Out-Null
    [IO.File]::WriteAllText((Join-Path $tmp 'Packed/ears.7z'), 'x')
    $null = Get-PartCandidates '' @($g, (Join-Path $tmp 'Packed'), (Join-Path $tmp 'Empty'), (Join-Path $tmp 'gone'))
    Check 'notes' ((@($g, (Join-Path $tmp 'Packed'), (Join-Path $tmp 'Empty'), (Join-Path $tmp 'gone')) | ForEach-Object { $script:partSourceNotes[$_] }) -join '|') '|nothing usable: unpack the .7z first|no .unitypackage or .zip with a part|not found'
    Check 'nothing picked' (@(Get-PartCandidates '' @()).Count) 0
    Check 'labels' "$(Get-SlotLabel 'ears,tail')|$(Get-SlotLabel '')" 'Ears + tail|Other accessory'
    Save-PartChoices @([pscustomobject]@{ avatar = 'a'; path = 'b'; use = $true; slots = 'ears'; mode = 'replace' })
    Check 'choices kept' (@(Get-PartChoices)[0].mode) 'replace'
    # Added before there is an avatar folder, then closed, reopened, and an avatar picked.
    Save-PartChoices @([pscustomobject]@{ avatar = ''; path = 'b'; use = $true; slots = 'ears'; mode = 'add' }, [pscustomobject]@{ avatar = 'a'; path = 'b'; use = $false; slots = 'ears'; mode = 'add' }, [pscustomobject]@{ avatar = 'z'; path = 'b'; use = $false; slots = ''; mode = 'add' })
    Check 'no avatar yet: kept as they are' (@(Move-PartChoices (Get-PartChoices) '') | ForEach-Object { "$($_.avatar)/$($_.use)" }) '/True a/False z/False'
    Save-PartChoices @(Move-PartChoices (Get-PartChoices) 'a')
    Check 'the first avatar gets them' (@(Get-PartChoices) | ForEach-Object { "$($_.avatar)/$($_.path)/$($_.use)" }) 'z/b/False a/b/True'
} finally { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }
if ($failed) { Write-Host "$failed check(s) failed."; exit 1 }
Write-Host 'All part list checks passed.'
