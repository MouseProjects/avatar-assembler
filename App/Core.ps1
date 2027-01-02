<#
Miffin's Avatar Mouseembler: everything except the window.
Dot-sourced by Mouseembler.ps1. Works on any Windows PC with Unity: the VRChat SDK, Modular Avatar,
AAO Avatar Optimizer and Meshia are downloaded from their own package repositories (the same ones
ALCOM / the VCC use); neither ALCOM nor the VCC is needed.
#>

$AppName = "Miffin's Avatar Mouseembler"
$AppId = 'Miffin.Mouseembler'
$GitHubRepo = 'MouseProjects/avatar-assembler'
$AppRoot = Split-Path -Parent $PSScriptRoot
$AppVersion = try { (Get-Content (Join-Path $AppRoot 'VERSION') -ErrorAction Stop | Select-Object -First 1).Trim() } catch { '0.0.0-dev' }
$PackageDir = Join-Path $AppRoot 'Packages\com.miffin.avatar-assembler'
$DataDir = Join-Path $env:LOCALAPPDATA 'Mouseembler'
$SettingsFile = Join-Path $env:APPDATA 'Mouseembler\settings.json'
$OldSettingsFile = Join-Path $env:APPDATA 'AvatarAssembler\launcher.json'
$VccDir = Join-Path $env:LOCALAPPDATA 'VRChatCreatorCompanion'

# The Unity version VRChat uses, and its changeset (needed to install it through Unity Hub).
$UnityVersion = '2022.3.22f1'
$UnityChangeset = '887be4894c44'
$HubExe = Join-Path $env:ProgramFiles 'Unity Hub\Unity Hub.exe'
$HubInstallerUrl = 'https://public-cdn.cloud.unity3d.com/hub/prod/UnityHubSetup.exe'

$RootPackages = @('com.vrchat.avatars', 'nadena.dev.modular-avatar', 'com.anatawa12.avatar-optimizer', 'com.ramtype0.meshia.mesh-simplification')
$VpmRepos = [ordered]@{
    'vrchat-official' = 'https://packages.vrchat.com/official?download'
    'nadena'          = 'https://vpm.nadena.dev/vpm.json'
    'anatawa12'       = 'https://vpm.anatawa12.com/vpm.json'
    'ramtype0'        = 'https://ramtype0.github.io/VpmRepository/index.json'
    'poiyomi'         = 'https://poiyomi.github.io/vpm/index.json'
    'lilxyzw'         = 'https://lilxyzw.github.io/vpm-repos/vpm.json'
}

# UniVRM (VRM export), from the VRM Consortium's own GitHub repository. Newest release by default; this
# tested version is used when GitHub can't be reached. To pin one, set packageVersions."com.vrmc.univrm" in settings.json.
$UniVrmRepo = 'vrm-c/UniVRM'
$UniVrmFallback = '0.131.5'
$UniVrmPackages = [ordered]@{ 'UniGLTF' = 'com.vrmc.gltf'; 'VRM' = 'com.vrmc.univrm'; 'VRM10' = 'com.vrmc.vrm' }
# Blender does the triangle reduction (Packages\com.miffin.avatar-assembler\Blender~\optimize_avatar.py), without
# a window. An installed Blender 5.2 or newer is used; otherwise this portable copy is downloaded once, from blender.org.
$BlenderVersion = '5.2.6'
$BlenderMinimum = '5.2.0'
$BlenderSite = 'https://download.blender.org/release'
# The apps a VRM can be made for (Mouseembler's tick boxes), and the VRM version each one reads.
$VrmAppInfo = [ordered]@{
    'vseeface'  = @{ Label = 'VSeeFace'; Detail = 'VRM 0.x, with perfect sync when the face has ARKit shapes' }
    'companion' = @{ Label = 'AI companion app'; Detail = 'VRM 1.0 (switch to 0.x in Settings if it needs that)' }
}

# The free shaders Mouseembler can add by itself (from their own VPM repositories). Paid ones, such as
# Poiyomi Pro, are .unitypackage files the person adds in Settings. A project gets exactly one shader.
$FreeShaders = [ordered]@{
    'poiyomi-toon' = @{ Label = 'Poiyomi Toon (free)'; Package = 'com.poiyomi.toon'; Family = 'poiyomi' }
    'liltoon'      = @{ Label = 'lilToon (free)'; Package = 'jp.lilxyzw.liltoon'; Family = 'liltoon' }
}

# Poiyomi Pro is paid, so it is never downloaded or bundled: the person points Mouseembler at the folder with their
# own copy (settings.poiyomiProFolder), and its newest .unitypackage is imported.
$PoiyomiPro = 'poiyomi-pro'

# The looks offered next to the shader. Each one is a preset the shader's authors ship inside the shader itself;
# keep the keys in step with ShaderPresets.cs in the Unity package.
$ShaderPresets = @{
    'liltoon' = [ordered]@{
        'original'     = 'As the creators made it'
        'lil-anime'    = 'Anime (hard shadows; outlines in Full)'
        'lil-illust'   = 'Illustration (soft shadows; thin outlines in Full)'
        'lil-outline'  = 'Soft with outlines (outlines in Full)'
        'lil-standard' = 'Standard (soft, adds no outlines)'
    }
    'poiyomi' = [ordered]@{
        'original' = 'As the creators made it'
        'poi-lil'  = 'lilToon style (best match for Booth avatars)'
        'poi-toon' = 'QuickToon (soft toon shadows)'
        'poi-cel'  = 'QuickCel (crisp but subtle shadows)'
        'poi-flat' = 'QuickFlat (even, no shadows)'
    }
}

# True for the path of a Poiyomi Pro package, as older versions kept it in the paid shaders list.
function Test-PoiyomiProName([string]$path) { [IO.Path]::GetFileName($path) -match 'poi.*pro' -and $path -match '\.unitypackage$' }

# True when a .unitypackage (a gzipped tar) holds a Poiyomi Pro shader. Reads only as far as it needs to.
function Test-PoiyomiProPackage([string]$file) {
    $fs = $null; $gz = $null
    try {
        $fs = [IO.File]::OpenRead($file)
        $gz = New-Object IO.Compression.GZipStream($fs, [IO.Compression.CompressionMode]::Decompress)
        $buf = New-Object byte[] 65536
        $read = {
            param([int]$count)
            $got = 0
            while ($got -lt $count) { $n = $gz.Read($buf, $got, $count - $got); if ($n -le 0) { break }; $got += $n }
            $got
        }
        while ((& $read 512) -eq 512 -and $buf[0] -ne 0) {
            $name = [Text.Encoding]::ASCII.GetString($buf, 0, 100).Split([char]0)[0]
            $size = [Convert]::ToInt64(([Text.Encoding]::ASCII.GetString($buf, 124, 12).Trim([char]0, ' ')), 8)
            $left = [long]([Math]::Ceiling($size / 512) * 512)
            if ($name -match '(^|/)pathname$' -and $left -gt 0 -and $left -le $buf.Length) {
                if ((& $read $left) -ne $left) { return $false }
                $path = [Text.Encoding]::UTF8.GetString($buf, 0, $size).Split("`n")[0]
                if ($path -match '(^|/)Poiyomi Pro[^/]*\.shader\s*$') { return $true }
                continue
            }
            while ($left -gt 0) {
                $want = [int][Math]::Min($left, $buf.Length)
                if ((& $read $want) -ne $want) { return $false }
                $left -= $want
            }
        }
        return $false
    } catch { return $false }
    finally { if ($gz) { $gz.Dispose() }; if ($fs) { $fs.Dispose() } }
}

# The newest Poiyomi Pro .unitypackage in a folder (subfolders included), or $null.
function Find-PoiyomiPro([string]$folder) {
    if (-not $folder -or -not (Test-Path -LiteralPath $folder -PathType Container)) { return $null }
    $files = @(Get-ChildItem -LiteralPath $folder -Recurse -File -Filter *.unitypackage -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -match 'poi' -and $_.Name -notmatch 'toon' } |
        Sort-Object @{ Descending = $true; Expression = {
            $v = [regex]::Match($_.BaseName, '\d+(\.\d+){1,3}')
            if ($v.Success) { [version]$v.Value } else { [version]'0.0' } } }, @{ Descending = $true; Expression = { $_.LastWriteTimeUtc } })
    foreach ($f in $files) { if (Test-PoiyomiProPackage $f.FullName) { return $f.FullName } }
    return $null
}

# Marshmallow PB (chest physics, by wataameya) is a paid Booth asset. Mouseembler never ships or downloads it: the
# person points at their own copy, and the build imports it from there. The link is where it is sold.
$MarshmallowUrl = 'https://booth.pm/ja/items/4511536'
$MarshmallowName = 'marshmallow|marshmello|mashumaro|ましゅまろ|マシュマロ'

function Get-ShaderFamily([string]$choice) {
    if ($FreeShaders.Contains($choice)) { return $FreeShaders[$choice].Family }
    $n = [IO.Path]::GetFileName($choice).ToLowerInvariant()
    if ($n -match 'poiyomi|poi pro|poi toon|^poi_') { return 'poiyomi' }
    if ($n -match 'liltoon|lilxyzw') { return 'liltoon' }
    return ''
}

function Get-ShaderLabel([string]$choice) {
    if ($FreeShaders.Contains($choice)) { return $FreeShaders[$choice].Label }
    if ($choice -eq $PoiyomiPro) { return 'Poiyomi Pro (paid, your own copy)' }
    return [IO.Path]::GetFileNameWithoutExtension($choice)
}

# Deletes a shader family's folders under the project's Assets (for example Assets\_PoiyomiShaders or Assets\lilToon):
# only folders named after the shader that hold .shader files. Done before Unity opens the project, so two copies of
# one shader never meet (they would stop the project's scripts from compiling).
function Remove-ShaderFolders([string]$projectDir, [string]$family) {
    $assets = Join-Path $projectDir 'Assets'
    if (-not $family -or -not (Test-Path $assets)) { return @() }
    $removed = @()
    $dirs = Get-ChildItem $assets -Directory -Recurse -Depth 2 -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -match [regex]::Escape($family) } | Sort-Object { $_.FullName.Length }
    foreach ($d in $dirs) {
        if (-not (Test-Path $d.FullName)) { continue }   # inside a folder already removed
        if (-not (Get-ChildItem $d.FullName -Recurse -Filter *.shader -File -ErrorAction SilentlyContinue | Select-Object -First 1)) { continue }
        Remove-Item $d.FullName -Recurse -Force
        Remove-Item "$($d.FullName).meta" -Force -ErrorAction SilentlyContinue
        $removed += $d.FullName.Substring($projectDir.Length + 1)
    }
    return $removed
}

# The shader a project was built with (recorded after its first build), or $null for a new project.
function Get-ProjectShader([string]$projectDir) {
    $file = Join-Path $projectDir 'AvatarAssembler\shader.json'
    if (-not (Test-Path $file)) { return $null }
    try { $p = Get-Content $file -Raw -Encoding utf8 | ConvertFrom-Json } catch { return $null }
    # Projects built before Poiyomi Pro had its own entry stored the package's path.
    if ($p -and (Test-PoiyomiProName ([string]$p.choice))) { $p.choice = $PoiyomiPro }
    return $p
}

[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

# Progress goes straight to stdout so functions can still return values.
function Write-Line([string]$text) { [Console]::Out.WriteLine($text); [Console]::Out.Flush() }
function Write-Step([string]$text) { Write-Line ("[{0:HH:mm:ss}] {1}" -f (Get-Date), $text) }

# ---------------------------------------------------------------- settings

function Get-AppSettings {
    $s = [ordered]@{
        assetsFolder = ''; shaderPaths = @(); projectsFolder = ''; unityPath = ''; faceTracking = $false
        theme = 'system'; autoUpdate = $true; platforms = @('vrchat-pc'); setupDone = $false; skippedVersion = ''
        packageVersions = @{}; addToVcc = $false; defaultShader = 'poiyomi-toon'; textureLimits = $true
        poiyomiProFolder = ''; shaderPresets = @{}
        ranks = @('Excellent', 'Good', 'Medium', 'Poor', 'Full')
        extraPartPaths = @()
        vrmApps = @(); vrmCompanionVersion = '1.0'; vrmAuthor = ''
        useBlender = $true; blenderPath = ''
        marshmallow = $false; marshmallowPath = ''
    }
    $file = if (Test-Path $SettingsFile) { $SettingsFile } elseif (Test-Path $OldSettingsFile) { $OldSettingsFile } else { $null }
    if ($file) {
        try {
            $j = Get-Content $file -Raw -Encoding utf8 | ConvertFrom-Json
            foreach ($k in @($s.Keys)) { if ($null -ne $j.$k) { $s[$k] = $j.$k } }
        } catch { }
    }
    # Pinned package versions: id -> version ('' or missing = newest compatible).
    $pins = @{}
    if ($s.packageVersions) { foreach ($p in $s.packageVersions.PSObject.Properties) { if ($p.Name -notin 'Keys', 'Values', 'Count', 'IsReadOnly', 'IsFixedSize', 'SyncRoot', 'IsSynchronized') { $pins[$p.Name] = [string]$p.Value } } }
    if ($s.packageVersions -is [hashtable]) { $pins = $s.packageVersions }
    $s.packageVersions = $pins
    # The look last picked for each shader family.
    $looks = @{}
    foreach ($fam in $ShaderPresets.Keys) { $looks[$fam] = if ($s.shaderPresets.$fam) { [string]$s.shaderPresets.$fam } else { 'original' } }
    $s.shaderPresets = $looks
    # Older versions listed the Poiyomi Pro package under the paid shaders.
    $oldPro = @($s.shaderPaths | Where-Object { $_ -and (Test-PoiyomiProName $_) })
    if ($oldPro.Count) {
        if (-not $s.poiyomiProFolder) { $s.poiyomiProFolder = [IO.Path]::GetDirectoryName($oldPro[0]) }
        $s.shaderPaths = @($s.shaderPaths | Where-Object { $_ -and -not (Test-PoiyomiProName $_) })
        if (Test-PoiyomiProName ([string]$s.defaultShader)) { $s.defaultShader = $PoiyomiPro }
    }
    # The installer's "check for updates" tick, until the person changes it in the app.
    if (-not (Test-Path $SettingsFile)) {
        try { $s.autoUpdate = [bool](Get-ItemPropertyValue 'HKCU:\Software\Mouseembler' -Name AutoUpdate -ErrorAction Stop) } catch { }
    }
    if (-not $s.projectsFolder) {
        try {
            $vcc = Get-Content (Join-Path $VccDir 'settings.json') -Raw | ConvertFrom-Json
            if ($vcc.defaultProjectPath) { $s.projectsFolder = Split-Path -Parent $vcc.defaultProjectPath }
        } catch { }
    }
    if (-not $s.projectsFolder) { $s.projectsFolder = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Mouseembler Projects' }
    return $s
}

function Save-AppSettings($s) {
    New-Item -ItemType Directory -Force (Split-Path -Parent $SettingsFile) | Out-Null
    ($s | ConvertTo-Json -Depth 4) | Set-Content $SettingsFile -Encoding utf8
}

# ---------------------------------------------------------------- Unity

function Get-UnityCandidates {
    $c = New-Object System.Collections.Generic.List[string]
    $roots = @((Join-Path $env:ProgramFiles 'Unity\Hub\Editor'))
    $secondary = Join-Path $env:APPDATA 'UnityHub\secondaryInstallPath.json'
    if (Test-Path $secondary) { try { $p = (Get-Content $secondary -Raw | ConvertFrom-Json); if ($p) { $roots += $p } } catch { } }
    foreach ($r in $roots) { if ($r) { $c.Add((Join-Path $r "$UnityVersion\Editor\Unity.exe")) } }
    try {
        $vcc = Get-Content (Join-Path $VccDir 'settings.json') -Raw | ConvertFrom-Json
        foreach ($p in $vcc.preferredUnityEditors.PSObject.Properties) { $c.Add($p.Value) }
        foreach ($e in $vcc.unityEditors) { $c.Add($e) }
    } catch { }
    # Editors Unity Hub knows about, wherever they were installed.
    $editorsJson = Join-Path $env:APPDATA 'UnityHub\editors-v2.json'
    if (Test-Path $editorsJson) {
        try { foreach ($e in (Get-Content $editorsJson -Raw | ConvertFrom-Json).data) { if ($e.location) { $c.Add(@($e.location)[0]) } } } catch { }
    }
    foreach ($r in $roots) { if ($r -and (Test-Path $r)) { Get-ChildItem $r -Directory -ErrorAction SilentlyContinue | ForEach-Object { $c.Add((Join-Path $_.FullName 'Editor\Unity.exe')) } } }
    $c | Where-Object { $_ -and (Test-Path $_) } | Select-Object -Unique
}

function Get-UnityExeVersion([string]$exe) {
    try { ((Get-Item $exe).VersionInfo.ProductVersion -split '_')[0] } catch { '' }
}

function Find-Unity([string]$preferred) {
    if ($preferred -and (Test-Path $preferred)) { return $preferred }
    $all = @(Get-UnityCandidates)
    $exact = $all | Where-Object { (Get-UnityExeVersion $_) -eq $UnityVersion } | Select-Object -First 1
    if ($exact) { return $exact }
    throw "Unity $UnityVersion (the version VRChat uses) was not found. Install it from Settings > Unity, or pick Unity.exe there."
}

function Test-UnityLicense {
    # Personal licences from Unity Hub (new licensing client) or a classic .ulf licence file.
    $paths = @(
        (Join-Path $env:LOCALAPPDATA 'Unity\licenses'),
        (Join-Path $env:ProgramData 'Unity\Unity_lic.ulf'),
        (Join-Path $env:ProgramData 'Unity\licenses')
    )
    foreach ($p in $paths) {
        if (Test-Path $p -PathType Leaf) { return $true }
        if ((Test-Path $p) -and (Get-ChildItem $p -File -ErrorAction SilentlyContinue | Select-Object -First 1)) { return $true }
    }
    return $false
}

function Install-UnityEditor([string[]]$platforms) {
    if (-not (Test-Path $HubExe)) {
        Write-Step "Downloading Unity Hub"
        New-Item -ItemType Directory -Force $DataDir | Out-Null
        $setup = Join-Path $DataDir 'UnityHubSetup.exe'
        Invoke-WebRequest $HubInstallerUrl -OutFile $setup -UseBasicParsing
        Write-Step "Installing Unity Hub (Windows may ask for permission)"
        $p = Start-Process $setup -ArgumentList '/S' -Verb RunAs -PassThru -Wait
        if (-not (Test-Path $HubExe)) { throw "Unity Hub did not install (code $($p.ExitCode))." }
    }
    $hubArgs = @('--', '--headless', 'install', '--version', $UnityVersion, '--changeset', $UnityChangeset)
    if ($platforms -contains 'vrchat-quest') { $hubArgs += @('--module', 'android', '--childModules') }
    Write-Step "Installing Unity $UnityVersion with Unity Hub$(if ($platforms -contains 'vrchat-quest') { ' (with Android support for Quest)' }). This downloads several GB and can take a while."
    $log = Join-Path $DataDir 'unity-install.log'
    $p = Start-Process $HubExe -ArgumentList $hubArgs -PassThru -WindowStyle Hidden -RedirectStandardOutput $log
    $null = $p.Handle
    $seen = 0
    while (-not $p.HasExited) {
        Start-Sleep -Seconds 3
        if (Test-Path $log) {
            $lines = @(Get-Content $log -ErrorAction SilentlyContinue)
            for ($i = $seen; $i -lt $lines.Count; $i++) { if ($lines[$i].Trim()) { Write-Line ("@@STATUS " + $lines[$i].Trim()) } }
            $seen = $lines.Count
        }
    }
    $exe = try { Find-Unity '' } catch { $null }
    if (-not $exe) { throw "Unity Hub finished (code $($p.ExitCode)) but Unity $UnityVersion is not there. See $log" }
    Write-Step "Unity $UnityVersion installed: $exe"
    Write-Line "@@UNITY $exe"
}

# ---------------------------------------------------------------- Blender

# "5.2.3" from "Blender 5.2.3 LTS", or '' when the file is not a Blender that runs.
function Get-BlenderExeVersion([string]$exe) {
    $ErrorActionPreference = 'Continue'   # Windows PowerShell turns a program's warnings into errors otherwise
    try {
        foreach ($line in @(& $exe --background --version 2>$null)) { if ("$line" -match '^Blender (\d+\.\d+(\.\d+)?)') { return $Matches[1] } }
    } catch { }
    return ''
}

function Test-BlenderVersion([string]$version) {
    if (-not $version) { return $false }
    $v = ConvertTo-SemVer $version
    return ((Compare-SemVer $v (ConvertTo-SemVer $BlenderMinimum)) -ge 0) -and $v.Major -eq (ConvertTo-SemVer $BlenderMinimum).Major
}

function Get-BlenderCandidates {
    $c = New-Object System.Collections.Generic.List[string]
    $c.Add((Join-Path $DataDir "blender\blender-$BlenderVersion-windows-x64\blender.exe"))
    # The version Mouseembler is tested with first, then the newest.
    $found = Get-ChildItem (Join-Path $env:ProgramFiles 'Blender Foundation') -Directory -ErrorAction SilentlyContinue |
        Sort-Object @{ Expression = { $_.Name -like '*5.2*' }; Descending = $true }, @{ Expression = 'Name'; Descending = $true }
    foreach ($d in $found) { $c.Add((Join-Path $d.FullName 'blender.exe')) }
    foreach ($key in 'HKCU:\Software\Valve\Steam', 'HKLM:\SOFTWARE\WOW6432Node\Valve\Steam') {
        $p = Get-ItemProperty $key -ErrorAction SilentlyContinue
        foreach ($dir in $p.SteamPath, $p.InstallPath) { if ($dir) { $c.Add((Join-Path $dir 'steamapps\common\Blender\blender.exe')) } }
    }
    $c | Where-Object { $_ -and (Test-Path $_) } | Select-Object -Unique
}

# A Blender that can do the reduction, or $null.
function Find-Blender([string]$preferred) {
    foreach ($exe in @($preferred) + @(Get-BlenderCandidates)) {
        if ($exe -and (Test-Path $exe) -and (Test-BlenderVersion (Get-BlenderExeVersion $exe))) { return $exe }
    }
    return $null
}

# Blender's own portable zip, checked against blender.org's checksum and unpacked next to Mouseembler's other
# downloads. Nothing is installed in Windows, and a Blender the person has is not touched.
function Install-Blender {
    $dir = Join-Path $DataDir 'blender'
    New-Item -ItemType Directory -Force $dir | Out-Null
    $name = "blender-$BlenderVersion-windows-x64"
    $folder = "$BlenderSite/Blender$(($BlenderVersion -split '\.')[0..1] -join '.')"
    $zip = Join-Path $dir "$name.zip"
    Write-Step "  downloading Blender $BlenderVersion from blender.org (one time, about 400 MB)"
    $sums = (Invoke-WebRequest "$folder/blender-$BlenderVersion.sha256" -UseBasicParsing -UserAgent "Mouseembler/$AppVersion" -TimeoutSec 60).Content
    if ($sums -is [byte[]]) { $sums = [Text.Encoding]::ASCII.GetString($sums) }
    $line = @($sums -split "`n" | Where-Object { $_ -match "\s\*?$([regex]::Escape($name))\.zip\s*$" })[0]
    if (-not $line) { throw "blender.org lists no checksum for $name.zip" }
    $want = ($line.Trim() -split '\s+')[0]
    # Windows PowerShell's progress bar makes a big download many times slower.
    $ProgressPreference = 'SilentlyContinue'
    Invoke-WebRequest "$folder/$name.zip" -OutFile $zip -UseBasicParsing -UserAgent "Mouseembler/$AppVersion"
    if ((Get-FileHash $zip -Algorithm SHA256).Hash -ne $want) { Remove-Item $zip -Force; throw 'The Blender download is damaged (checksum mismatch).' }
    # Unpacked under a temporary name first, so a build that is stopped halfway never leaves half a Blender.
    $part = Join-Path $dir "$name.part"
    if (Test-Path $part) { Remove-Item $part -Recurse -Force }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory($zip, $part)
    $dest = Join-Path $dir $name
    if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }
    Move-Item (Join-Path $part $name) $dest
    Remove-Item $part -Recurse -Force
    Remove-Item $zip -Force
    return (Join-Path $dest 'blender.exe')
}

# The Blender this build uses, or '' (then Meshia reduces the triangles inside Unity, as before 1.7).
function Get-BuildBlender($s, [string[]]$ranks) {
    if (-not $s.useBlender) { Write-Step 'Blender optimisation: off (Settings > Blender)'; return '' }
    if (@($ranks).Count -and -not @($ranks | Where-Object { $_ -ne 'Full' }).Count) { return '' }   # the Full scene is not reduced
    try {
        $exe = Find-Blender ([string]$s.blenderPath)
        if (-not $exe) {
            Write-Step "No Blender $(($BlenderMinimum -split '\.')[0..1] -join '.') or newer on this PC; getting one for the triangle reduction"
            $exe = Install-Blender
            if (-not (Test-BlenderVersion (Get-BlenderExeVersion $exe))) { throw 'The downloaded Blender does not start on this PC.' }
        }
        Write-Step "Blender $(Get-BlenderExeVersion $exe) at $exe"
        return $exe
    } catch {
        Write-Step "  Blender is not available ($($_.Exception.Message)). Unity (Meshia) reduces the triangles instead."
        return ''
    }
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

function Get-VpmIndex([switch]$PreferCache) {
    # The package listings from each package's own repository, cached so a build still works offline.
    $index = @{}
    $cache = Join-Path $DataDir 'vpm'
    New-Item -ItemType Directory -Force $cache | Out-Null
    foreach ($name in $VpmRepos.Keys) {
        $file = Join-Path $cache "$name.json"
        try {
            if ($PreferCache -and (Test-Path $file)) { throw 'cached' }
            Invoke-WebRequest $VpmRepos[$name] -OutFile "$file.part" -UseBasicParsing -UserAgent "Mouseembler/$AppVersion" -TimeoutSec 60
            Move-Item "$file.part" $file -Force
        } catch {
            if ($PreferCache -and (Test-Path $file)) { }
            elseif (Test-Path $file) { Write-Step "  $name repository unreachable; using the copy from $((Get-Item $file).LastWriteTime.ToString('d MMM'))" }
            else { throw "Could not download the $name package list ($($VpmRepos[$name])): $($_.Exception.Message)" }
        }
        try { $repo = Get-Content $file -Raw -Encoding utf8 | ConvertFrom-Json } catch { continue }
        $pkgs = if ($repo.packages) { $repo.packages } elseif ($repo.repo.packages) { $repo.repo.packages } else { $null }
        if (-not $pkgs) { continue }
        foreach ($p in $pkgs.PSObject.Properties) {
            if (-not $index.ContainsKey($p.Name)) { $index[$p.Name] = @{} }
            foreach ($v in $p.Value.versions.PSObject.Properties) { $index[$p.Name][$v.Name] = $v.Value }
        }
    }
    return $index
}

# Versions of a package that work with the VRChat Unity version, newest first (for the version pickers).
function Get-CompatibleVersions($index, [string]$id) {
    if (-not $index.ContainsKey($id)) { return @() }
    $unity = ConvertTo-SemVer (($UnityVersion -split 'f')[0])
    $index[$id].Keys |
        Where-Object { -not (ConvertTo-SemVer $_).Pre } |
        Where-Object { $u = $index[$id][$_].unity; -not $u -or (Compare-SemVer (ConvertTo-SemVer $u) $unity) -le 0 } |
        Sort-Object -Property @{ Expression = { $s = ConvertTo-SemVer $_; '{0:D6}{1:D6}{2:D6}' -f $s.Major, $s.Minor, $s.Patch } } -Descending
}

function Resolve-VpmPackages($index, [string[]]$roots, [string]$unityVersion, $pins = @{}) {
    $unity = ConvertTo-SemVer (($unityVersion -split 'f')[0])
    $constraints = @{}
    # A pinned version is an exact requirement; anything not pinned gets the newest version that fits.
    foreach ($id in @($pins.Keys)) { if ($pins[$id]) { $constraints[$id] = @([string]$pins[$id]) } }
    for ($round = 0; $round -lt 10; $round++) {
        $chosen = [ordered]@{}
        $queue = New-Object System.Collections.Queue
        foreach ($r in $roots) { $queue.Enqueue($r) }
        while ($queue.Count -gt 0) {
            $id = $queue.Dequeue()
            if ($chosen.Contains($id)) { continue }
            if (-not $index.ContainsKey($id)) { throw "Package $id is not in any of the package repositories." }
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
        $bad = $chosen.Keys | Where-Object { $id = $_; $constraints[$id] | Where-Object { -not (Test-Range $chosen[$id] $_) } }
        if (-not $bad) { return $chosen }
    }
    throw "Could not find package versions that fit together."
}

function Install-VpmPackage($index, [string]$id, [string]$version, [string]$projectDir) {
    $meta = $index[$id][$version]
    $cacheDir = Join-Path $DataDir "vpm\packages"
    New-Item -ItemType Directory -Force $cacheDir | Out-Null
    $zip = Join-Path $cacheDir "$id-$version.zip"
    $alcomZip = Join-Path $VccDir "Repos\$id\vrc-get-$id-$version.zip"
    if (Test-Path $zip) {
        Write-Step "  $id $version (already downloaded)"
    } elseif (Test-Path $alcomZip) {
        Copy-Item $alcomZip $zip
        Write-Step "  $id $version (copied from ALCOM's download cache)"
    } else {
        Write-Step "  downloading $id $version"
        $tmp = "$zip.part"
        Invoke-WebRequest -Uri $meta.url -OutFile $tmp -UseBasicParsing -UserAgent "Mouseembler/$AppVersion"
        if ($meta.zipSHA256) {
            $hash = (Get-FileHash $tmp -Algorithm SHA256).Hash
            if ($hash -ne $meta.zipSHA256.ToUpperInvariant()) { Remove-Item $tmp; throw "Checksum mismatch for $id $version" }
        }
        Move-Item $tmp $zip -Force
    }
    $dest = Join-Path $projectDir "Packages\$id"
    if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory($zip, $dest)
}

# UniVRM's three UPM packages, taken from the release's source zip on GitHub and embedded in the project
# (no git needed on the PC). The zip is cached, so other projects reuse it.
function Get-UniVrmVersion($pins) {
    if ($pins -and $pins['com.vrmc.univrm']) { return [string]$pins['com.vrmc.univrm'] }
    try {
        $headers = @{ 'User-Agent' = "Mouseembler/$AppVersion"; 'Accept' = 'application/vnd.github+json' }
        $r = Invoke-RestMethod "https://api.github.com/repos/$UniVrmRepo/releases/latest" -Headers $headers -TimeoutSec 20
        $v = ([string]$r.tag_name).TrimStart('v')
        if ($v -match '^\d+\.\d+\.\d+$') { return $v }
    } catch { Write-Step "  Could not check for the newest UniVRM ($($_.Exception.Message)); using $UniVrmFallback." }
    return $UniVrmFallback
}

function Install-UniVrm([string]$projectDir, $pins) {
    $version = Get-UniVrmVersion $pins
    $installed = Join-Path $projectDir 'Packages\com.vrmc.univrm\package.json'
    if ((Test-Path $installed) -and ((Get-Content $installed -Raw | ConvertFrom-Json).version -eq $version)) {
        Write-Step "  UniVRM $version (already in the project)"
        return $version
    }
    $cacheDir = Join-Path $DataDir 'univrm'
    New-Item -ItemType Directory -Force $cacheDir | Out-Null
    $zip = Join-Path $cacheDir "UniVRM-$version.zip"
    if (Test-Path $zip) {
        Write-Step "  UniVRM $version (already downloaded)"
    } else {
        Write-Step "  downloading UniVRM $version from github.com/$UniVrmRepo (one time, about 100 MB)"
        $tmp = "$zip.part"
        Invoke-WebRequest -Uri "https://codeload.github.com/$UniVrmRepo/zip/refs/tags/v$version" -OutFile $tmp -UseBasicParsing -UserAgent "Mouseembler/$AppVersion"
        Move-Item $tmp $zip -Force
    }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [IO.Compression.ZipFile]::OpenRead($zip)
    try {
        foreach ($folder in $UniVrmPackages.Keys) {
            $id = $UniVrmPackages[$folder]
            $dest = Join-Path $projectDir "Packages\$id"
            if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }
            # Entries look like UniVRM-0.131.5/Packages/VRM/Runtime/...; samples (Samples~) stay out.
            $prefix = $null
            foreach ($e in $archive.Entries) {
                $parts = $e.FullName.Split('/')
                if ($parts.Length -lt 4 -or $parts[1] -ne 'Packages' -or $parts[2] -ne $folder) { continue }
                if (-not $prefix) { $prefix = "$($parts[0])/Packages/$folder/" }
                $rel = $e.FullName.Substring($prefix.Length)
                if (-not $rel -or $rel.StartsWith('Samples~') -or $rel.StartsWith('Tests')) { continue }
                $out = Join-Path $dest ($rel -replace '/', '\')
                if ($e.FullName.EndsWith('/')) { New-Item -ItemType Directory -Force $out | Out-Null; continue }
                New-Item -ItemType Directory -Force (Split-Path -Parent $out) | Out-Null
                [IO.Compression.ZipFileExtensions]::ExtractToFile($e, $out, $true)
            }
            if (-not (Test-Path (Join-Path $dest 'package.json'))) { throw "UniVRM $version has no Packages/$folder; pin another version (packageVersions in settings.json)." }
        }
    } finally { $archive.Dispose() }
    Write-Step "  added UniVRM $version (com.vrmc.gltf, com.vrmc.univrm, com.vrmc.vrm)"
    return $version
}

# A new, empty Unity project: Unity fills in the rest of ProjectSettings the first time it opens it.
# ---------------------------------------------------------------- Marshmallow PB (the person's own copy)

function Get-NameVersion([string]$name) {
    if ($name -match '(\d+(?:\.\d+)+)') { try { return [version]$Matches[1] } catch { } }
    if ($name -match '(?i)v(?:er)?[\s_.]*(\d+)') { return [version]"$($Matches[1]).0" }
    return [version]'0.0'
}

# The .unitypackage files at the chosen location (a file or a folder), main package first, then the additional
# avatar presets. Zips are unpacked into Mouseembler's own data folder; the originals are only read.
# Returns @{ Main; Presets; Error }.
function Get-MarshmallowPackages([string]$location) {
    $none = @{ Main = ''; Presets = @(); Error = '' }
    if (-not $location) { $none.Error = 'No Marshmallow PB location is set.'; return $none }
    if (-not (Test-Path -LiteralPath $location)) { $none.Error = "Marshmallow PB was not found at $location."; return $none }
    $item = Get-Item -LiteralPath $location
    if ($item.PSIsContainer) {
        $files = @(Get-ChildItem -LiteralPath $item.FullName -Recurse -File -ErrorAction SilentlyContinue)
        # In a folder of its own every package counts; in a mixed folder only the ones named for it.
        if ($item.Name -notmatch $MarshmallowName) { $files = @($files | Where-Object { $_.FullName.Substring($item.FullName.Length) -match $MarshmallowName }) }
    } else {
        $files = @($item) + @(Get-ChildItem -LiteralPath $item.DirectoryName -File -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -ne $item.FullName -and $_.Name -match $MarshmallowName })
    }
    $packages = New-Object System.Collections.Generic.List[object]
    foreach ($f in $files) {
        if ($f.Extension -eq '.unitypackage') { $packages.Add([pscustomobject]@{ Path = $f.FullName; Label = $f.Name }) }
        elseif ($f.Extension -eq '.zip') {
            Add-Type -AssemblyName System.IO.Compression.FileSystem
            try {
                $dest = Join-Path $DataDir ("marshmallow\{0}-{1}" -f ($f.BaseName -replace '[^\w\-.]', '_'), $f.Length)
                $archive = [IO.Compression.ZipFile]::OpenRead($f.FullName)
                try {
                    foreach ($e in $archive.Entries) {
                        if (-not $e.Name -or [IO.Path]::GetExtension($e.Name) -ne '.unitypackage') { continue }
                        New-Item -ItemType Directory -Force $dest | Out-Null
                        # Only the file name is used, so an entry can't be written outside the folder.
                        $out = Join-Path $dest ($e.Name -replace '[\\/:*?"<>|]', '_')
                        if (-not (Test-Path -LiteralPath $out) -or (Get-Item -LiteralPath $out).Length -ne $e.Length) { [IO.Compression.ZipFileExtensions]::ExtractToFile($e, $out, $true) }
                        $packages.Add([pscustomobject]@{ Path = $out; Label = $e.Name })
                    }
                } finally { $archive.Dispose() }
            } catch { $none.Error = "Could not read $($f.Name): $($_.Exception.Message)" }
        }
    }
    $isPreset = 'preset|プリセット|追加|additional|vol\W*\d|dlc'
    $newest = { param($list) $list | Sort-Object @{ Expression = { Get-NameVersion $_.Label }; Descending = $true } | Select-Object -First 1 }
    $main = & $newest @($packages | Where-Object { $_.Label -notmatch $isPreset })
    if (-not $main) {
        if (-not $none.Error) { $none.Error = "No Marshmallow PB .unitypackage (or a .zip holding it) was found at $location." }
        return $none
    }
    # The newest version of each preset pack.
    $presets = @($packages | Where-Object { $_.Label -match $isPreset } |
        Group-Object { ($_.Label.ToLowerInvariant() -replace '(?<!vol\W*)(?<!\d)v(er)?[\s_.]*\d+(\.\d+)*', '') } |
        ForEach-Object { (& $newest $_.Group).Path } | Sort-Object)
    return @{ Main = $main.Path; Presets = $presets; Error = '' }
}

function New-UnityProject([string]$projectDir) {
    foreach ($d in 'Assets', 'Packages', 'ProjectSettings') { New-Item -ItemType Directory -Force (Join-Path $projectDir $d) | Out-Null }
    $template = Join-Path $VccDir 'VRCTemplates\Avatar'
    if (Test-Path (Join-Path $template 'ProjectSettings')) {
        # The VRChat avatar template, when the VCC happens to be installed (it already has VRChat's layers).
        foreach ($d in 'Packages', 'ProjectSettings') { Copy-Item (Join-Path $template "$d\*") (Join-Path $projectDir $d) -Recurse -Force }
        return
    }
    "m_EditorVersion: $UnityVersion`nm_EditorVersionWithRevision: $UnityVersion ($UnityChangeset)" |
        Set-Content (Join-Path $projectDir 'ProjectSettings\ProjectVersion.txt') -Encoding ascii
    $deps = [ordered]@{
        'com.unity.ide.visualstudio' = '2.0.22'; 'com.unity.test-framework' = '1.1.33'; 'com.unity.textmeshpro' = '3.0.6'
        'com.unity.timeline' = '1.7.6'; 'com.unity.ugui' = '1.0.0'
    }
    foreach ($m in 'ai', 'androidjni', 'animation', 'assetbundle', 'audio', 'cloth', 'director', 'imageconversion', 'imgui', 'jsonserialize',
        'particlesystem', 'physics', 'physics2d', 'screencapture', 'terrain', 'terrainphysics', 'tilemap', 'ui', 'uielements', 'umbra',
        'unityanalytics', 'unitywebrequest', 'unitywebrequestassetbundle', 'unitywebrequestaudio', 'unitywebrequesttexture',
        'unitywebrequestwww', 'vehicles', 'video', 'vr', 'wind', 'xr') { $deps["com.unity.modules.$m"] = '1.0.0' }
    ([ordered]@{ dependencies = $deps } | ConvertTo-Json -Depth 4) | Set-Content (Join-Path $projectDir 'Packages\manifest.json') -Encoding utf8
}

# ---------------------------------------------------------------- the build

# The import stage through Unity's command line tool, which closes Unity as soon as the called method returns. Each run
# imports packages until one brings scripts; the next run starts with those scripts loaded.
function Invoke-ImportInRuns([string]$unity, [string]$projectDir) {
    $queue = Join-Path $projectDir 'AvatarAssembler\import-queue.json'
    Remove-Item $queue -ErrorAction SilentlyContinue
    $method = 'ImportStageInRuns'; $before = ''
    for ($run = 1; ; $run++) {
        $name = if ($run -eq 1) { 'avatar-assembler-import.log' } else { "avatar-assembler-import-$run.log" }
        Invoke-UnityStage $unity $projectDir "Miffin.AvatarAssembler.AutoBuild.$method" $name $true 60
        if (-not (Test-Path $queue)) { break }
        $now = [IO.File]::ReadAllText($queue)
        if ($now -eq $before) { throw "Unity stopped importing before the last package. See $(Join-Path $projectDir "Logs\$name")" }
        $before = $now; $method = 'ImportStageNextRun'
    }
    $last = Join-Path $projectDir "Logs\$name"
    if (-not ((Test-Path $last) -and (Select-String -Path $last -SimpleMatch -Quiet -Pattern '[Avatar Assembler] Import stage done.'))) {
        throw "Unity closed without finishing the import. See $last"
    }
}

# Started by Unity's command line tool, Unity writes the Hub sign-in token into its log. Takes it out again.
function Remove-UnityToken([string[]]$files) {
    $secrets = @()
    $texts = @{}
    foreach ($f in $files) {
        if (-not (Test-Path $f)) { continue }
        $texts[$f] = [IO.File]::ReadAllText($f)
        foreach ($m in [regex]::Matches($texts[$f], '-(?:accessToken|hubSessionId)["'',]*[\s=:]+["'']?([^\s"'',]{6,})')) { $secrets += $m.Groups[1].Value }
    }
    $secrets = @($secrets | Where-Object { $_ -notlike '-*' } | Select-Object -Unique)
    foreach ($f in $texts.Keys) {
        $t = $texts[$f]
        foreach ($s in $secrets) { $t = $t.Replace($s, '<removed>') }
        if ($t -cne $texts[$f]) { [IO.File]::WriteAllText($f, $t) }
    }
}

function Invoke-UnityStage([string]$unity, [string]$projectDir, [string]$method, [string]$logName, [bool]$quit = $true, [int]$timeoutMinutes = 120) {
    $log = Join-Path $projectDir "Logs\$logName"
    New-Item -ItemType Directory -Force (Split-Path $log) | Out-Null
    $unityArgs = @('-batchmode', '-projectPath', "`"$projectDir`"", '-executeMethod', $method, '-logFile', "`"$log`"")
    if ($quit) { $unityArgs = @('-quit') + $unityArgs }
    if ($env:MOUSEEMBLER_UNITY_CLI) {
        # Unity's terms let AI agents run the editor only through Unity's own command line tool, so test builds that an
        # agent starts set this to its path. It adds -batchmode, -quit and the project path itself. Its exit code only
        # says whether Unity failed; Unity's own code is in its text, kept next to the log.
        $cliLog = [IO.Path]::ChangeExtension($log, '.cli.txt')
        $unityArgs = @('run', "`"$projectDir`"", '--non-interactive', '--timeout', ($timeoutMinutes * 60), '--', '-executeMethod', $method, '-logFile', "`"$log`"")
        $p = Start-Process $env:MOUSEEMBLER_UNITY_CLI -ArgumentList $unityArgs -PassThru -NoNewWindow -RedirectStandardOutput $cliLog -RedirectStandardError "$cliLog.err"
    } else {
        $p = Start-Process $unity -ArgumentList $unityArgs -PassThru
    }
    $null = $p.Handle
    $deadline = (Get-Date).AddMinutes($timeoutMinutes + 1)
    $lastStatus = ''
    $readNew = {
        # Reads only what Unity added to its log since last time; the log grows to tens of MB.
        # On a network drive a read can fail now and then ("An unexpected network error occurred"); the log is
        # then reopened where it was on the next tick instead of ending the build while Unity carries on.
        try {
            if (-not $script:aaReader -and (Test-Path $log)) {
                $fs = [IO.File]::Open($log, 'Open', 'Read', 'ReadWrite, Delete')
                if ($script:aaLogPos -gt 0 -and $script:aaLogPos -le $fs.Length) { $null = $fs.Seek($script:aaLogPos, 'Begin') }
                $script:aaReader = New-Object IO.StreamReader($fs)
            }
            $r = $script:aaReader
            if (-not $r) { return }
            while ($null -ne ($line = $r.ReadLine())) {
                $script:aaLogPos = $r.BaseStream.Position
                if ($line -match '^\[Avatar Assembler\] (.*)$') { Write-Step ("  " + $Matches[1]) }
                elseif ($line -match '^Start importing (.+?) using Guid') { $script:aaImported++; $script:aaLast = $Matches[1] }
                elseif ($line -match 'Compiling|Reloading assemblies|script compilation') { $script:aaLast = 'compiling scripts' }
                elseif ($line -match 'No valid Unity Editor license|License is not active|Failed to activate|licen[cs]e.*(invalid|missing)') {
                    Write-Step "  Unity has no active licence. Open Unity Hub, sign in, and add a free Personal licence (Hub > Preferences > Licenses)."
                }
            }
        } catch {
            # PowerShell wraps the IOException in a MethodInvocationException, so any read error lands here.
            if ($script:aaReader) { try { $script:aaReader.Dispose() } catch {} ; $script:aaReader = $null }
        }
    }
    $script:aaReader = $null; $script:aaImported = 0; $script:aaLast = ''; $script:aaLogPos = 0
    $started = Get-Date
    while (-not $p.HasExited) {
        Start-Sleep -Seconds 2
        if ((Get-Date) -gt $deadline) { Stop-Process -Id $p.Id -Force; if ($cliLog) { try { Remove-UnityToken $log, $cliLog, "$cliLog.err" } catch { Write-Step "  The Unity sign-in token could not be taken out of $log. Don't share that file." } }; throw "Unity took longer than $timeoutMinutes minutes and was stopped. See $log" }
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
    if ($cliLog) { Remove-UnityToken $log, $cliLog, "$cliLog.err" }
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

function Invoke-Build([string]$assets, [string[]]$shaders, [string]$projectsFolder, [string]$projectName, [string]$unityPath,
    [string]$rankOutfit, [bool]$faceTracking = $false, [bool]$allOutfits = $false, [string[]]$comboOutfits = @(), [string]$comboRank = 'Good',
    [string]$shaderChoice = '', [bool]$replaceShader = $false, [bool]$textureLimits = $true, [string[]]$ranks = @(),
    [string[]]$vrmApps = @(), [string]$shaderPreset = '', [string]$partsFile = '', [string]$marshmallowPath = '') {
    if (-not (Test-Path $assets)) { throw "Avatar assets folder not found: $assets" }
    if (-not $projectName) { $projectName = (Split-Path -Leaf $assets.TrimEnd('\')) -replace '[^\w\-]', '' }
    $projectDir = Join-Path $projectsFolder $projectName
    $unity = Find-Unity $unityPath
    Write-Step "Unity $(Get-UnityExeVersion $unity) at $unity"
    $marshmallow = @()
    if ($marshmallowPath) {
        $mp = Get-MarshmallowPackages $marshmallowPath
        if ($mp.Error) { throw "$($mp.Error) Pick it again in Settings > Marshmallow PB, or untick Marshmallow chest physics." }
        $marshmallow = @($mp.Main) + @($mp.Presets)
        Write-Step "Marshmallow chest physics: $((($marshmallow | ForEach-Object { Split-Path -Leaf $_ }) -join ', '))"
    }
    if (-not (Test-UnityLicense)) { Write-Step "  No Unity licence found on this PC. If the build stops, sign in to Unity Hub and add a free Personal licence." }

    if (Test-Path (Join-Path $projectDir 'ProjectSettings')) {
        Write-Step "Project $projectDir already exists; updating it."
    } else {
        Write-Step "Creating project $projectDir"
        New-UnityProject $projectDir
    }

    # One shader per project. Switching it either removes the old one (and converts every material) or keeps both.
    $roots = @($RootPackages)
    $family = ''
    $removeFamily = ''
    if ($shaderChoice) {
        $family = Get-ShaderFamily $shaderChoice
        if ($FreeShaders.Contains($shaderChoice)) { $roots += $FreeShaders[$shaderChoice].Package; $shaders = @() }
        elseif ($shaderChoice -eq $PoiyomiPro) {
            $proFolder = [string](Get-AppSettings).poiyomiProFolder
            $pro = Find-PoiyomiPro $proFolder
            if (-not $pro) { throw "No Poiyomi Pro .unitypackage found in '$proFolder'. Pick Poiyomi Pro again on the main window and choose the folder with your copy." }
            $shaders = @($pro)
            Write-Step "Poiyomi Pro package: $pro"
        }
        else { $shaders = @($shaderChoice) }
        Write-Step "Shader: $(Get-ShaderLabel $shaderChoice)"
        $looks = $ShaderPresets[$family]
        if (-not $shaderPreset) { $shaderPreset = 'original' }
        if (-not $looks) { $shaderPreset = 'original' }
        elseif (-not $looks.Contains($shaderPreset)) { throw "'$shaderPreset' is not a look for this shader. Use one of: $(@($looks.Keys) -join ', ')" }
        else { Write-Step "Look: $($looks[$shaderPreset])" }
        $old = Get-ProjectShader $projectDir
        if ($old -and $old.choice -ne $shaderChoice) {
            $oldIsFree = $FreeShaders.Contains([string]$old.choice)
            if ($replaceShader) {
                Write-Step "  Replacing the project's old shader ($($old.label)); every material is converted to the new one."
                if ($oldIsFree) {
                    $oldDir = Join-Path $projectDir "Packages\$($FreeShaders[[string]$old.choice].Package)"
                    if (Test-Path $oldDir) { Remove-Item $oldDir -Recurse -Force }
                } else {
                    $removeFamily = [string]$old.family
                    foreach ($r in (Remove-ShaderFolders $projectDir $removeFamily)) { Write-Step "  removed $r" }
                }
            } else {
                Write-Step "  Keeping the old shader ($($old.label)) as well, as you chose."
                if ($oldIsFree) { $roots += $FreeShaders[[string]$old.choice].Package }
            }
        }
    }

    # A free shader comes as a package; an older copy of the same shader under Assets would clash with it.
    if ($shaderChoice -and $FreeShaders.Contains($shaderChoice)) {
        foreach ($r in (Remove-ShaderFolders $projectDir $family)) { Write-Step "  removed an older copy of the shader: $r"; if (-not $removeFamily) { $removeFamily = $family } }
    }

    Write-Step "Resolving VRChat SDK, Modular Avatar, AAO, Meshia$(if ($shaderChoice -and $FreeShaders.Contains($shaderChoice)) { ' and ' + $FreeShaders[$shaderChoice].Label })"
    $appSettings = Get-AppSettings
    $pins = $appSettings.packageVersions
    foreach ($id in @($pins.Keys)) { if ($pins[$id]) { Write-Step "  $id pinned to $($pins[$id]) (Settings > Packages)" } }
    $index = Get-VpmIndex
    $chosen = Resolve-VpmPackages $index $roots $UnityVersion $pins
    foreach ($id in $chosen.Keys) { Install-VpmPackage $index $id $chosen[$id] $projectDir }

    $vpm = [ordered]@{ dependencies = [ordered]@{}; locked = [ordered]@{} }
    foreach ($id in $roots) { $vpm.dependencies[$id] = [ordered]@{ version = $chosen[$id] } }
    foreach ($id in $chosen.Keys) {
        $deps = [ordered]@{}
        $d = $index[$id][$chosen[$id]].vpmDependencies
        if ($d) { foreach ($p in $d.PSObject.Properties) { $deps[$p.Name] = $p.Value } }
        $vpm.locked[$id] = [ordered]@{ version = $chosen[$id]; dependencies = $deps }
    }
    ($vpm | ConvertTo-Json -Depth 6) | Set-Content (Join-Path $projectDir 'Packages\vpm-manifest.json') -Encoding utf8

    $vrmApps = @($vrmApps | Where-Object { $_ })
    if ($vrmApps.Count) {
        Write-Step "Adding UniVRM for the VRM export ($(($vrmApps | ForEach-Object { $VrmAppInfo[$_].Label }) -join ', '))"
        Install-UniVrm $projectDir $pins | Out-Null
    }

    # The Mouseembler Unity package is copied into the project, so the project keeps working on its own
    # (and an app update never changes a project that is open in Unity).
    $embedded = Join-Path $projectDir 'Packages\com.miffin.avatar-assembler'
    if (Test-Path $embedded) { Remove-Item $embedded -Recurse -Force }
    Copy-Item $PackageDir $embedded -Recurse
    $manifestPath = Join-Path $projectDir 'Packages\manifest.json'
    $manifest = Get-Content $manifestPath -Raw | ConvertFrom-Json
    $manifest.dependencies.PSObject.Properties.Remove('com.miffin.avatar-assembler')
    ($manifest | ConvertTo-Json -Depth 6) | Set-Content $manifestPath -Encoding utf8
    Write-Step "Added the Mouseembler Unity package ($AppVersion)"

    $extraParts = @()
    if ($partsFile) {
        $extraParts = @((Get-Content -LiteralPath $partsFile -Raw -Encoding utf8 | ConvertFrom-Json).parts | Where-Object { $_ -and $_.path })
        foreach ($p in $extraParts) {
            if (-not (Test-Path -LiteralPath $p.path)) { Write-Step "  Extra part not found, left out: $($p.path)"; continue }
            if ($p.mode -ne 'skip') { Write-Step "Extra part: $([IO.Path]::GetFileName($p.path)) ($((Get-SlotLabel $p.slots).ToLowerInvariant()), $($PartModes[[string]$p.mode].ToLowerInvariant()))" }
        }
    }
    $blender = Get-BuildBlender $appSettings $ranks

    $aaDir = Join-Path $projectDir 'AvatarAssembler'
    New-Item -ItemType Directory -Force $aaDir | Out-Null
    Remove-Item (Join-Path $aaDir 'report.txt') -ErrorAction SilentlyContinue
    $config = [ordered]@{
        assetsFolder = $assets
        shaderPaths  = @($shaders | Where-Object { $_ -and $_.Trim() })
        ranks        = @($(if (@($ranks).Count) { $ranks } else { 'Excellent', 'Good', 'Medium', 'Poor', 'Full' }))
        openRank     = $(if (-not @($ranks).Count -or $ranks -contains 'Good') { 'Good' } else { @($ranks)[0] })
        rankOutfit   = $rankOutfit
        faceTracking = $faceTracking
        allOutfits   = $allOutfits
        comboOutfits = @($comboOutfits | Where-Object { $_ })
        comboRank    = $comboRank
        shaderFamily = $family
        shaderPreset = $shaderPreset
        removeShaderFamily = $removeFamily
        textureLimits = $textureLimits
        blenderPath  = [string]$blender
        vrmApps      = $vrmApps
        extraParts   = @($extraParts | ForEach-Object { [ordered]@{ path = [string]$_.path; slots = [string]$_.slots; mode = [string]$_.mode } })
        vrmCompanionVersion = $(if ($appSettings.vrmCompanionVersion) { [string]$appSettings.vrmCompanionVersion } else { '1.0' })
        vrmAuthor    = [string]$appSettings.vrmAuthor
        marshmallowPackages = @($marshmallow)
    }
    if (@($comboOutfits | Where-Object { $_ }).Count -ge 2) { Write-Step "Combined outfits (a scene for each ticked rank): $($comboOutfits -join ' + ')" }
    if ($allOutfits) { Write-Step "All outfits: every outfit gets its own folder with a scene for each rank" }
    elseif ($rankOutfit) { Write-Step "Excellent and Good scenes will wear: $rankOutfit" }
    if ($faceTracking) { Write-Step "Face and eye tracking: on (VRChat SDK built-in Face Tracking)" }
    if ($vrmApps.Count) { Write-Step "VRM: one .vrm per outfit for $(($vrmApps | ForEach-Object { $VrmAppInfo[$_].Label }) -join ' and '), saved in $projectDir\VRM Exports" }
    ($config | ConvertTo-Json -Depth 4) | Set-Content (Join-Path $aaDir 'autobuild.json') -Encoding utf8

    Write-Step "Step 1 of 2: importing shaders and avatar packages (Unity runs in the background; this takes a while)"
    if ($env:MOUSEEMBLER_UNITY_CLI) { Invoke-ImportInRuns $unity $projectDir }
    else { Invoke-UnityStage $unity $projectDir 'Miffin.AvatarAssembler.AutoBuild.ImportStage' 'avatar-assembler-import.log' $false 60 }
    Write-Step "Step 2 of 2: building one scene per performance rank and measuring each"
    Invoke-UnityStage $unity $projectDir 'Miffin.AvatarAssembler.AutoBuild.GenerateStage' 'avatar-assembler-generate.log'

    $report = Join-Path $aaDir 'report.txt'
    if (Test-Path $report) {
        Write-Line ''
        Get-Content $report -Encoding utf8 | ForEach-Object { Write-Line $_ }
    }
    if ($shaderChoice) {
        # Locks the project to this shader in Mouseembler until the person unlocks it.
        ([ordered]@{ choice = $shaderChoice; family = $family; label = (Get-ShaderLabel $shaderChoice); preset = $shaderPreset } | ConvertTo-Json) |
            Set-Content (Join-Path $aaDir 'shader.json') -Encoding utf8
    }
    if ($appSettings.addToVcc) {
        try { Write-Step (Add-ToVccProjects $projectDir) } catch { Write-Step "  Could not add the project to the VCC / ALCOM list: $($_.Exception.Message)" }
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

# ---------------------------------------------------------------- extra parts (ears, tails, hair and other add-ons)

$PartChoicesFile = Join-Path (Split-Path -Parent $SettingsFile) 'parts.json'
$PartModes = [ordered]@{
    'add'     = 'Side by side'
    'replace' = "Replace the avatar's own"
    'full'    = 'Full scene only'
    'skip'    = 'Left out'
}

# Names are recognised by the Unity package's own code, so the window and the build always agree.
function Get-PartSlots([string]$name) {
    if (-not ('Miffin.AvatarAssembler.PartSlots' -as [type])) {
        Add-Type -TypeDefinition ([IO.File]::ReadAllText((Join-Path $PackageDir 'Editor\Core\PartSlots.cs'), [Text.Encoding]::UTF8))
    }
    $s = [Miffin.AvatarAssembler.PartSlots]::Match($name)
    return (@([Miffin.AvatarAssembler.PartSlots]::Each($s)) | ForEach-Object { $_.ToString().ToLowerInvariant() }) -join ','
}

function Get-SlotLabel([string]$slots) {
    if (-not $slots) { return 'Other accessory' }
    $t = ($slots -split ',') -join ' + '
    return $t.Substring(0, 1).ToUpperInvariant() + $t.Substring(1)
}

# The Unity packages inside a zip (name and size), without unpacking it. Remembered while the window is open.
$script:zipPackages = @{}
function Get-ZipPackages($file) {
    $key = "$($file.FullName)|$($file.Length)|$($file.LastWriteTimeUtc.Ticks)"
    if (-not $script:zipPackages.ContainsKey($key)) {
        $found = @()
        try {
            Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
            $archive = [IO.Compression.ZipFile]::OpenRead($file.FullName)
            try { $found = @($archive.Entries | Where-Object { $_.Name -like '*.unitypackage' } | ForEach-Object { [pscustomobject]@{ Name = $_.Name; Length = $_.Length } }) }
            finally { $archive.Dispose() }
        } catch { }
        $script:zipPackages[$key] = $found
    }
    return $script:zipPackages[$key]
}

# Packages that only hold textures, materials or a shader are no parts.
$NotAPart = '(?<![a-z])(psd|textures?|materials?|matpack|shaders?|poiyomi|liltoon)(?![a-z])|テクスチャ|マテリアル'

# The add-ons to offer: ears, tails and so on in the avatar folder, and every package in the extra folders and files.
# Shaders, textures and outfits are left to their own places. A zip and the package extracted from it are listed once,
# also when they have different names. $script:partSourceNotes says why an extra folder or file gives nothing.
function Get-PartCandidates([string]$assets, [string[]]$extraPaths) {
    $script:marshmallowSkipped = $false   # the window says so when it happens
    $main = if ($assets -and (Test-Path -LiteralPath $assets)) { (Resolve-Path -LiteralPath $assets).ProviderPath.TrimEnd('\', '/') } else { '' }
    $script:partSourceNotes = @{}
    $sources = @(foreach ($p in $extraPaths) {
        if (-not $p) { continue }
        if (Test-Path -LiteralPath $p) { @{ Given = $p; Path = (Resolve-Path -LiteralPath $p).ProviderPath.TrimEnd('\', '/'); Extra = $true } }
        else { $script:partSourceNotes[$p] = 'not found' }
    })
    if ($main) { $sources += @{ Path = $main; Extra = $false } }
    $seen = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    foreach ($src in $sources) {
        $single = Test-Path -LiteralPath $src.Path -PathType Leaf
        $all = @(Get-ChildItem -LiteralPath $src.Path -Recurse:(-not $single) -File -ErrorAction SilentlyContinue | Where-Object { $_.Extension -in '.unitypackage', '.zip', '.7z', '.rar' })
        $files = @($all | Where-Object { $_.Extension -in '.unitypackage', '.zip' })
        $loose = @($files | Where-Object { $_.Extension -eq '.unitypackage' })
        $byStem = [ordered]@{}
        $marshmallow = $false
        foreach ($f in ($files | Sort-Object FullName)) {
            $rel = if ($single) { $f.Name } else { $f.FullName.Substring($src.Path.Length + 1) }
            # Marshmallow PB (chest physics) is a tool with its own setup, not a part to put on the avatar.
            if ($f.FullName -match $MarshmallowName) { $script:marshmallowSkipped = $true; $marshmallow = $true; continue }
            $slots = Get-PartSlots $f.BaseName
            if ($f.BaseName -match $NotAPart) { continue }
            # In the avatar folder only recognised parts are offered; its outfits keep going to the outfit list.
            if (-not $src.Extra -and (-not $slots -or $rel -match 'outfit|oufit|clothes|clothing|costume|衣装')) { continue }
            $item = [pscustomobject]@{ Path = $f.FullName; Name = $f.BaseName; Slots = $slots; Extra = $src.Extra; Single = $single; Zips = @()
                Where = $(if ($single) { Split-Path -Leaf (Split-Path -Parent $f.FullName) } else { @((Split-Path -Leaf $src.Path), (Split-Path -Parent $rel)) -ne '' -join '\' }) }
            $stem = $f.BaseName.ToLowerInvariant() -replace '^\d+\.\s*', ''
            $other = $byStem[$stem]
            if (-not $other) { $byStem[$stem] = $item }
            elseif ($f.Extension -eq '.unitypackage') { $item.Zips = @($other.Zips) + $other.Path; $byStem[$stem] = $item }
            else { $other.Zips += $f.FullName }
        }
        # A zip whose packages all lie unpacked in the same folders. Names in Japanese zips can be garbled; the size isn't.
        foreach ($stem in @($byStem.Keys)) {
            $zip = $byStem[$stem]
            if ($single -or $zip.Path -notlike '*.zip') { continue }
            $inside = @(Get-ZipPackages (Get-Item -LiteralPath $zip.Path) | Where-Object { [IO.Path]::GetFileNameWithoutExtension($_.Name) -notmatch $NotAPart })
            $unpacked = @(foreach ($e in $inside) { $loose | Where-Object { $_.Length -eq $e.Length -and ($_.Name -eq $e.Name -or $e.Name -match '[^\x00-\x7F]') } | Select-Object -First 1 })
            if (-not $inside.Count -or $unpacked.Count -lt $inside.Count) { continue }
            $listed = @($byStem.Values | Where-Object { $unpacked.FullName -contains $_.Path })
            if (-not $listed.Count) { continue }
            foreach ($l in $listed) { $l.Zips += @($zip.Zips) + $zip.Path }
            $byStem.Remove($stem)
        }
        if ($src.Extra -and -not $byStem.Count) {
            $packed = @($all | Where-Object { $_.Extension -in '.7z', '.rar' } | ForEach-Object { $_.Extension.ToLowerInvariant() } | Sort-Object -Unique)
            $script:partSourceNotes[$src.Given] = if ($marshmallow) { 'Marshmallow: use its tick box' } elseif ($packed.Count) { "nothing usable: unpack the $($packed -join ' and ') first" } else { 'no .unitypackage or .zip with a part' }
        }
        foreach ($i in $byStem.Values) { if ($seen.Add($i.Path)) { $i } }
    }
}

# What was chosen for each part, remembered for each avatar folder: a list of { avatar, path, use, slots, mode }.
function Get-PartChoices {
    if (-not (Test-Path $PartChoicesFile)) { return @() }
    try { return @((Get-Content $PartChoicesFile -Raw -Encoding utf8 | ConvertFrom-Json).choices | Where-Object { $_ }) } catch { return @() }
}
# Parts can be added before an avatar folder is picked. Those choices have no avatar yet and go to the first one picked.
function Move-PartChoices($choices, [string]$avatar) {
    $waiting = @($choices | Where-Object { -not $_.avatar })
    if (-not $avatar -or -not $waiting.Count) { return @($choices) }
    $paths = @($waiting | ForEach-Object { $_.path })
    @($choices | Where-Object { $_.avatar -and -not ($_.avatar -eq $avatar -and $paths -contains $_.path) })
    $waiting | ForEach-Object { [pscustomobject]@{ avatar = $avatar; path = $_.path; use = $_.use; slots = $_.slots; mode = $_.mode } }
}
function Save-PartChoices($choices) {
    New-Item -ItemType Directory -Force (Split-Path -Parent $PartChoicesFile) | Out-Null
    (@{ choices = @($choices) } | ConvertTo-Json -Depth 4) | Set-Content $PartChoicesFile -Encoding utf8
}

function Get-UnityForProject([string]$projectDir) {
    $want = [IO.Path]::GetFullPath($projectDir).TrimEnd('\')
    Get-CimInstance Win32_Process -Filter "Name='Unity.exe'" -ErrorAction SilentlyContinue | Where-Object {
        $_.CommandLine -and $_.CommandLine.IndexOf($want, [StringComparison]::OrdinalIgnoreCase) -ge 0
    }
}

# The VCC and ALCOM share one project list: "userProjects" in the VCC's settings.json, which both copy into
# their own database when they start. The path is added as text, so nothing else in the file changes.
function Test-VccInstalled { Test-Path (Join-Path $VccDir 'settings.json') }

function Add-ToVccProjects([string]$projectDir) {
    $file = Join-Path $VccDir 'settings.json'
    if (-not (Test-Path $file)) { return "  The VCC / ALCOM is not set up on this PC; project not added to its list." }
    $full = [IO.Path]::GetFullPath($projectDir).TrimEnd('\')
    $text = [IO.File]::ReadAllText($file)
    $json = $text | ConvertFrom-Json
    if (@($json.userProjects) | Where-Object { $_ -and ([IO.Path]::GetFullPath($_).TrimEnd('\')) -ieq $full }) { return "  Already in the VCC / ALCOM project list." }
    $escaped = ($full | ConvertTo-Json)   # a quoted, escaped JSON string
    $m = [regex]::Match($text, '"userProjects"\s*:\s*\[')
    if ($m.Success) {
        $after = $text.Substring($m.Index + $m.Length)
        $sep = if ($after -match '^\s*\]') { '' } else { ',' }
        $text = $text.Insert($m.Index + $m.Length, "`r`n    $escaped$sep")
    } else {
        $i = $text.IndexOf('{')
        $text = $text.Insert($i + 1, "`r`n  `"userProjects`": [ $escaped ],")
    }
    $null = $text | ConvertFrom-Json   # never write a file the VCC could not read
    Copy-Item $file "$file.mouseembler-backup" -Force
    [IO.File]::WriteAllText($file, $text, (New-Object Text.UTF8Encoding($false)))
    $running = @(Get-Process -Name 'CreatorCompanion', 'ALCOM', 'vrc-get-gui', 'alcom' -ErrorAction SilentlyContinue)
    return "  Added to the VCC / ALCOM project list." + $(if ($running) { ' Restart the VCC / ALCOM to see it.' })
}

# ---------------------------------------------------------------- updates

function Get-LatestRelease {
    $headers = @{ 'User-Agent' = "Mouseembler/$AppVersion"; 'Accept' = 'application/vnd.github+json' }
    $r = Invoke-RestMethod "https://api.github.com/repos/$GitHubRepo/releases/latest" -Headers $headers -TimeoutSec 20
    $asset = $r.assets | Where-Object { $_.name -like '*Setup*.exe' } | Select-Object -First 1
    [pscustomobject]@{ Version = $r.tag_name.TrimStart('v'); Notes = $r.body; Url = $asset.browser_download_url; Page = $r.html_url }
}

function Test-NewerVersion([string]$latest, [string]$current) {
    (Compare-SemVer (ConvertTo-SemVer $latest) (ConvertTo-SemVer $current)) -gt 0
}
