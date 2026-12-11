<#
Avatar Assembler launcher.

Pick a folder of avatar packages (a base and the outfits made for it) and the shader packages to use.
The launcher then, with no further input:
  1. makes a new Unity project from the VRChat avatar template,
  2. installs the VRChat Avatars SDK, Modular Avatar, AAO Avatar Optimizer and Meshia from the
     packages ALCOM / the VCC already downloaded (it only downloads what is not cached yet),
  3. imports the shaders, the newest base and every outfit and accessory for it,
  4. makes one scene per VRChat performance rank, measures each with the SDK and writes a report,
  5. opens the project in Unity. Log in to the VRChat SDK there and upload.

Run with no arguments for the window, or headless:
  powershell -ExecutionPolicy Bypass -File AvatarAssemblerLauncher.ps1 -Run -Assets "D:\Avatars\Karin" `
      -Shaders "D:\Shaders\Poi Pro 10.unitypackage" -ProjectsFolder "D:\Unity_Projects" [-ProjectName Karin]
#>
[CmdletBinding()]
param(
    [switch]$Run,
    [string]$Assets,
    [string[]]$Shaders = @(),
    [string]$ProjectsFolder,
    [string]$ProjectName,
    [string]$UnityPath,
    # The outfit worn in the Excellent and Good scenes (path relative to -Assets, or a file name).
    [string]$RankOutfit,
    # Set up the VRChat SDK's built-in face and eye tracking on the avatar.
    [switch]$FaceTracking,
    # Make a full set of rank scenes for every outfit (folders: <avatar>\<outfit>\<platform>).
    [switch]$AllOutfits,
    # 2 or 3 outfits (joined with |) to put on one avatar together, and the rank to aim for.
    [string]$ComboOutfits,
    [string]$ComboRank = 'Good',
    [switch]$OpenWhenDone,
    # Prints the package versions a build would install, and stops.
    [switch]$ResolveOnly
)

$ErrorActionPreference = 'Stop'
$ScriptPath = $MyInvocation.MyCommand.Path
$ScriptDir = Split-Path -Parent $ScriptPath
$PackageDir = (Resolve-Path (Join-Path $ScriptDir '..\Packages\com.miffin.avatar-assembler')).Path
$VccDir = Join-Path $env:LOCALAPPDATA 'VRChatCreatorCompanion'
$SettingsFile = Join-Path $env:APPDATA 'AvatarAssembler\launcher.json'
$RootPackages = @('com.vrchat.avatars', 'nadena.dev.modular-avatar', 'com.anatawa12.avatar-optimizer', 'com.ramtype0.meshia.mesh-simplification')

# Progress goes straight to stdout so functions can still return values.
function Write-Line([string]$text) { [Console]::Out.WriteLine($text); [Console]::Out.Flush() }
function Write-Step([string]$text) { Write-Line ("[{0:HH:mm:ss}] {1}" -f (Get-Date), $text) }

# ---------------------------------------------------------------- settings

function Get-LauncherSettings {
    $s = [ordered]@{ assetsFolder = ''; shaderPaths = @(); projectsFolder = ''; unityPath = ''; faceTracking = $false }
    if (Test-Path $SettingsFile) {
        try {
            $j = Get-Content $SettingsFile -Raw | ConvertFrom-Json
            foreach ($k in @($s.Keys)) { if ($null -ne $j.$k) { $s[$k] = $j.$k } }
        } catch { }
    }
    if (-not $s.projectsFolder) {
        try {
            $vcc = Get-Content (Join-Path $VccDir 'settings.json') -Raw | ConvertFrom-Json
            if ($vcc.defaultProjectPath) { $s.projectsFolder = Split-Path -Parent $vcc.defaultProjectPath }
        } catch { }
    }
    if (-not $s.projectsFolder) { $s.projectsFolder = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Unity Projects' }
    return $s
}

function Save-LauncherSettings($s) {
    New-Item -ItemType Directory -Force (Split-Path -Parent $SettingsFile) | Out-Null
    ($s | ConvertTo-Json) | Set-Content $SettingsFile -Encoding utf8
}

# ---------------------------------------------------------------- Unity

function Get-TemplateDir {
    $t = Join-Path $VccDir 'VRCTemplates\Avatar'
    if (-not (Test-Path (Join-Path $t 'ProjectSettings'))) {
        throw "The VRChat avatar project template was not found in $t. Open ALCOM or the VRChat Creator Companion once so it can download its templates."
    }
    return $t
}

function Find-Unity([string]$preferred) {
    if ($preferred -and (Test-Path $preferred)) { return $preferred }
    $version = ((Get-Content (Join-Path (Get-TemplateDir) 'ProjectSettings\ProjectVersion.txt')) -match 'm_EditorVersion:' |
        Select-Object -First 1) -replace '.*m_EditorVersion:\s*', ''
    $candidates = @()
    try {
        $vcc = Get-Content (Join-Path $VccDir 'settings.json') -Raw | ConvertFrom-Json
        foreach ($p in $vcc.preferredUnityEditors.PSObject.Properties) { $candidates += $p.Value }
    } catch { }
    $hubRoots = @('C:\Program Files\Unity\Hub\Editor')
    $secondary = Join-Path $env:APPDATA 'UnityHub\secondaryInstallPath.json'
    if (Test-Path $secondary) { try { $hubRoots += (Get-Content $secondary -Raw | ConvertFrom-Json) } catch { } }
    foreach ($r in $hubRoots) { if ($r) { $candidates += (Join-Path $r "$version\Editor\Unity.exe") } }
    foreach ($c in $candidates) { if ($c -and (Test-Path $c) -and ($c -match [regex]::Escape($version))) { return $c } }
    foreach ($c in $candidates) { if ($c -and (Test-Path $c)) { return $c } }
    throw "Unity $version was not found. Install it from Unity Hub (it is the version VRChat uses), or set the Unity editor path."
}

# ---------------------------------------------------------------- VPM packages (what ALCOM does)

function ConvertTo-SemVer([string]$v) {
    $v = $v.Trim().TrimStart('v')
    $pre = ''
    $i = $v.IndexOf('-'); if ($i -ge 0) { $pre = $v.Substring($i + 1); $v = $v.Substring(0, $i) }
    $i = $v.IndexOf('+'); if ($i -ge 0) { $v = $v.Substring(0, $i) }
    $parts = $v.Split('.')
    $n = @(0, 0, 0)
    for ($k = 0; $k -lt 3 -and $k -lt $parts.Length; $k++) {
        if ($parts[$k] -match '^\d+$') { $n[$k] = [int]$parts[$k] } else { $n[$k] = -1 }  # x / *
    }
    [pscustomobject]@{ Major = $n[0]; Minor = $n[1]; Patch = $n[2]; Pre = $pre; Count = $parts.Length }
}

function Compare-SemVer($a, $b) {
    foreach ($f in 'Major', 'Minor', 'Patch') { if ($a.$f -ne $b.$f) { return [Math]::Sign($a.$f - $b.$f) } }
    if ($a.Pre -eq $b.Pre) { return 0 }
    if (-not $a.Pre) { return 1 }
    if (-not $b.Pre) { return -1 }
    return [Math]::Sign([string]::CompareOrdinal($a.Pre, $b.Pre))
}

function Test-Range([string]$version, [string]$range) {
    if (-not $range -or $range.Trim() -in @('*', 'x', '')) { return $true }
    foreach ($alt in ($range -split '\|\|')) {
        $ok = $true
        foreach ($tok in ($alt.Trim() -split '\s+')) {
            if (-not $tok) { continue }
            if ($tok -match '^(>=|<=|>|<|=|\^|~)?(.+)$') { $op = $Matches[1]; $rv = $Matches[2] } else { continue }
            $v = ConvertTo-SemVer $version
            $r = ConvertTo-SemVer $rv
            $wild = ($r.Minor -lt 0) -or ($r.Patch -lt 0) -or ($r.Count -lt 3)
            if (-not $op -and $wild) { $op = '~' }
            if ($r.Minor -lt 0) { $r.Minor = 0; if ($op -eq '~') { $op = '^' } }
            if ($r.Patch -lt 0) { $r.Patch = 0 }
            $cmp = Compare-SemVer $v $r
            switch ($op) {
                '>=' { $res = $cmp -ge 0 }
                '>' { $res = $cmp -gt 0 }
                '<=' { $res = $cmp -le 0 }
                '<' { $res = $cmp -lt 0 }
                '~' { $res = ($cmp -ge 0) -and $v.Major -eq $r.Major -and $v.Minor -eq $r.Minor }
                '^' {
                    if ($r.Major -gt 0) { $res = ($cmp -ge 0) -and $v.Major -eq $r.Major }
                    else { $res = ($cmp -ge 0) -and $v.Major -eq 0 -and $v.Minor -eq $r.Minor }
                }
                default { $res = $cmp -eq 0 }
            }
            if (-not $res) { $ok = $false; break }
        }
        if ($ok) { return $true }
    }
    return $false
}

function Get-VpmIndex {
    $index = @{}
    foreach ($f in Get-ChildItem (Join-Path $VccDir 'Repos') -Filter *.json -File) {
        try { $repo = Get-Content $f.FullName -Raw -Encoding utf8 | ConvertFrom-Json } catch { continue }
        $pkgs = if ($repo.packages) { $repo.packages } elseif ($repo.repo.packages) { $repo.repo.packages } else { $null }
        if (-not $pkgs) { continue }
        foreach ($p in $pkgs.PSObject.Properties) {
            if (-not $index.ContainsKey($p.Name)) { $index[$p.Name] = @{} }
            foreach ($v in $p.Value.versions.PSObject.Properties) { $index[$p.Name][$v.Name] = $v.Value }
        }
    }
    return $index
}

function Resolve-VpmPackages($index, [string[]]$roots, [string]$unityVersion) {
    $unity = ConvertTo-SemVer (($unityVersion -split 'f')[0])
    $constraints = @{}
    for ($round = 0; $round -lt 10; $round++) {
        $chosen = [ordered]@{}
        $queue = New-Object System.Collections.Queue
        foreach ($r in $roots) { $queue.Enqueue($r) }
        while ($queue.Count -gt 0) {
            $id = $queue.Dequeue()
            if ($chosen.Contains($id)) { continue }
            if (-not $index.ContainsKey($id)) { throw "Package $id is not in any repository ALCOM knows. Add its repository in ALCOM (Settings > Packages)." }
            $pick = $index[$id].Keys |
                Where-Object { -not (ConvertTo-SemVer $_).Pre } |
                Where-Object {
                    $u = $index[$id][$_].unity
                    -not $u -or (Compare-SemVer (ConvertTo-SemVer $u) $unity) -le 0
                } |
                Where-Object { $v = $_; -not $constraints[$id] -or -not ($constraints[$id] | Where-Object { -not (Test-Range $v $_) }) } |
                Sort-Object -Property @{ Expression = { $s = ConvertTo-SemVer $_; '{0:D6}{1:D6}{2:D6}' -f $s.Major, $s.Minor, $s.Patch } } -Descending |
                Select-Object -First 1
            if (-not $pick) { throw "No version of $id fits: $($constraints[$id] -join ', ')" }
            $chosen[$id] = $pick
            $deps = $index[$id][$pick].vpmDependencies
            if ($deps) {
                foreach ($d in $deps.PSObject.Properties) {
                    if (-not $constraints.ContainsKey($d.Name)) { $constraints[$d.Name] = @() }
                    if ($constraints[$d.Name] -notcontains $d.Value) { $constraints[$d.Name] += $d.Value }
                    $queue.Enqueue($d.Name)
                }
            }
        }
        # Stable once every chosen version satisfies every constraint collected this round.
        $bad = $chosen.Keys | Where-Object { $id = $_; $constraints[$id] | Where-Object { -not (Test-Range $chosen[$id] $_) } }
        if (-not $bad) { return $chosen }
    }
    throw "Could not find package versions that fit together."
}

function Install-VpmPackage($index, [string]$id, [string]$version, [string]$projectDir) {
    $meta = $index[$id][$version]
    $cacheDir = Join-Path $VccDir "Repos\$id"
    $zip = Join-Path $cacheDir "vrc-get-$id-$version.zip"
    if (-not (Test-Path $zip)) {
        Write-Step "  downloading $id $version from $($meta.url)"
        New-Item -ItemType Directory -Force $cacheDir | Out-Null
        $tmp = "$zip.part"
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        Invoke-WebRequest -Uri $meta.url -OutFile $tmp -UseBasicParsing
        if ($meta.zipSHA256) {
            $hash = (Get-FileHash $tmp -Algorithm SHA256).Hash
            if ($hash -ne $meta.zipSHA256.ToUpperInvariant()) { Remove-Item $tmp; throw "Checksum mismatch for $id $version" }
        }
        Move-Item $tmp $zip -Force
    } else {
        Write-Step "  $id $version (from ALCOM's download cache)"
    }
    $dest = Join-Path $projectDir "Packages\$id"
    if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory($zip, $dest)
}

# ---------------------------------------------------------------- the build

function Invoke-UnityStage([string]$unity, [string]$projectDir, [string]$method, [string]$logName, [bool]$quit = $true, [int]$timeoutMinutes = 120) {
    $log = Join-Path $projectDir "Logs\$logName"
    New-Item -ItemType Directory -Force (Split-Path $log) | Out-Null
    $unityArgs = @('-batchmode', '-projectPath', "`"$projectDir`"", '-executeMethod', $method, '-logFile', "`"$log`"")
    if ($quit) { $unityArgs = @('-quit') + $unityArgs }
    $p = Start-Process $unity -ArgumentList $unityArgs -PassThru
    $deadline = (Get-Date).AddMinutes($timeoutMinutes)
    $seen = 0
    $reader = $null
    $imported = 0
    $lastAsset = ''
    $lastStatus = ''
    $readNew = {
        # Reads only what Unity added to its log since last time; the log grows to tens of MB.
        if (-not $script:aaReader -and (Test-Path $log)) {
            $fs = [IO.File]::Open($log, 'Open', 'Read', 'ReadWrite, Delete')
            $script:aaReader = New-Object IO.StreamReader($fs)
        }
        $r = $script:aaReader
        if (-not $r) { return }
        while ($null -ne ($line = $r.ReadLine())) {
            if ($line -match '^\[Avatar Assembler\] (.*)$') { Write-Step ("  " + $Matches[1]) }
            elseif ($line -match '^Start importing (.+?) using Guid') { $script:aaImported++; $script:aaLast = $Matches[1] }
            elseif ($line -match 'Compiling|Reloading assemblies|script compilation') { $script:aaLast = 'compiling scripts' }
        }
    }
    $script:aaReader = $null; $script:aaImported = 0; $script:aaLast = ''
    $started = Get-Date
    while (-not $p.HasExited) {
        Start-Sleep -Seconds 2
        if ((Get-Date) -gt $deadline) { Stop-Process -Id $p.Id -Force; throw "Unity took longer than $timeoutMinutes minutes and was stopped. See $log" }
        & $readNew
        $last = $script:aaLast
        if ($last.Length -gt 70) { $last = '...' + $last.Substring($last.Length - 67) }
        $status = "@@STATUS Unity working {0:mm\:ss} | {1:N0} files imported | {2}" -f ((Get-Date) - $started), $script:aaImported, $last
        if ($status -ne $lastStatus) { Write-Line $status; $lastStatus = $status }
    }
    $p.WaitForExit()
    Start-Sleep -Milliseconds 500
    & $readNew
    if ($script:aaReader) { $script:aaReader.Dispose(); $script:aaReader = $null }
    if (Test-Path $log) {
        $errors = Select-String -Path $log -Pattern 'error CS\d+' | Select-Object -First 5
        foreach ($e in $errors) { Write-Step ("  compile error: " + $e.Line) }
    }
    if ($p.ExitCode -ne 0) {
        # Unity 2022.3 sometimes crashes while shutting down after a batch run that finished its work.
        $finished = (Test-Path $log) -and (Select-String -Path $log -SimpleMatch -Quiet -Pattern @('[Avatar Assembler] Import stage done.', '[Avatar Assembler] Report written to'))
        $failed = (Test-Path $log) -and (Select-String -Path $log -SimpleMatch -Quiet -Pattern '[Avatar Assembler] FAILED')
        if ($finished -and -not $failed) { Write-Step "  (Unity crashed while closing after finishing its work; continuing.)" }
        else { throw "Unity stopped with code $($p.ExitCode). See $log" }
    }
}

function Invoke-Build([string]$assets, [string[]]$shaders, [string]$projectsFolder, [string]$projectName, [string]$unityPath, [string]$rankOutfit, [bool]$faceTracking = $false, [bool]$allOutfits = $false, [string[]]$comboOutfits = @(), [string]$comboRank = 'Good') {
    if (-not (Test-Path $assets)) { throw "Avatar assets folder not found: $assets" }
    if (-not $projectName) { $projectName = (Split-Path -Leaf $assets.TrimEnd('\')) -replace '[^\w\-]', '' }
    $projectDir = Join-Path $projectsFolder $projectName
    $unity = Find-Unity $unityPath
    $template = Get-TemplateDir
    $unityVersion = ((Get-Content (Join-Path $template 'ProjectSettings\ProjectVersion.txt')) -match 'm_EditorVersion:' |
        Select-Object -First 1) -replace '.*m_EditorVersion:\s*', ''
    Write-Step "Unity $unityVersion at $unity"

    if (Test-Path (Join-Path $projectDir 'ProjectSettings')) {
        Write-Step "Project $projectDir already exists; updating it."
    } else {
        Write-Step "Creating project $projectDir from the VRChat avatar template"
        New-Item -ItemType Directory -Force $projectDir | Out-Null
        foreach ($d in 'Assets', 'Packages', 'ProjectSettings') {
            Copy-Item (Join-Path $template $d) (Join-Path $projectDir $d) -Recurse -Force
        }
    }

    Write-Step "Resolving VRChat SDK, Modular Avatar, AAO and Meshia"
    $index = Get-VpmIndex
    $chosen = Resolve-VpmPackages $index $RootPackages $unityVersion
    foreach ($id in $chosen.Keys) { Install-VpmPackage $index $id $chosen[$id] $projectDir }

    $vpm = [ordered]@{ dependencies = [ordered]@{}; locked = [ordered]@{} }
    foreach ($id in $RootPackages) { $vpm.dependencies[$id] = [ordered]@{ version = $chosen[$id] } }
    foreach ($id in $chosen.Keys) {
        $deps = [ordered]@{}
        $d = $index[$id][$chosen[$id]].vpmDependencies
        if ($d) { foreach ($p in $d.PSObject.Properties) { $deps[$p.Name] = $p.Value } }
        $vpm.locked[$id] = [ordered]@{ version = $chosen[$id]; dependencies = $deps }
    }
    ($vpm | ConvertTo-Json -Depth 6) | Set-Content (Join-Path $projectDir 'Packages\vpm-manifest.json') -Encoding utf8

    $manifestPath = Join-Path $projectDir 'Packages\manifest.json'
    $manifest = Get-Content $manifestPath -Raw | ConvertFrom-Json
    $ref = 'file:' + ($PackageDir -replace '\\', '/')
    $manifest.dependencies | Add-Member -NotePropertyName 'com.miffin.avatar-assembler' -NotePropertyValue $ref -Force
    ($manifest | ConvertTo-Json -Depth 6) | Set-Content $manifestPath -Encoding utf8
    Write-Step "Added the Avatar Assembler package ($ref)"

    $aaDir = Join-Path $projectDir 'AvatarAssembler'
    New-Item -ItemType Directory -Force $aaDir | Out-Null
    Remove-Item (Join-Path $aaDir 'report.txt') -ErrorAction SilentlyContinue
    $config = [ordered]@{
        assetsFolder = $assets
        shaderPaths  = @($shaders | Where-Object { $_ -and $_.Trim() })
        ranks        = @('Excellent', 'Good', 'Medium', 'Poor', 'Full')
        openRank     = 'Good'
        rankOutfit   = $rankOutfit
        faceTracking = $faceTracking
        allOutfits   = $allOutfits
        comboOutfits = @($comboOutfits | Where-Object { $_ })
        comboRank    = $comboRank
    }
    if (@($comboOutfits | Where-Object { $_ }).Count -ge 2) { Write-Step "Combined outfits ($comboRank target): $($comboOutfits -join ' + ')" }
    if ($allOutfits) { Write-Step "All outfits: every outfit gets its own folder with a scene for each rank" }
    elseif ($rankOutfit) { Write-Step "Excellent and Good scenes will wear: $rankOutfit" }
    if ($faceTracking) { Write-Step "Face and eye tracking: on (VRChat SDK built-in Face Tracking)" }
    ($config | ConvertTo-Json) | Set-Content (Join-Path $aaDir 'autobuild.json') -Encoding utf8

    Write-Step "Step 1 of 2: importing shaders and avatar packages (Unity runs in the background; this takes a while)"
    Invoke-UnityStage $unity $projectDir 'Miffin.AvatarAssembler.AutoBuild.ImportStage' 'avatar-assembler-import.log' $false 60
    Write-Step "Step 2 of 2: building one scene per performance rank and measuring each"
    Invoke-UnityStage $unity $projectDir 'Miffin.AvatarAssembler.AutoBuild.GenerateStage' 'avatar-assembler-generate.log'

    $report = Join-Path $aaDir 'report.txt'
    if (Test-Path $report) {
        Write-Line ''
        Get-Content $report -Encoding utf8 | ForEach-Object { Write-Line $_ }
    }
    Write-Step "Done. Project: $projectDir"
    return @{ ProjectDir = $projectDir; Unity = $unity }
}

# Outfit packages in the avatar folder, for the Excellent / Good picker. A zip and the package extracted
# from it are listed once (the extracted one, which is what gets imported).
function Get-OutfitCandidates([string]$assets) {
    if (-not $assets -or -not (Test-Path $assets)) { return @() }
    $root = (Resolve-Path $assets).Path.TrimEnd('\')
    $files = Get-ChildItem $root -Recurse -File -Include *.unitypackage, *.zip -ErrorAction SilentlyContinue |
        Where-Object {
            $rel = $_.FullName.Substring($root.Length).ToLowerInvariant()
            ($rel -match 'outfit|oufit|clothes|clothing|costume|衣装') -and ($rel -notmatch 'psd|material|texture|matpack|poi\.|poiyomi|liltoon')
        }
    $byStem = @{}
    foreach ($f in $files) {
        $stem = ($f.BaseName.ToLowerInvariant() -replace '^\d+\.\s*', '')
        if (-not $byStem.ContainsKey($stem) -or $f.Extension -eq '.unitypackage') { $byStem[$stem] = $f }
    }
    # Drop a zip when a loose package's name is part of the zip's name (e.g. Gothic_Punk_K_V1.1.0.zip and
    # Gothic_Punk_K.unitypackage).
    $loose = @($byStem.Values | Where-Object { $_.Extension -eq '.unitypackage' } | ForEach-Object { $_.BaseName.ToLowerInvariant() -replace '[^a-z0-9]', '' })
    $keep = foreach ($f in $byStem.Values) {
        if ($f.Extension -eq '.unitypackage') { $f; continue }
        $stem = $f.BaseName.ToLowerInvariant() -replace '[^a-z0-9]', ''
        $covered = $false
        foreach ($l in $loose) { if ($stem.Contains($l) -or $l.Contains($stem)) { $covered = $true; break } }
        if (-not $covered) { $f }
    }
    $keep | Sort-Object FullName | ForEach-Object { $_.FullName.Substring($root.Length + 1) }
}

function Get-UnityForProject([string]$projectDir) {
    $want = [IO.Path]::GetFullPath($projectDir).TrimEnd('\')
    Get-CimInstance Win32_Process -Filter "Name='Unity.exe'" -ErrorAction SilentlyContinue | Where-Object {
        $_.CommandLine -and $_.CommandLine.IndexOf($want, [StringComparison]::OrdinalIgnoreCase) -ge 0
    }
}

function Open-Project([string]$unity, [string]$projectDir) {
    # The build's own Unity (batch mode) can take a moment to let go of the project after it finishes;
    # opening it before then makes the editor wait or complain that the project is already open.
    $deadline = (Get-Date).AddSeconds(90)
    while ((Get-Date) -lt $deadline -and (Get-UnityForProject $projectDir | Where-Object { $_.CommandLine -match '-batchmode' })) {
        Start-Sleep -Milliseconds 500
        try { [System.Windows.Forms.Application]::DoEvents() } catch { }
    }
    $open = Get-UnityForProject $projectDir | Where-Object { $_.CommandLine -notmatch '-batchmode' } | Select-Object -First 1
    if ($open) {
        # Already open in an editor: bring that window to the front instead of starting a second one.
        try { (New-Object -ComObject WScript.Shell).AppActivate([int]$open.ProcessId) | Out-Null } catch { }
        return
    }
    $lock = Join-Path $projectDir 'Temp\UnityLockfile'
    if (Test-Path $lock) { try { Remove-Item $lock -Force -ErrorAction Stop } catch { } }
    Start-Process $unity -ArgumentList @('-projectPath', "`"$projectDir`"") | Out-Null
}

# ---------------------------------------------------------------- headless

if ($ResolveOnly) {
    $v = ((Get-Content (Join-Path (Get-TemplateDir) 'ProjectSettings\ProjectVersion.txt')) -match 'm_EditorVersion:' | Select-Object -First 1) -replace '.*m_EditorVersion:\s*', ''
    $chosen = Resolve-VpmPackages (Get-VpmIndex) $RootPackages $v
    foreach ($k in $chosen.Keys) { Write-Line "$k $($chosen[$k])" }
    exit 0
}

if ($Run) {
    [Console]::OutputEncoding = [Text.Encoding]::UTF8
    # The window passes several shader paths as one "a|b|c" argument.
    $Shaders = @($Shaders | ForEach-Object { $_ -split '\|' } | Where-Object { $_ })
    $s = Get-LauncherSettings
    if (-not $ProjectsFolder) { $ProjectsFolder = $s.projectsFolder }
    try {
        $r = Invoke-Build $Assets $Shaders $ProjectsFolder $ProjectName $UnityPath $RankOutfit $FaceTracking.IsPresent $AllOutfits.IsPresent @(if ($ComboOutfits) { $ComboOutfits -split '\|' }) $ComboRank
        if ($OpenWhenDone) { Open-Project $r.Unity $r.ProjectDir }
        exit 0
    } catch {
        Write-Line ("FAILED: " + $_.Exception.Message)
        exit 1
    }
}

# ---------------------------------------------------------------- window

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
[System.Windows.Forms.Application]::EnableVisualStyles()

$settings = Get-LauncherSettings
$form = New-Object System.Windows.Forms.Form
$form.Text = 'Avatar Assembler'
$form.Size = New-Object System.Drawing.Size(840, [Math]::Min(980, [System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea.Height - 20))
$form.AutoScroll = $true
$form.StartPosition = 'CenterScreen'
$form.Font = New-Object System.Drawing.Font('Segoe UI', 9)

$y = 12
function Add-Label([string]$text) {
    $l = New-Object System.Windows.Forms.Label
    $l.Text = $text; $l.Location = New-Object System.Drawing.Point(12, $script:y); $l.AutoSize = $true
    $form.Controls.Add($l); $script:y += 20
}
function Add-PathRow([string]$value, [scriptblock]$browse) {
    $t = New-Object System.Windows.Forms.TextBox
    $t.Location = New-Object System.Drawing.Point(12, $script:y); $t.Width = 680; $t.Text = $value
    $t.Anchor = 'Top,Left,Right'
    $b = New-Object System.Windows.Forms.Button
    $b.Text = 'Browse...'; $b.Location = New-Object System.Drawing.Point(700, ($script:y - 1)); $b.Width = 90
    $b.Anchor = 'Top,Right'
    $b.Add_Click({ & $browse $t }.GetNewClosure())
    $form.Controls.Add($t); $form.Controls.Add($b); $script:y += 34
    return $t
}
$pickFolder = {
    param($box)
    $d = New-Object System.Windows.Forms.FolderBrowserDialog
    if ($box.Text -and (Test-Path $box.Text)) { $d.SelectedPath = $box.Text }
    if ($d.ShowDialog() -eq 'OK') { $box.Text = $d.SelectedPath }
}

Add-Label 'Avatar assets folder (a base avatar and the outfits for it; .unitypackage or .zip, subfolders included)'
$assetsBox = Add-PathRow $settings.assetsFolder $pickFolder

Add-Label 'Shaders to use, one per line (a .unitypackage, or a folder of them), e.g. Poiyomi'
$shaderBox = New-Object System.Windows.Forms.TextBox
$shaderBox.Multiline = $true; $shaderBox.ScrollBars = 'Vertical'
$shaderBox.Location = New-Object System.Drawing.Point(12, $y); $shaderBox.Size = New-Object System.Drawing.Size(680, 60)
$shaderBox.Anchor = 'Top,Left,Right'
$shaderBox.Text = (@($settings.shaderPaths) -join "`r`n")
$addFile = New-Object System.Windows.Forms.Button
$addFile.Text = 'Add file...'; $addFile.Location = New-Object System.Drawing.Point(700, $y); $addFile.Width = 90; $addFile.Anchor = 'Top,Right'
$addFile.Add_Click({
    $d = New-Object System.Windows.Forms.OpenFileDialog
    $d.Filter = 'Unity packages (*.unitypackage)|*.unitypackage'
    if ($d.ShowDialog() -eq 'OK') { $shaderBox.AppendText(($(if ($shaderBox.Text) { "`r`n" } else { '' })) + $d.FileName) }
})
$addFolder = New-Object System.Windows.Forms.Button
$addFolder.Text = 'Add folder...'; $addFolder.Location = New-Object System.Drawing.Point(700, ($y + 30)); $addFolder.Width = 90; $addFolder.Anchor = 'Top,Right'
$addFolder.Add_Click({
    $d = New-Object System.Windows.Forms.FolderBrowserDialog
    if ($d.ShowDialog() -eq 'OK') { $shaderBox.AppendText(($(if ($shaderBox.Text) { "`r`n" } else { '' })) + $d.SelectedPath) }
})
$form.Controls.AddRange(@($shaderBox, $addFile, $addFolder)); $y += 70

Add-Label 'Folder for new Unity projects'
$projectsBox = Add-PathRow $settings.projectsFolder $pickFolder

Add-Label 'Project name (made from the avatar folder name if left empty)'
$nameBox = New-Object System.Windows.Forms.TextBox
$nameBox.Location = New-Object System.Drawing.Point(12, $y); $nameBox.Width = 300
$form.Controls.Add($nameBox); $y += 34
Add-Label 'Outfit for the Excellent and Good scenes (worn all the time there; the base''s own clothes are removed), or All outfits'
$outfitBox = New-Object System.Windows.Forms.ComboBox
$outfitBox.DropDownStyle = 'DropDownList'
$outfitBox.Location = New-Object System.Drawing.Point(12, $y); $outfitBox.Width = 680; $outfitBox.Anchor = 'Top,Left,Right'
$form.Controls.Add($outfitBox); $y += 34
$faceBox = New-Object System.Windows.Forms.CheckBox
$faceBox.Text = 'Set up face and eye tracking (VRChat SDK built-in Face Tracking: picks the face mesh and fills the tracking keys)'
$faceBox.Location = New-Object System.Drawing.Point(12, $y); $faceBox.Size = New-Object System.Drawing.Size(778, 22); $faceBox.Anchor = 'Top,Left,Right'
$faceBox.Checked = [bool]$settings.faceTracking
$form.Controls.Add($faceBox); $y += 30
Add-Label 'Combined outfits (optional): tick 2 or 3 outfits to put on one avatar together, switched in the menu'
$comboList = New-Object System.Windows.Forms.CheckedListBox
$comboList.CheckOnClick = $true
$comboList.Location = New-Object System.Drawing.Point(12, $y); $comboList.Size = New-Object System.Drawing.Size(560, 96); $comboList.Anchor = 'Top,Left,Right'
$form.Controls.Add($comboList)
$comboRankLabel = New-Object System.Windows.Forms.Label
$comboRankLabel.Text = 'Aim for rank'; $comboRankLabel.Location = New-Object System.Drawing.Point(584, ($y + 2)); $comboRankLabel.AutoSize = $true; $comboRankLabel.Anchor = 'Top,Right'
$form.Controls.Add($comboRankLabel)
$comboRankBox = New-Object System.Windows.Forms.ComboBox
$comboRankBox.DropDownStyle = 'DropDownList'; $comboRankBox.Location = New-Object System.Drawing.Point(584, ($y + 22)); $comboRankBox.Width = 120; $comboRankBox.Anchor = 'Top,Right'
foreach ($r in 'Excellent', 'Good', 'Medium', 'Poor') { [void]$comboRankBox.Items.Add($r) }
$comboRankBox.SelectedItem = 'Good'
$form.Controls.Add($comboRankBox)
$comboWarn = New-Object System.Windows.Forms.Label
$comboWarn.Location = New-Object System.Drawing.Point(584, ($y + 50)); $comboWarn.Size = New-Object System.Drawing.Size(206, 46); $comboWarn.Anchor = 'Top,Right'
$comboWarn.Text = 'It may not reach this rank: VRChat counts hidden outfits too. It is optimised as close as it can get.'
$form.Controls.Add($comboWarn)
$comboList.Add_ItemCheck({
    param($s, $e)
    if ($e.NewValue -eq 'Checked' -and $comboList.CheckedItems.Count -ge 3) {
        $e.NewValue = 'Unchecked'
        [System.Windows.Forms.MessageBox]::Show('Pick up to 3 outfits to combine.', 'Avatar Assembler') | Out-Null
    }
})
$y += 104
$firstOutfitLabel = '(the first outfit found)'
$allOutfitsLabel = '(All outfits: a scene for every rank of every outfit, one folder per outfit)'
function Update-OutfitList {
    $outfitBox.Items.Clear()
    [void]$outfitBox.Items.Add($firstOutfitLabel)
    [void]$outfitBox.Items.Add($allOutfitsLabel)
    $comboList.Items.Clear()
    foreach ($o in (Get-OutfitCandidates $assetsBox.Text)) { [void]$outfitBox.Items.Add($o); [void]$comboList.Items.Add($o) }
    $outfitBox.SelectedIndex = 0
}
$assetsBox.Add_TextChanged({
    if ($assetsBox.Text) { $nameBox.Text = (Split-Path -Leaf $assetsBox.Text.TrimEnd('\')) -replace '[^\w\-]', '' }
    if ($assetsBox.Text -and (Test-Path $assetsBox.Text)) { Update-OutfitList }
})
Update-OutfitList

Add-Label 'Unity editor (found automatically)'
$unityGuess = try { Find-Unity $settings.unityPath } catch { '' }
$unityBox = Add-PathRow $unityGuess {
    param($box)
    $d = New-Object System.Windows.Forms.OpenFileDialog
    $d.Filter = 'Unity.exe|Unity.exe'
    if ($d.ShowDialog() -eq 'OK') { $box.Text = $d.FileName }
}

$buildBtn = New-Object System.Windows.Forms.Button
$buildBtn.Text = 'Build avatar project'; $buildBtn.Location = New-Object System.Drawing.Point(12, $y); $buildBtn.Size = New-Object System.Drawing.Size(180, 32)
$openBtn = New-Object System.Windows.Forms.Button
$openBtn.Text = 'Open in Unity'; $openBtn.Location = New-Object System.Drawing.Point(200, $y); $openBtn.Size = New-Object System.Drawing.Size(140, 32)
$openBtn.Enabled = $false
$form.Controls.AddRange(@($buildBtn, $openBtn)); $y += 42

# Overall progress and a live line from Unity, so it is clear the build has not frozen.
$progress = New-Object System.Windows.Forms.ProgressBar
$progress.Location = New-Object System.Drawing.Point(12, $y); $progress.Size = New-Object System.Drawing.Size(778, 18)
$progress.Anchor = 'Top,Left,Right'; $progress.Minimum = 0; $progress.Maximum = 100
$form.Controls.Add($progress); $y += 24
$stepLabel = New-Object System.Windows.Forms.Label
$stepLabel.Location = New-Object System.Drawing.Point(12, $y); $stepLabel.Size = New-Object System.Drawing.Size(778, 18)
$stepLabel.Anchor = 'Top,Left,Right'; $stepLabel.Text = 'Ready.'
$form.Controls.Add($stepLabel); $y += 20
$liveLabel = New-Object System.Windows.Forms.Label
$liveLabel.Location = New-Object System.Drawing.Point(12, $y); $liveLabel.Size = New-Object System.Drawing.Size(778, 18)
$liveLabel.Anchor = 'Top,Left,Right'; $liveLabel.Text = ''
$form.Controls.Add($liveLabel); $y += 26
$script:buildStarted = $null
$script:ranksDone = 0
$script:scenesTotal = 5

# Maps log lines to overall progress: setup 0-10%, imports 10-70%, scenes 70-100%.
function Update-Progress([string]$line) {
    $pct = $null
    if ($line -match 'Resolving VRChat SDK') { $pct = 3; $stepLabel.Text = 'Installing the VRChat SDK, Modular Avatar, AAO and Meshia' }
    elseif ($line -match 'Step 1 of 2') { $pct = 10; $stepLabel.Text = 'Step 1 of 2: starting Unity and scanning the avatar folder' }
    elseif ($line -match 'Importing (\d+)/(\d+): (.*)$') {
        $pct = 10 + [int](60 * ([int]$Matches[1] - 1) / [int]$Matches[2])
        $stepLabel.Text = "Step 1 of 2: importing package $($Matches[1]) of $($Matches[2]): $($Matches[3])"
    }
    elseif ($line -match 'Building (\d+) scene') { $script:scenesTotal = [Math]::Max(1, [int]$Matches[1]) }
    elseif ($line -match 'Step 2 of 2') { $pct = 70; $script:ranksDone = 0; $stepLabel.Text = 'Step 2 of 2: building the rank scenes' }
    elseif ($line -match '\] (Excellent|Good|Medium|Poor|Full) Ok: Placed base') { $stepLabel.Text = "Step 2 of 2: building the $($Matches[1]) scene ($($script:ranksDone + 1) of $($script:scenesTotal))" }
    elseif ($line -match 'RESULT (.+?)\s+Assets/') {
        $script:ranksDone++
        $pct = 70 + [int](30 * $script:ranksDone / $script:scenesTotal)
        $stepLabel.Text = "Step 2 of 2: $($Matches[1]) scene measured ($($script:ranksDone) of $($script:scenesTotal))"
    }
    elseif ($line -match '^\[\d\d:\d\d:\d\d\] Done\.') { $pct = 100; $stepLabel.Text = 'Done.' }
    if ($null -ne $pct) { $progress.Value = [Math]::Max($progress.Value, [Math]::Min(100, $pct)) }
}

$logBox = New-Object System.Windows.Forms.TextBox
$logBox.Multiline = $true; $logBox.ReadOnly = $true; $logBox.ScrollBars = 'Both'; $logBox.WordWrap = $false
$logBox.Font = New-Object System.Drawing.Font('Consolas', 9)
$logBox.Location = New-Object System.Drawing.Point(12, $y)
$logBox.Size = New-Object System.Drawing.Size(778, [Math]::Max(200, (940 - $y - 40)))
$logBox.Anchor = 'Top,Left,Right'
$form.Controls.Add($logBox)

$script:worker = $null
$script:logFile = $null
$script:logSeen = 0
$script:lastProject = $null
$timer = New-Object System.Windows.Forms.Timer
$timer.Interval = 1000
$timer.Add_Tick({
    if ($script:logFile -and (Test-Path $script:logFile)) {
        $lines = @(Get-Content $script:logFile -Encoding utf8 -ErrorAction SilentlyContinue)
        for ($i = $script:logSeen; $i -lt $lines.Count; $i++) {
            $line = $lines[$i]
            if ($line.StartsWith('@@STATUS ')) { $liveLabel.Text = $line.Substring(9); continue }
            $logBox.AppendText($line + "`r`n")
            Update-Progress $line
        }
        $script:logSeen = $lines.Count
    }
    if ($script:worker -and $script:worker.HasExited) {
        $script:worker.WaitForExit()
        $ok = $script:worker.ExitCode -eq 0
        # Fallback: the worker prints "Done. Project:" as its last line when the build succeeded.
        if (-not $ok -and $null -eq $script:worker.ExitCode -and (Test-Path $script:logFile)) {
            $ok = [bool](Select-String -Path $script:logFile -SimpleMatch -Quiet -Pattern '] Done. Project:')
        }
        $script:worker = $null
        $timer.Stop()
        $buildBtn.Enabled = $true
        $openBtn.Enabled = $ok
        $mins = if ($script:buildStarted) { [int]((Get-Date) - $script:buildStarted).TotalMinutes } else { 0 }
        if ($ok) { $progress.Value = 100; $stepLabel.Text = "Done in $mins min." } else { $stepLabel.Text = "Stopped after $mins min. See the log below." }
        $liveLabel.Text = ''
        if ($ok) {
            $stepLabel.Text = "Done in $mins min. Opening the project in Unity..."
            $logBox.AppendText("`r`nAll done. Opening the project in Unity (the Unity window takes a minute or two to appear).`r`n")
            Open-Project $unityBox.Text $script:lastProject
            $stepLabel.Text = "Done in $mins min. Unity is opening the project."
            $logBox.AppendText("Log in to the VRChat SDK (VRChat SDK > Show Control Panel), pick a scene and upload.`r`n")
        } else {
            $logBox.AppendText("`r`nThe build stopped. The lines above say why.`r`n")
        }
    }
})

$buildBtn.Add_Click({
    if (-not $assetsBox.Text -or -not (Test-Path $assetsBox.Text)) {
        [System.Windows.Forms.MessageBox]::Show('Pick the folder that holds the avatar packages first.', 'Avatar Assembler') | Out-Null
        return
    }
    $shaderList = @($shaderBox.Lines | Where-Object { $_.Trim() })
    Save-LauncherSettings ([ordered]@{
        assetsFolder = $assetsBox.Text; shaderPaths = $shaderList; projectsFolder = $projectsBox.Text; unityPath = $unityBox.Text; faceTracking = $faceBox.Checked })

    $name = if ($nameBox.Text) { $nameBox.Text } else { (Split-Path -Leaf $assetsBox.Text.TrimEnd('\')) -replace '[^\w\-]', '' }
    $script:lastProject = Join-Path $projectsBox.Text $name
    $script:logFile = Join-Path $env:TEMP ("AvatarAssembler-{0:yyyyMMdd-HHmmss}.log" -f (Get-Date))
    $script:logSeen = 0
    $logBox.Clear()
    $progress.Value = 0
    $stepLabel.Text = 'Starting...'
    $liveLabel.Text = ''
    $script:buildStarted = Get-Date

    $argsList = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$ScriptPath`"", '-Run',
        '-Assets', "`"$($assetsBox.Text)`"", '-ProjectsFolder', "`"$($projectsBox.Text)`"", '-ProjectName', "`"$name`"",
        '-UnityPath', "`"$($unityBox.Text)`"")
    if ($shaderList.Count -gt 0) { $argsList += '-Shaders'; $argsList += "`"$($shaderList -join '|')`"" }
    if ($outfitBox.SelectedItem -eq $allOutfitsLabel) { $argsList += '-AllOutfits' }
    elseif ($outfitBox.SelectedItem -and $outfitBox.SelectedItem -ne $firstOutfitLabel) { $argsList += '-RankOutfit'; $argsList += "`"$($outfitBox.SelectedItem)`"" }
    if ($faceBox.Checked) { $argsList += '-FaceTracking' }
    if ($comboList.CheckedItems.Count -eq 1) {
        [System.Windows.Forms.MessageBox]::Show('Tick at least 2 outfits to combine, or none.', 'Avatar Assembler') | Out-Null
        return
    }
    if ($comboList.CheckedItems.Count -ge 2) {
        $argsList += '-ComboOutfits'; $argsList += "`"$(@($comboList.CheckedItems) -join '|')`""
        $argsList += '-ComboRank'; $argsList += [string]$comboRankBox.SelectedItem
    }

    $script:worker = Start-Process powershell.exe -ArgumentList $argsList -WindowStyle Hidden -PassThru `
        -RedirectStandardOutput $script:logFile -RedirectStandardError ($script:logFile + '.err')
    # Touch the handle now: without it, a process started with -PassThru reports no exit code once it ends.
    $null = $script:worker.Handle
    $buildBtn.Enabled = $false
    $openBtn.Enabled = $false
    $timer.Start()
})

$openBtn.Add_Click({
    if ($script:lastProject) { Open-Project $unityBox.Text $script:lastProject }
})

# ---------------------------------------------------------------- follow the Windows theme

function Get-WindowsTheme {
    $dark = $false
    try {
        $v = Get-ItemPropertyValue 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize' -Name AppsUseLightTheme -ErrorAction Stop
        $dark = ($v -eq 0)
    } catch { }
    # Accent colour is stored as 0xAABBGGRR.
    $accent = [System.Drawing.Color]::FromArgb(0, 120, 212)
    try {
        $a = [int64](Get-ItemPropertyValue 'HKCU:\Software\Microsoft\Windows\DWM' -Name AccentColor -ErrorAction Stop) -band 0xFFFFFFFF
        $accent = [System.Drawing.Color]::FromArgb([int]($a -band 0xFF), [int](($a -shr 8) -band 0xFF), [int](($a -shr 16) -band 0xFF))
    } catch { }
    if ($dark) {
        return @{ Dark = $true; Back = [System.Drawing.Color]::FromArgb(32, 32, 32); Field = [System.Drawing.Color]::FromArgb(45, 45, 45)
                  Text = [System.Drawing.Color]::FromArgb(240, 240, 240); Muted = [System.Drawing.Color]::FromArgb(190, 190, 190); Accent = $accent }
    }
    return @{ Dark = $false; Back = [System.Drawing.SystemColors]::Control; Field = [System.Drawing.SystemColors]::Window
              Text = [System.Drawing.SystemColors]::ControlText; Muted = [System.Drawing.Color]::FromArgb(70, 70, 70); Accent = $accent }
}

Add-Type -Namespace AvatarAssembler -Name Dwm -MemberDefinition @'
[DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
'@

function Set-Theme {
    $t = Get-WindowsTheme
    $form.BackColor = $t.Back
    $form.ForeColor = $t.Text
    foreach ($c in $form.Controls) {
        switch ($c.GetType().Name) {
            'Label' { $c.ForeColor = $t.Muted }
            'CheckBox' { $c.ForeColor = $t.Text }
            'CheckedListBox' { $c.BackColor = $t.Field; $c.ForeColor = $t.Text }
            { $_ -in 'TextBox', 'ComboBox' } {
                $c.BackColor = $t.Field; $c.ForeColor = $t.Text
                if ($c -is [System.Windows.Forms.TextBox]) { $c.BorderStyle = 'FixedSingle' }
                if ($c -is [System.Windows.Forms.ComboBox]) { $c.FlatStyle = 'Flat' }
            }
            'Button' {
                $c.FlatStyle = 'Flat'
                $c.FlatAppearance.BorderColor = $t.Accent
                if ($c -eq $buildBtn) { $c.BackColor = $t.Accent; $c.ForeColor = [System.Drawing.Color]::White }
                else { $c.BackColor = $t.Field; $c.ForeColor = $t.Text }
            }
        }
    }
    if ($form.IsHandleCreated) {
        # Dark title bar on Windows 10 20H1+ and Windows 11 (attribute 20; 19 on older builds).
        $on = [int]$t.Dark
        if ([AvatarAssembler.Dwm]::DwmSetWindowAttribute($form.Handle, 20, [ref]$on, 4) -ne 0) {
            [void][AvatarAssembler.Dwm]::DwmSetWindowAttribute($form.Handle, 19, [ref]$on, 4)
        }
    }
}

$form.Add_HandleCreated({ Set-Theme })
# Switch live when the person changes light/dark mode or the accent colour in Windows Settings.
$script:themeKey = ''
$themeTimer = New-Object System.Windows.Forms.Timer
$themeTimer.Interval = 2000
$themeTimer.Add_Tick({
    $t = Get-WindowsTheme
    $key = "$($t.Dark)/$($t.Accent.ToArgb())"
    if ($key -ne $script:themeKey) { $script:themeKey = $key; Set-Theme }
})
$themeTimer.Start()
Set-Theme

[void]$form.ShowDialog()
