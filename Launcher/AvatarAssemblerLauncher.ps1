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
    $s = [ordered]@{ assetsFolder = ''; shaderPaths = @(); projectsFolder = ''; unityPath = '' }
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
    while (-not $p.HasExited) {
        Start-Sleep -Seconds 3
        if ((Get-Date) -gt $deadline) { Stop-Process -Id $p.Id -Force; throw "Unity took longer than $timeoutMinutes minutes and was stopped. See $log" }
        if (Test-Path $log) {
            $lines = @(Get-Content $log -ErrorAction SilentlyContinue)
            for ($i = $seen; $i -lt $lines.Count; $i++) {
                if ($lines[$i] -match '^\[Avatar Assembler\] (.*)$') { Write-Step ("  " + $Matches[1]) }
            }
            $seen = $lines.Count
        }
    }
    $p.WaitForExit()
    if (Test-Path $log) {
        $lines = @(Get-Content $log -ErrorAction SilentlyContinue)
        for ($i = $seen; $i -lt $lines.Count; $i++) {
            if ($lines[$i] -match '^\[Avatar Assembler\] (.*)$') { Write-Step ("  " + $Matches[1]) }
        }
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

function Invoke-Build([string]$assets, [string[]]$shaders, [string]$projectsFolder, [string]$projectName, [string]$unityPath) {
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
    }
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

function Open-Project([string]$unity, [string]$projectDir) {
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
        $r = Invoke-Build $Assets $Shaders $ProjectsFolder $ProjectName $UnityPath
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
$form.Size = New-Object System.Drawing.Size(820, 720)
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
$assetsBox.Add_TextChanged({ if ($assetsBox.Text) { $nameBox.Text = (Split-Path -Leaf $assetsBox.Text.TrimEnd('\')) -replace '[^\w\-]', '' } })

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

$logBox = New-Object System.Windows.Forms.TextBox
$logBox.Multiline = $true; $logBox.ReadOnly = $true; $logBox.ScrollBars = 'Both'; $logBox.WordWrap = $false
$logBox.Font = New-Object System.Drawing.Font('Consolas', 9)
$logBox.Location = New-Object System.Drawing.Point(12, $y)
$logBox.Size = New-Object System.Drawing.Size(778, (680 - $y - 40))
$logBox.Anchor = 'Top,Bottom,Left,Right'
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
        for ($i = $script:logSeen; $i -lt $lines.Count; $i++) { $logBox.AppendText($lines[$i] + "`r`n") }
        $script:logSeen = $lines.Count
    }
    if ($script:worker -and $script:worker.HasExited) {
        $ok = $script:worker.ExitCode -eq 0
        $script:worker = $null
        $timer.Stop()
        $buildBtn.Enabled = $true
        $openBtn.Enabled = $ok
        if ($ok) {
            Open-Project $unityBox.Text $script:lastProject
            $logBox.AppendText("`r`nAll done. Unity is opening the project. Log in to the VRChat SDK (VRChat SDK > Show Control Panel), pick a scene and upload.`r`n")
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
        assetsFolder = $assetsBox.Text; shaderPaths = $shaderList; projectsFolder = $projectsBox.Text; unityPath = $unityBox.Text })

    $name = if ($nameBox.Text) { $nameBox.Text } else { (Split-Path -Leaf $assetsBox.Text.TrimEnd('\')) -replace '[^\w\-]', '' }
    $script:lastProject = Join-Path $projectsBox.Text $name
    $script:logFile = Join-Path $env:TEMP ("AvatarAssembler-{0:yyyyMMdd-HHmmss}.log" -f (Get-Date))
    $script:logSeen = 0
    $logBox.Clear()

    $argsList = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$ScriptPath`"", '-Run',
        '-Assets', "`"$($assetsBox.Text)`"", '-ProjectsFolder', "`"$($projectsBox.Text)`"", '-ProjectName', "`"$name`"",
        '-UnityPath', "`"$($unityBox.Text)`"")
    if ($shaderList.Count -gt 0) { $argsList += '-Shaders'; $argsList += "`"$($shaderList -join '|')`"" }

    $script:worker = Start-Process powershell.exe -ArgumentList $argsList -WindowStyle Hidden -PassThru `
        -RedirectStandardOutput $script:logFile -RedirectStandardError ($script:logFile + '.err')
    $buildBtn.Enabled = $false
    $openBtn.Enabled = $false
    $timer.Start()
})

$openBtn.Add_Click({
    if ($script:lastProject) { Open-Project $unityBox.Text $script:lastProject }
})

[void]$form.ShowDialog()
