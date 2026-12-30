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
    Check 'nothing picked' (@(Get-PartCandidates '' @()).Count) 0
    Check 'labels' "$(Get-SlotLabel 'ears,tail')|$(Get-SlotLabel '')" 'Ears + tail|Other accessory'
    Save-PartChoices @([pscustomobject]@{ avatar = 'a'; path = 'b'; use = $true; slots = 'ears'; mode = 'replace' })
    Check 'choices kept' (@(Get-PartChoices)[0].mode) 'replace'
} finally { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }
if ($failed) { Write-Host "$failed check(s) failed."; exit 1 }
Write-Host 'All part list checks passed.'
