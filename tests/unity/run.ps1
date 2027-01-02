param([Parameter(Mandatory)]$Clone,[Parameter(Mandatory)]$Commit,[Parameter(Mandatory)]$ProjectsFolder,[Parameter(Mandatory)]$ProjectName,
  [Parameter(Mandatory)]$Assets,[Parameter(Mandatory)]$Out,[Parameter(Mandatory)]$Python,[string]$More='',[string[]]$Folders=@($Assets),   # the folders hash.py was given for before.txt
  [string]$Ranks='Excellent,Good,Poor,Full',
  # Unity's command line tool. An AI agent may start Unity only through it, never Unity.exe directly.
  [Parameter(Mandatory)]$UnityCli)
$proj=Join-Path $ProjectsFolder $ProjectName
# -ceq: Unity Hub's helper is called unity.exe. Unity or Mouseembler builds that this script did not start. Always wrapped in @(): a single result has no Count in PowerShell 5.1.
function Others { $all=@(Get-CimInstance Win32_Process); $up=@{}; foreach($q in $all){ $up[[int]$q.ProcessId]=[int]$q.ParentProcessId }
  @($all | ? { $_.Name -ceq 'Unity.exe' -or ($_.Name -eq 'powershell.exe' -and $_.CommandLine -match 'Mouseembler\.ps1.* -Run ') } | ? { $x=[int]$_.ProcessId; $mine=$false; for($i=0;$i -lt 12 -and $x;$i++){ if($x -eq $PID){ $mine=$true; break }; $x=$up[$x] }; -not $mine }) }
function Show($o){ $o | % { "  $($_.ProcessId) $($_.CreationDate) $($_.CommandLine -replace '(-(?:accessToken|hubSessionId)\s+)\S+','$1<removed>')" } }
function WaitLogged($p){ while(-not $p.WaitForExit(60000)){ $x=@(Others); if($x.Count){ "[$(Get-Date -f HH:mm:ss)] ALSO RUNNING ($($x.Count)):"; Show $x } } }
$at=(git -C $Clone log -1 --format=%h); if($at -ne $Commit -or (git -C $Clone status --short)){ "clone is at $at or changed"; exit 6 }
if(-not (Test-Path "$PSScriptRoot\before.txt")){ 'no fingerprint yet: run hash.py first'; exit 7 }
$env:BC_POINTS="$Out\points"; $env:BC_RANKS=$Ranks; New-Item -ItemType Directory -Force $env:BC_POINTS,$Out | Out-Null
$env:MOUSEEMBLER_KEEP_BLENDER='1'; $env:MOUSEEMBLER_UNITY_CLI=$UnityCli
. "$Clone\App\Core.ps1"   # for Remove-UnityToken
$a="-NoProfile -ExecutionPolicy Bypass -File `"$Clone\App\Mouseembler.ps1`" -Run -Assets `"$Assets`" -ProjectsFolder `"$ProjectsFolder`" -ProjectName $ProjectName -Ranks $Ranks $More"
$o=@(Others); if($o.Count){ 'NOT STARTED, something else is running:'; Show $o; exit 5 }
$b=Start-Process powershell.exe -ArgumentList $a -PassThru -NoNewWindow -RedirectStandardOutput "$Out\build.log" -RedirectStandardError "$Out\build.err"; $null=$b.Handle
"[$(Get-Date -f HH:mm:ss)] build started, PID $($b.Id)"
Start-Sleep 15; $o=@(Others); if($o.Count){ 'SECOND LOOK: something else started too:'; Show $o }
WaitLogged $b; $env:MOUSEEMBLER_KEEP_BLENDER=$null
Get-Content "$Out\build.log" -Encoding UTF8 | ? { $_ -notmatch '^@@STATUS|\(already downloaded\)' }; Get-Content "$Out\build.err"
"[$(Get-Date -f HH:mm:ss)] BUILD EXIT $($b.ExitCode)"; if($b.ExitCode -ne 0){ exit 1 }
'COMPILE:'; Select-String "$proj\Logs\avatar-assembler-*.log" -Pattern '(error|warning) CS\d+' | % { "$($_.Filename): $($_.Line)" } | Select -Unique -First 20; 'COMPILE END'
'REPORT:'; Get-Content "$proj\AvatarAssembler\report.txt" -Encoding UTF8; 'REPORT END'
New-Item -ItemType Directory -Force "$proj\Assets\Editor" | Out-Null; Copy-Item "$PSScriptRoot\BlenderCheck*.cs" "$proj\Assets\Editor\"
$code=9
for($try=1;$try -le 2;$try++){
  $o=@(Others); for($w=0;$w -lt 60 -and $o.Count;$w++){ if($w -eq 0){ 'waiting before the pictures for:'; Show $o }; Start-Sleep 10; $o=@(Others) }
  if($o.Count){ 'PICTURES NOT MADE, something else is still running'; break }
  $p=Start-Process $UnityCli -PassThru -NoNewWindow -RedirectStandardOutput "$Out\snapshot.cli.txt" -RedirectStandardError "$Out\snapshot.cli.err" -ArgumentList "run `"$proj`" --non-interactive --timeout 7200 -- -executeMethod BlenderCheckSnapshot.Run -bcOut `"$Out`" -logFile `"$Out\snapshot.log`""
  $null=$p.Handle; "[$(Get-Date -f HH:mm:ss)] pictures try $try PID $($p.Id)"; WaitLogged $p; $code=$p.ExitCode; Remove-UnityToken "$Out\snapshot.log","$Out\snapshot.cli.txt","$Out\snapshot.cli.err"; "EXIT $code (the tool's own code)"
  if($code -eq 0 -and -not (Select-String "$Out\snapshot.log" -Pattern '[BC] DONE' -SimpleMatch -Quiet)){ $code=8; 'pictures did not finish' }
  if($code -eq 0 -or (Select-String "$Out\snapshot.log" -Pattern 'error CS' -Quiet)){ break }
  # On UNITYVM the first try always failed on Unity's script cache.
  if(Select-String "$Out\snapshot.log" -Pattern 'Tundra build failed' -Quiet){ Move-Item "$proj\Library\Bee" "$proj\Library\Bee_old_$(Get-Date -f HHmmss)" } }
"UNITY FREE $(Get-Date -f HH:mm:ss)"
Remove-Item "$proj\Assets\Editor\BlenderCheck*.cs","$proj\Assets\Editor\BlenderCheck*.cs.meta" -ErrorAction SilentlyContinue
if(Test-Path "$Out\snapshot.log"){ Select-String "$Out\snapshot.log" -Pattern '^\[BC\]|error CS|^\w*Exception' | % Line | Select -Unique -First 500 }
"pictures: $(@(Get-ChildItem $Out -Filter *.png).Count)"
& $Python -I "$PSScriptRoot\hash.py" "$Out\after.txt" $Folders
& $Python -I "$PSScriptRoot\cmp.py" "$PSScriptRoot\before.txt" "$Out\after.txt"
exit $code
