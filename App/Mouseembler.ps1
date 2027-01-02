<#
Miffin's Avatar Mouseembler.

Pick a folder of avatar packages (a base and the outfits made for it). Mouseembler then, with no further input:
  1. makes a new Unity project,
  2. downloads the VRChat Avatars SDK, Modular Avatar, AAO Avatar Optimizer and Meshia from their own repositories,
  3. imports the shaders, the newest base and every outfit and accessory for it,
  4. makes one scene per VRChat performance rank, measures each with the SDK and writes a report,
  5. opens the project in Unity. Log in to the VRChat SDK there and upload.

Run with no arguments for the window, or headless:
  powershell -ExecutionPolicy Bypass -File Mouseembler.ps1 -Run -Assets "D:\Avatars\Karin" [-Shaders "D:\Poi.unitypackage"] [-ProjectName Karin]
#>
[CmdletBinding()]
param(
    [switch]$Run,
    [string]$Assets,
    [string[]]$Shaders = @(),
    [string]$ProjectsFolder,
    [string]$ProjectName,
    [string]$UnityPath,
    [string]$RankOutfit,
    [switch]$FaceTracking,
    [switch]$AllOutfits,
    [string]$ComboOutfits,
    [string]$ComboRank = 'Good',
    [switch]$OpenWhenDone,
    [switch]$ResolveOnly,
    # Installs Unity Hub (if missing) and the Unity version VRChat uses. -Platforms vrchat-pc,vrchat-quest
    [switch]$InstallUnity,
    [string]$Platforms = 'vrchat-pc',
    # The project's one shader: poiyomi-toon, liltoon, poiyomi-pro (from the folder in Settings), or the path of a shader .unitypackage.
    [string]$Shader,
    # When the project already has another shader: remove it and convert every material to the new one.
    [switch]$ReplaceShader,
    # The look put on the scenes' material copies (a key of $ShaderPresets in Core.ps1). Default: as the creators made it.
    [string]$ShaderPreset = '',
    # Keep texture sizes as they are (by default main textures are capped at 1024 and the rest at 256).
    [switch]$NoTextureLimits,
    # Which scenes to build, comma separated (Excellent,Good,Medium,Poor,Full). Empty means all.
    [string]$Ranks = '',
    # VRM files to make, comma separated: vseeface, companion. One .vrm per outfit for each.
    [string]$Vrm = '',
    # Ears, tails and other add-ons: a JSON file { "parts": [ { "path": "D:\\Ears.unitypackage", "slots": "ears", "mode": "replace" } ] }.
    # slots: ears, tail, hair, horns, wings (comma separated) or empty. mode: add, replace, full or skip.
    [string]$Parts = '',
    # Set up Marshmallow PB chest physics from your own copy: its .unitypackage or .zip, or the folder it is in.
    [string]$Marshmallow = ''
)

$ErrorActionPreference = 'Stop'
$ScriptPath = $MyInvocation.MyCommand.Path
. (Join-Path $PSScriptRoot 'Core.ps1')

# ---------------------------------------------------------------- headless

if ($ResolveOnly) {
    $chosen = Resolve-VpmPackages (Get-VpmIndex) $RootPackages $UnityVersion
    foreach ($k in $chosen.Keys) { Write-Line "$k $($chosen[$k])" }
    exit 0
}

if ($InstallUnity) {
    [Console]::OutputEncoding = [Text.Encoding]::UTF8
    try { Install-UnityEditor @($Platforms -split ',') ; exit 0 }
    catch { Write-Line ("FAILED: " + $_.Exception.Message); exit 1 }
}

if ($Run) {
    [Console]::OutputEncoding = [Text.Encoding]::UTF8
    $Shaders = @($Shaders | ForEach-Object { $_ -split '\|' } | Where-Object { $_ })
    $s = Get-AppSettings
    if (-not $ProjectsFolder) { $ProjectsFolder = $s.projectsFolder }
    try {
        $r = Invoke-Build $Assets $Shaders $ProjectsFolder $ProjectName $UnityPath $RankOutfit $FaceTracking.IsPresent $AllOutfits.IsPresent @(if ($ComboOutfits) { $ComboOutfits -split '\|' }) $ComboRank $Shader $ReplaceShader.IsPresent (-not $NoTextureLimits.IsPresent) @(if ($Ranks) { $Ranks -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ } }) `
            -vrmApps @(if ($Vrm) { $Vrm -split ',' | ForEach-Object { $_.Trim().ToLowerInvariant() } | Where-Object { $_ } }) -shaderPreset $ShaderPreset `
            -partsFile $Parts `
            -marshmallowPath $Marshmallow
        if ($OpenWhenDone) { Start-Process $r.Unity -ArgumentList @('-projectPath', "`"$($r.ProjectDir)`"") | Out-Null }
        exit 0
    } catch {
        Write-Line ("FAILED: " + $_.Exception.Message)
        exit 1
    }
}

# ---------------------------------------------------------------- window basics

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
[System.Windows.Forms.Application]::EnableVisualStyles()
Add-Type -Namespace Mouseembler -Name Native -MemberDefinition @'
[DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
[DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr hwnd, string app, string ids);
[DllImport("uxtheme.dll", EntryPoint = "#135")] static extern int SetPreferredAppMode(int mode);
// Dark scroll bars (Windows 10 1903 and newer; older versions keep the light ones).
public static void ScrollBars(IntPtr hwnd, bool dark) {
    if (Environment.OSVersion.Version.Build < 18362) return;
    try { SetPreferredAppMode(1); } catch (EntryPointNotFoundException) { }
    SetWindowTheme(hwnd, dark ? "DarkMode_Explorer" : null, null);
}
[DllImport("shell32.dll", CharSet = CharSet.Unicode)] public static extern int SetCurrentProcessExplicitAppUserModelID(string appID);
'@
# Groups the window with the Start menu shortcut, so the taskbar shows the Mouseembler icon.
[void][Mouseembler.Native]::SetCurrentProcessExplicitAppUserModelID($AppId)

$IconPath = Join-Path $PSScriptRoot 'Mouseembler.ico'
# Loaded from memory, so the files are not kept open (an open file would block updates).
$AppIcon = if (Test-Path $IconPath) { New-Object System.Drawing.Icon((New-Object IO.MemoryStream(, [IO.File]::ReadAllBytes($IconPath)))) } else { $null }
function New-AppImage { [System.Drawing.Image]::FromStream((New-Object IO.MemoryStream(, [IO.File]::ReadAllBytes((Join-Path $PSScriptRoot 'Assets\icon.png'))))) }
$settings = Get-AppSettings
$script:allForms = New-Object System.Collections.Generic.List[System.Windows.Forms.Form]

function Save-Settings { Save-AppSettings $settings }
$script:paintedChecks = New-Object 'System.Collections.Generic.HashSet[object]'

# ---------------------------------------------------------------- theme

function Get-Palette {
    $dark = switch ($settings.theme) {
        'dark' { $true }
        'light' { $false }
        default { try { (Get-ItemPropertyValue 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize' -Name AppsUseLightTheme -ErrorAction Stop) -eq 0 } catch { $false } }
    }
    # The icon's colours: a darker purple as the main colour, yellow highlights (from the hair shine),
    # and the hair's lavender around the picture.
    $purple = [System.Drawing.Color]::FromArgb(74, 44, 122)
    $yellow = [System.Drawing.Color]::FromArgb(242, 205, 96)
    $lavender = [System.Drawing.Color]::FromArgb(185, 156, 228)
    if ($dark) {
        return @{ Dark = $true; Back = [System.Drawing.Color]::FromArgb(22, 16, 32); Card = [System.Drawing.Color]::FromArgb(36, 27, 52)
                  Field = [System.Drawing.Color]::FromArgb(50, 38, 72); Border = [System.Drawing.Color]::FromArgb(82, 64, 114)
                  Text = [System.Drawing.Color]::FromArgb(244, 240, 250); Muted = [System.Drawing.Color]::FromArgb(178, 164, 200)
                  Accent = $purple; Highlight = $yellow; Lavender = $lavender; Header = [System.Drawing.Color]::FromArgb(56, 32, 96)
                  Title = $lavender }
    }
    return @{ Dark = $false; Back = [System.Drawing.Color]::FromArgb(244, 240, 250); Card = [System.Drawing.Color]::White
              Field = [System.Drawing.Color]::FromArgb(250, 248, 253); Border = [System.Drawing.Color]::FromArgb(214, 204, 232)
              Text = [System.Drawing.Color]::FromArgb(32, 22, 48); Muted = [System.Drawing.Color]::FromArgb(104, 92, 124)
              Accent = $purple; Highlight = $yellow; Lavender = $lavender; Header = $purple
              Title = $purple }
}

# Scroll bars follow the theme, also those of a control whose window is only made later.
$script:themedBars = New-Object 'System.Collections.Generic.HashSet[object]'
function Set-ScrollBarTheme($c, $t) {
    if ($script:themedBars.Add($c)) { $c.Add_HandleCreated({ [Mouseembler.Native]::ScrollBars($this.Handle, (Get-Palette).Dark) }) }
    if ($c.IsHandleCreated) { [Mouseembler.Native]::ScrollBars($c.Handle, $t.Dark) }
}

$script:paintedButtons = New-Object 'System.Collections.Generic.HashSet[object]'
function Set-ControlTheme($c, $t) {
    $tag = [string]$c.Tag
    if ($c.GetType().Name -match '^(TextBox|ListBox|CheckedListBox|VScrollBar|HScrollBar)$' -or ($c -is [System.Windows.Forms.ScrollableControl] -and $c.AutoScroll)) { Set-ScrollBarTheme $c $t }
    switch -Regex ($c.GetType().Name) {
        '^Form$' { $c.BackColor = $t.Back; $c.ForeColor = $t.Text }
        '^Panel$' {
            if ($tag -eq 'card') { $c.BackColor = $t.Card }
            elseif ($tag -eq 'header') { $c.BackColor = $t.Header }
            elseif ($tag -eq 'strip' -or $tag -eq 'rule') { $c.BackColor = $t.Highlight }
            else { $c.BackColor = $c.Parent.BackColor }
        }
        '^Label$' {
            $c.BackColor = [System.Drawing.Color]::Transparent
            if ($c.Parent -and [string]$c.Parent.Tag -eq 'header') {
                # On the purple header: white title, lavender subtitle.
                $c.ForeColor = if ($tag -eq 'muted') { [System.Drawing.Color]::FromArgb(222, 208, 244) } else { [System.Drawing.Color]::White }
            }
            elseif ($tag -eq 'cardtitle') { $c.ForeColor = $t.Title }
            else { $c.ForeColor = if ($tag -eq 'muted') { $t.Muted } elseif ($tag -eq 'accent') { $t.Accent } else { $t.Text } }
        }
        '^PictureBox$' { if ($c.Parent -and [string]$c.Parent.Tag -eq 'header') { $c.BackColor = $t.Lavender } }
        '^(CheckBox|RadioButton)$' {
            $c.ForeColor = $t.Text; $c.BackColor = [System.Drawing.Color]::Transparent
            # Tick boxes and option dots are drawn in the palette (purple with a yellow tick), not Windows blue.
            $c.FlatStyle = 'Flat'
            # Room between the box and its text.
            $c.Padding = New-Object System.Windows.Forms.Padding(3, 0, 0, 0)
            if (-not $script:paintedChecks.Contains($c)) {
                [void]$script:paintedChecks.Add($c)
                $c.Add_Paint({
                    param($s, $e)
                    $p = Get-Palette
                    $g = $e.Graphics; $g.SmoothingMode = 'AntiAlias'
                    $size = 14; $y = [int](($s.Height - $size) / 2); $box = New-Object System.Drawing.Rectangle(0, $y, $size, $size)
                    $bg = New-Object System.Drawing.SolidBrush $s.Parent.BackColor
                    $g.FillRectangle($bg, -1, ($y - 1), ($size + 4), ($size + 3)); $bg.Dispose()
                    $on = if ($s -is [System.Windows.Forms.CheckBox]) { $s.Checked } else { $s.Checked }
                    $fill = New-Object System.Drawing.SolidBrush $(if (-not $s.Enabled) { $p.Border } elseif ($on) { $p.Accent } else { $p.Field })
                    $pen = New-Object System.Drawing.Pen $(if ($on) { $p.Highlight } else { $p.Lavender }), 1.5
                    if ($s -is [System.Windows.Forms.RadioButton]) {
                        $g.FillEllipse($fill, $box); $g.DrawEllipse($pen, $box)
                        if ($on) { $dot = New-Object System.Drawing.SolidBrush $p.Highlight; $g.FillEllipse($dot, ($box.X + 4), ($box.Y + 4), 6, 6); $dot.Dispose() }
                    } else {
                        $g.FillRectangle($fill, $box); $g.DrawRectangle($pen, $box)
                        if ($on) {
                            $tick = New-Object System.Drawing.Pen $p.Highlight, 2
                            $g.DrawLines($tick, [System.Drawing.Point[]]@((New-Object System.Drawing.Point(3, ($y + 7))), (New-Object System.Drawing.Point(6, ($y + 10))), (New-Object System.Drawing.Point(11, ($y + 4)))))
                            $tick.Dispose()
                        }
                    }
                    $fill.Dispose(); $pen.Dispose()
                })
            }
        }
        '^(TextBox|ComboBox|CheckedListBox|ListBox)$' {
            $c.BackColor = $t.Field; $c.ForeColor = $t.Text
            if ($c -is [System.Windows.Forms.TextBox] -or $c -is [System.Windows.Forms.ListBox]) { $c.BorderStyle = 'FixedSingle' }
            if ($c -is [System.Windows.Forms.ComboBox]) {
                $c.FlatStyle = 'Flat'
                # Draw the list ourselves so the highlighted item is purple, not Windows blue.
                if ($c.DrawMode -ne 'OwnerDrawFixed') {
                    $c.DrawMode = 'OwnerDrawFixed'
                    $c.Add_DrawItem({
                        param($s, $e)
                        if ($e.Index -lt 0) { return }
                        $p = Get-Palette
                        $selected = ($e.State -band [System.Windows.Forms.DrawItemState]::Selected) -ne 0
                        $back = if ($selected) { $p.Accent } else { $p.Field }
                        $fore = if ($selected) { [System.Drawing.Color]::White } else { $p.Text }
                        $b = New-Object System.Drawing.SolidBrush $back
                        $e.Graphics.FillRectangle($b, $e.Bounds); $b.Dispose()
                        if ($selected) {
                            $y = New-Object System.Drawing.SolidBrush $p.Highlight
                            $e.Graphics.FillRectangle($y, $e.Bounds.X, $e.Bounds.Y, 3, $e.Bounds.Height); $y.Dispose()
                        }
                        [System.Windows.Forms.TextRenderer]::DrawText($e.Graphics, [string]$s.Items[$e.Index], $s.Font,
                            (New-Object System.Drawing.Rectangle(($e.Bounds.X + 6), $e.Bounds.Y, ($e.Bounds.Width - 6), $e.Bounds.Height)), $fore,
                            ([System.Windows.Forms.TextFormatFlags]::VerticalCenter -bor [System.Windows.Forms.TextFormatFlags]::EndEllipsis))
                    })
                }
            }
        }
        '^DataGridView$' {
            $c.EnableHeadersVisualStyles = $false; $c.BackgroundColor = $t.Field; $c.GridColor = $t.Border
            $c.DefaultCellStyle.BackColor = $t.Field; $c.DefaultCellStyle.ForeColor = $t.Text
            $c.DefaultCellStyle.SelectionBackColor = $t.Field; $c.DefaultCellStyle.SelectionForeColor = $t.Text
            $c.ColumnHeadersDefaultCellStyle.BackColor = $t.Header; $c.ColumnHeadersDefaultCellStyle.ForeColor = [System.Drawing.Color]::White
            $c.ColumnHeadersDefaultCellStyle.SelectionBackColor = $t.Header
        }
        '^Button$' {
            if ($tag -eq 'lock') { return }   # the padlock keeps its red / green
            $c.FlatStyle = 'Flat'; $c.FlatAppearance.BorderSize = 1
            # A button that is off: readable, but clearly flat and pale. Windows' own grey is unreadable on dark.
            if ($script:paintedButtons.Add($c)) {
                $c.Add_Paint({
                    param($s, $e)
                    if ($s.Enabled) { return }
                    $p = Get-Palette
                    $back = $s.Parent.BackColor
                    $fore = [System.Drawing.Color]::FromArgb([int](0.65 * $p.Muted.R + 0.35 * $back.R), [int](0.65 * $p.Muted.G + 0.35 * $back.G), [int](0.65 * $p.Muted.B + 0.35 * $back.B))
                    $b = New-Object System.Drawing.SolidBrush $back; $pen = New-Object System.Drawing.Pen $p.Border
                    $e.Graphics.FillRectangle($b, $s.ClientRectangle)
                    $e.Graphics.DrawRectangle($pen, 0, 0, ($s.Width - 1), ($s.Height - 1))
                    [System.Windows.Forms.TextRenderer]::DrawText($e.Graphics, $s.Text, $s.Font, $s.ClientRectangle, $fore,
                        ([System.Windows.Forms.TextFormatFlags]::HorizontalCenter -bor [System.Windows.Forms.TextFormatFlags]::VerticalCenter))
                    $b.Dispose(); $pen.Dispose()
                })
            }
            if ($tag -eq 'primary') {
                $c.BackColor = $t.Accent; $c.ForeColor = [System.Drawing.Color]::White; $c.FlatAppearance.BorderColor = $t.Highlight
                $c.FlatAppearance.BorderSize = 2
            } elseif ($c.Parent -and [string]$c.Parent.Tag -eq 'header') {
                $c.BackColor = $t.Header; $c.ForeColor = [System.Drawing.Color]::White; $c.FlatAppearance.BorderColor = $t.Highlight
            } else {
                $c.BackColor = $t.Field; $c.ForeColor = $t.Text; $c.FlatAppearance.BorderColor = $t.Border
            }
        }
    }
    foreach ($child in $c.Controls) { Set-ControlTheme $child $t }
}

function Set-Theme {
    $t = Get-Palette
    foreach ($f in @($script:allForms)) {
        if ($f.IsDisposed) { continue }
        Set-ControlTheme $f $t
        if ($f.IsHandleCreated) {
            $on = [int]$t.Dark
            if ([Mouseembler.Native]::DwmSetWindowAttribute($f.Handle, 20, [ref]$on, 4) -ne 0) {
                [void][Mouseembler.Native]::DwmSetWindowAttribute($f.Handle, 19, [ref]$on, 4)
            }
            $f.Invalidate($true)
        }
    }
}

# ---------------------------------------------------------------- small UI builders (flat, square, boxy)

$FontBody = New-Object System.Drawing.Font('Segoe UI', 9.5)
$FontTitle = New-Object System.Drawing.Font('Segoe UI Semibold', 15)
$FontCard = New-Object System.Drawing.Font('Segoe UI Semibold', 11)
$FontSmall = New-Object System.Drawing.Font('Segoe UI', 8.5)

function New-AppForm([string]$title, [int]$w, [int]$h) {
    $f = New-Object System.Windows.Forms.Form
    $f.Text = $title; $f.Font = $FontBody; $f.StartPosition = 'CenterScreen'
    $f.ClientSize = New-Object System.Drawing.Size($w, [Math]::Min($h, [System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea.Height - 60))
    if ($AppIcon) { $f.Icon = $AppIcon }
    $f.Add_HandleCreated({ Set-Theme })
    $script:allForms.Add($f)
    return $f
}

function New-Card($parent, [string]$title, [int]$x, [int]$y, [int]$w, [int]$h) {
    $p = New-Object System.Windows.Forms.Panel
    $p.Tag = 'card'; $p.Location = New-Object System.Drawing.Point($x, $y); $p.Size = New-Object System.Drawing.Size($w, $h)
    $p.Anchor = 'Top,Left,Right'
    # Yellow highlight down the left edge of every section, and under its title.
    $strip = New-Object System.Windows.Forms.Panel
    $strip.Tag = 'strip'; $strip.Location = New-Object System.Drawing.Point(0, 0); $strip.Size = New-Object System.Drawing.Size(4, $h); $strip.Anchor = 'Top,Bottom,Left'
    $p.Controls.Add($strip)
    if ($title) {
        $l = New-Object System.Windows.Forms.Label
        $l.Text = $title; $l.Tag = 'cardtitle'; $l.Font = $FontCard; $l.AutoSize = $true; $l.Location = New-Object System.Drawing.Point(16, 12)
        $p.Controls.Add($l)
        $rule = New-Object System.Windows.Forms.Panel
        $rule.Tag = 'rule'; $rule.Location = New-Object System.Drawing.Point(17, 35); $rule.Size = New-Object System.Drawing.Size(36, 3)
        $p.Controls.Add($rule)
    }
    $parent.Controls.Add($p)
    return $p
}

function New-Text($parent, [string]$text, [int]$x, [int]$y, [string]$style = 'muted', [int]$w = 0) {
    $l = New-Object System.Windows.Forms.Label
    $l.Text = $text; $l.Tag = $style; $l.Location = New-Object System.Drawing.Point($x, $y)
    if ($w -gt 0) { $l.Size = New-Object System.Drawing.Size($w, 20); $l.AutoEllipsis = $true; $l.Anchor = 'Top,Left,Right' } else { $l.AutoSize = $true }
    $parent.Controls.Add($l)
    return $l
}

function New-Box($parent, [string]$text, [int]$x, [int]$y, [int]$w) {
    $t = New-Object System.Windows.Forms.TextBox
    $t.Text = $text; $t.Location = New-Object System.Drawing.Point($x, $y); $t.Width = $w; $t.Anchor = 'Top,Left,Right'
    $parent.Controls.Add($t)
    return $t
}

function New-Btn($parent, [string]$text, [int]$x, [int]$y, [int]$w, [int]$h = 30, [string]$style = '') {
    $b = New-Object System.Windows.Forms.Button
    $b.Text = $text; $b.Tag = $style; $b.Location = New-Object System.Drawing.Point($x, $y); $b.Size = New-Object System.Drawing.Size($w, $h)
    $b.Cursor = [System.Windows.Forms.Cursors]::Hand
    $parent.Controls.Add($b)
    return $b
}

function Select-Folder([string]$start, [string]$description = '') {
    $d = New-Object System.Windows.Forms.FolderBrowserDialog
    if ($description) { $d.Description = $description }
    if ($start -and (Test-Path $start)) { $d.SelectedPath = $start }
    if ($d.ShowDialog() -eq 'OK') { return $d.SelectedPath }
    return $null
}

function Show-Message([string]$text, [string]$buttons = 'OK') {
    [System.Windows.Forms.MessageBox]::Show($text, $AppName, $buttons)
}

# Asks for the folder with the person's own Poiyomi Pro package and remembers it. $false when they cancel.
function Select-PoiyomiProFolder {
    while ($true) {
        $r = Select-Folder ([string]$settings.poiyomiProFolder) 'Poiyomi Pro is a paid shader. Choose the folder with your own Poiyomi Pro .unitypackage (subfolders are searched too).'
        if (-not $r) { return $false }
        [System.Windows.Forms.Cursor]::Current = [System.Windows.Forms.Cursors]::WaitCursor
        $pro = Find-PoiyomiPro $r
        [System.Windows.Forms.Cursor]::Current = [System.Windows.Forms.Cursors]::Default
        if ($pro) { $settings.poiyomiProFolder = $r; Save-Settings; return $true }
        if ((Show-Message "There is no Poiyomi Pro .unitypackage in that folder:`r`n$r`r`n`r`nIf your download is a .zip, extract it first. Choose another folder?" 'OKCancel') -ne 'OK') { return $false }
    }
}

# ---------------------------------------------------------------- Marshmallow PB (the person's own copy)

# Remembers a picked file or folder if Marshmallow PB is really in it. Returns $true when it was saved.
function Set-MarshmallowPath([string]$path) {
    if (-not $path) { return $false }
    $found = Get-MarshmallowPackages $path
    if ($found.Error) { Show-Message "$($found.Error)`r`n`r`nPick the Marshmallow PB .unitypackage or .zip you downloaded from Booth, or the folder it is in." | Out-Null; return $false }
    $settings.marshmallowPath = $path; Save-Settings
    return $true
}

function Select-MarshmallowFile {
    $d = New-Object System.Windows.Forms.OpenFileDialog
    $d.Title = 'Pick your Marshmallow PB package'; $d.Filter = 'Marshmallow PB (*.unitypackage;*.zip)|*.unitypackage;*.zip'
    if ($d.ShowDialog() -eq 'OK') { return $d.FileName }
    return $null
}

# Asks where Marshmallow PB is, or offers to buy it. Returns $true once a working location is saved.
function Show-MarshmallowPrompt {
    $f = New-AppForm 'Marshmallow chest physics' 620 270
    $f.FormBorderStyle = 'FixedDialog'; $f.MaximizeBox = $false; $f.MinimizeBox = $false
    $t = New-Text $f 'Where is your copy of Marshmallow PB?' 20 18 'text'; $t.Font = $FontCard
    $m = New-Text $f ('Pick the file you downloaded from Booth (.unitypackage or .zip), or the folder it is in. A folder also picks up the ' +
        'additional avatar presets. Mouseembler remembers it; you can change it later in Settings.') 20 48 'muted'
    $m.AutoSize = $false; $m.Size = New-Object System.Drawing.Size(580, 56)
    $file = New-Btn $f 'Choose file…' 20 114 140 34 'primary'
    $folder = New-Btn $f 'Choose folder…' 170 114 140 34
    $n = New-Text $f 'Don''t have it? It is a paid asset by wataameya, sold on Booth. Buy and download it there, then pick it here.' 20 164 'muted'
    $n.AutoSize = $false; $n.Size = New-Object System.Drawing.Size(580, 38)
    $buy = New-Btn $f 'Buy it on Booth…' 20 214 180 34
    $cancel = New-Btn $f 'Cancel' 500 214 100 34
    $file.Add_Click({ if (Set-MarshmallowPath (Select-MarshmallowFile)) { $f.DialogResult = 'OK' } })
    $folder.Add_Click({ if (Set-MarshmallowPath (Select-Folder $settings.marshmallowPath)) { $f.DialogResult = 'OK' } })
    # The window stays open, so the file can be picked once it is bought and downloaded.
    $buy.Add_Click({ Start-Process $MarshmallowUrl })
    $cancel.Add_Click({ $f.DialogResult = 'Cancel' })
    return ($f.ShowDialog() -eq 'OK')
}

# ---------------------------------------------------------------- Unity install worker (used by setup and settings)

$script:unityJob = $null
$unityTimer = New-Object System.Windows.Forms.Timer
$unityTimer.Interval = 1000
$unityTimer.Add_Tick({
    $j = $script:unityJob
    if (-not $j) { $unityTimer.Stop(); return }
    $lines = @(Get-Content $j.Log -Encoding utf8 -ErrorAction SilentlyContinue)
    for ($i = $j.Seen; $i -lt $lines.Count; $i++) {
        if ($lines[$i] -match '^@@UNITY (.+)$') { $settings.unityPath = $Matches[1]; Save-Settings }
        if ($lines[$i].Trim()) { $j.Label.Text = ($lines[$i] -replace '^@@(STATUS|UNITY) ', '' -replace '^\[\d\d:\d\d:\d\d\]\s*', '') }
    }
    $j.Seen = $lines.Count
    if ($j.Proc.HasExited) {
        $unityTimer.Stop(); $script:unityJob = $null
        $ok = $j.Proc.ExitCode -eq 0
        $j.Button.Enabled = $true
        if ($ok) { $j.Box.Text = $settings.unityPath; $j.Label.Text = 'Unity is installed. Open Unity Hub once to sign in and add the free Personal licence.' }
        $j.Status.Text = Get-UnityStatusText
    }
})

# Installs Unity in a hidden worker and reports into the given controls.
function Start-UnityInstall($button, $label, $box, $status) {
    if ($script:unityJob) { return }
    $log = Join-Path $env:TEMP ("Mouseembler-unity-{0:yyyyMMdd-HHmmss}.log" -f (Get-Date))
    $plats = (@($settings.platforms) -join ',')
    $p = Start-Process powershell.exe -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$ScriptPath`"", '-InstallUnity', '-Platforms', $plats) `
        -WindowStyle Hidden -PassThru -RedirectStandardOutput $log -RedirectStandardError "$log.err"
    $null = $p.Handle
    $button.Enabled = $false; $label.Text = 'Starting…'
    $script:unityJob = @{ Proc = $p; Log = $log; Seen = 0; Button = $button; Label = $label; Box = $box; Status = $status }
    $unityTimer.Start()
}

function Get-UnityStatusText {
    $u = try { Find-Unity $settings.unityPath } catch { $null }
    $lic = Test-UnityLicense
    if (-not $u) { return "Unity $UnityVersion not found." }
    return "Unity $(Get-UnityExeVersion $u) found." + $(if ($lic) { ' Licence found.' } else { ' No licence found yet: open Unity Hub, sign in and add a free Personal licence.' })
}

# ---------------------------------------------------------------- setup wizard (first run, or Settings > Run setup again)

function Show-SetupWizard {
    $f = New-AppForm "$AppName setup" 720 540
    $f.FormBorderStyle = 'FixedSingle'; $f.MaximizeBox = $false

    $header = New-Object System.Windows.Forms.Panel
    $header.Tag = 'header'; $header.Dock = 'Top'; $header.Height = 72
    if ($AppIcon) {
        $pic = New-Object System.Windows.Forms.PictureBox
        $pic.Image = (New-AppImage); $pic.SizeMode = 'Zoom'; $pic.Padding = New-Object System.Windows.Forms.Padding(2)
        $pic.Location = New-Object System.Drawing.Point(20, 12); $pic.Size = New-Object System.Drawing.Size(48, 48)
        $header.Controls.Add($pic)
    }
    $ht = New-Text $header 'Setup' 80 12 'text'; $ht.Font = $FontTitle
    $hs = New-Text $header '' 82 44 'muted'
    $f.Controls.Add($header)

    $pages = @()
    function New-Page { $p = New-Object System.Windows.Forms.Panel; $p.Location = New-Object System.Drawing.Point(0, 72); $p.Size = New-Object System.Drawing.Size(720, 410); $p.Visible = $false; $f.Controls.Add($p); return $p }

    # 1. Welcome
    $p1 = New-Page; $pages += , @($p1, 'Welcome')
    $c = New-Card $p1 '' 20 16 680 370
    New-Text $c "Welcome to $AppName." 16 16 'text' 640 | Out-Null
    $w = New-Text $c ("This short setup picks the platforms you make avatars for, finds or installs Unity, and chooses where " +
        "projects go. You can change all of it later in Settings.`r`n`r`nYou will need:`r`n" +
        "  •  an internet connection (Unity and the VRChat tools are downloaded),`r`n" +
        "  •  a free Unity account (Unity asks you to sign in once, for its free Personal licence),`r`n" +
        "  •  a VRChat account, to log in to the VRChat SDK inside Unity when you upload.") 16 46 'muted'
    $w.AutoSize = $false; $w.Size = New-Object System.Drawing.Size(640, 200)

    # 2. Platforms
    $p2 = New-Page; $pages += , @($p2, 'Platforms')
    $c = New-Card $p2 'Which platforms do you make avatars for?' 20 16 680 370
    $chkPc = New-Object System.Windows.Forms.CheckBox; $chkPc.Text = 'VRChat PC'; $chkPc.Checked = $true; $chkPc.Enabled = $false
    $chkPc.Location = New-Object System.Drawing.Point(16, 52); $chkPc.AutoSize = $true; $c.Controls.Add($chkPc)
    $chkQuest = New-Object System.Windows.Forms.CheckBox; $chkQuest.Text = 'VRChat Quest / Android (installs Unity''s Android support, about 3 GB extra)'
    $chkQuest.Checked = @($settings.platforms) -contains 'vrchat-quest'; $chkQuest.Location = New-Object System.Drawing.Point(16, 82); $chkQuest.AutoSize = $true; $c.Controls.Add($chkQuest)
    $chkCvr = New-Object System.Windows.Forms.CheckBox; $chkCvr.Text = 'ChilloutVR (coming in a later version)'; $chkCvr.Enabled = $false
    $chkCvr.Location = New-Object System.Drawing.Point(16, 112); $chkCvr.AutoSize = $true; $c.Controls.Add($chkCvr)
    $pn = New-Text $c 'VRChat PC scenes are built today. Quest scenes come in a later version; ticking Quest now installs what it will need.' 16 150 'muted'
    $pn.AutoSize = $false; $pn.Size = New-Object System.Drawing.Size(640, 40)

    # 3. Unity
    $p3 = New-Page; $pages += , @($p3, 'Unity')
    $c = New-Card $p3 "Unity $UnityVersion (the version VRChat uses)" 20 16 680 370
    $uStatus = New-Text $c (Get-UnityStatusText) 16 48 'text' 640
    New-Text $c 'Unity.exe' 16 82 'muted' | Out-Null
    $uBox = New-Box $c ($(try { Find-Unity $settings.unityPath } catch { '' })) 16 104 540
    $uBrowse = New-Btn $c 'Browse…' 564 102 100
    $uInstall = New-Btn $c 'Install Unity automatically' 16 142 240 34 'primary'
    $uHub = New-Btn $c 'Open Unity Hub to sign in' 266 142 220 34
    $uLog = New-Text $c '' 16 186 'muted' 640
    $uNote = New-Text $c ("If automatic detection missed your Unity, use Browse to pick its Unity.exe (usually in " +
        "C:\Program Files\Unity\Hub\Editor\$UnityVersion\Editor). The first time, Unity Hub asks you to sign in " +
        "and to add a free Personal licence (Hub > Preferences > Licenses > Add). Builds cannot start until that is done.") 16 214 'muted'
    $uNote.AutoSize = $false; $uNote.Size = New-Object System.Drawing.Size(640, 80)
    $uBrowse.Add_Click({
        $d = New-Object System.Windows.Forms.OpenFileDialog; $d.Filter = 'Unity.exe|Unity.exe'
        if ($d.ShowDialog() -eq 'OK') { $uBox.Text = $d.FileName }
    })
    $uBox.Add_TextChanged({ if (Test-Path $uBox.Text) { $settings.unityPath = $uBox.Text; Save-Settings; $uStatus.Text = Get-UnityStatusText } })
    $uHub.Add_Click({ if (Test-Path $HubExe) { Start-Process $HubExe } else { Start-Process 'https://unity.com/download' } })
    $uInstall.Add_Click({
        $settings.platforms = @('vrchat-pc') + @(if ($chkQuest.Checked) { 'vrchat-quest' }); Save-Settings
        Start-UnityInstall $uInstall $uLog $uBox $uStatus
    })

    # 4. Folders
    $p4 = New-Page; $pages += , @($p4, 'Folders')
    $c = New-Card $p4 'Where should projects and shaders come from?' 20 16 680 370
    New-Text $c 'Folder for new Unity projects' 16 50 'muted' | Out-Null
    $pBox = New-Box $c $settings.projectsFolder 16 72 540
    $pBrowse = New-Btn $c 'Browse…' 564 70 100
    $pBrowse.Add_Click({ $r = Select-Folder $pBox.Text; if ($r) { $pBox.Text = $r } })
    New-Text $c 'Other paid shaders you own (optional). For Poiyomi Pro, pick it as the shader and choose its folder.' 16 112 'muted' 640 | Out-Null
    $sBox = New-Object System.Windows.Forms.ListBox; $sBox.Location = New-Object System.Drawing.Point(16, 136); $sBox.Size = New-Object System.Drawing.Size(540, 110)
    foreach ($s in @($settings.shaderPaths)) { if ($s) { [void]$sBox.Items.Add($s) } }
    $c.Controls.Add($sBox)
    $sAdd = New-Btn $c 'Add file…' 564 136 100
    $sAdd.Add_Click({ $d = New-Object System.Windows.Forms.OpenFileDialog; $d.Filter = 'Unity packages (*.unitypackage)|*.unitypackage'; if ($d.ShowDialog() -eq 'OK') { [void]$sBox.Items.Add($d.FileName) } })
    $sRem = New-Btn $c 'Remove' 564 172 100
    $sRem.Add_Click({ if ($sBox.SelectedIndex -ge 0) { $sBox.Items.RemoveAt($sBox.SelectedIndex) } })
    $vccChk = New-Object System.Windows.Forms.CheckBox; $vccChk.AutoSize = $true; $vccChk.Location = New-Object System.Drawing.Point(16, 262)
    $vccChk.Text = 'Also add each new project to the VRChat Creator Companion / ALCOM project list'
    $vccChk.Checked = [bool]$settings.addToVcc
    if (-not (Test-VccInstalled)) { $vccChk.Checked = $false; $vccChk.Enabled = $false; $vccChk.Text += ' (neither is installed)' }
    $c.Controls.Add($vccChk)
    New-Text $c 'Handy if you also manage projects there. The VCC and ALCOM share one list, so this covers both.' 34 286 'muted' 620 | Out-Null
    New-Text $c 'Default shader for new projects (you pick one per project on the main window)' 16 318 'muted' | Out-Null
    $defShader = New-Object System.Windows.Forms.ComboBox; $defShader.DropDownStyle = 'DropDownList'
    $defShader.Location = New-Object System.Drawing.Point(16, 338); $defShader.Width = 300
    $defChoices = @($FreeShaders.Keys) + $PoiyomiPro
    foreach ($k in $defChoices) { [void]$defShader.Items.Add((Get-ShaderLabel $k)) }
    $defShader.SelectedIndex = [Math]::Max(0, [array]::IndexOf($defChoices, [string]$settings.defaultShader))
    $defShader.Add_SelectionChangeCommitted({
        if ($defChoices[$defShader.SelectedIndex] -eq $PoiyomiPro -and -not (Select-PoiyomiProFolder)) { $defShader.SelectedIndex = 0 }
    })
    $c.Controls.Add($defShader)

    # 5. Updates
    $p5 = New-Page; $pages += , @($p5, 'Updates')
    $c = New-Card $p5 'Updates' 20 16 680 370
    $upd = New-Object System.Windows.Forms.CheckBox; $upd.Text = 'Check for new versions automatically when Mouseembler starts'
    $upd.Checked = [bool]$settings.autoUpdate; $upd.Location = New-Object System.Drawing.Point(16, 52); $upd.AutoSize = $true; $c.Controls.Add($upd)
    $un = New-Text $c 'You can change this any time in Settings. Updates are never installed without asking you first.' 16 86 'muted' 640

    # navigation
    $back = New-Btn $f 'Back' 420 494 90
    $next = New-Btn $f 'Next' 520 494 180 30 'primary'
    $script:page = 0
    $show = {
        for ($i = 0; $i -lt $pages.Count; $i++) { $pages[$i][0].Visible = ($i -eq $script:page) }
        $hs.Text = "Step $($script:page + 1) of $($pages.Count): $($pages[$script:page][1])"
        $back.Enabled = $script:page -gt 0
        $next.Text = if ($script:page -eq $pages.Count - 1) { 'Finish' } else { 'Next' }
    }
    $back.Add_Click({ $script:page--; & $show })
    $next.Add_Click({
        if ($script:page -lt $pages.Count - 1) { $script:page++; & $show; return }
        $settings.platforms = @('vrchat-pc') + @(if ($chkQuest.Checked) { 'vrchat-quest' })
        if ($uBox.Text -and (Test-Path $uBox.Text)) { $settings.unityPath = $uBox.Text }
        $settings.projectsFolder = $pBox.Text
        $settings.shaderPaths = @($sBox.Items | ForEach-Object { [string]$_ })
        $settings.autoUpdate = $upd.Checked
        $settings.addToVcc = $vccChk.Checked
        $settings.defaultShader = $defChoices[$defShader.SelectedIndex]
        $settings.setupDone = $true
        Save-Settings
        $f.DialogResult = 'OK'; $f.Close()
    })
    & $show
    [void]$f.ShowDialog()
}

# ---------------------------------------------------------------- updates

function Invoke-UpdateCheck([bool]$manual) {
    try {
        $r = Get-LatestRelease
    } catch {
        if ($manual) { Show-Message "Could not check for updates: $($_.Exception.Message)" | Out-Null }
        return
    }
    if (-not (Test-NewerVersion $r.Version $AppVersion)) {
        if ($manual) { Show-Message "You have the newest version ($AppVersion)." | Out-Null }
        return
    }
    if (-not $manual -and $settings.skippedVersion -eq $r.Version) { return }
    $answer = Show-Message "Version $($r.Version) is available (you have $AppVersion).`r`n`r`n$($r.Notes)`r`n`r`nInstall it now? (Yes = install, No = skip this version)" 'YesNoCancel'
    if ($answer -eq 'No') { $settings.skippedVersion = $r.Version; Save-Settings; return }
    if ($answer -ne 'Yes') { return }
    if (-not $r.Url) { Start-Process $r.Page; return }
    $setup = Join-Path $env:TEMP "MouseemblerSetup-$($r.Version).exe"
    try { Invoke-WebRequest $r.Url -OutFile $setup -UseBasicParsing } catch { Show-Message "Download failed: $($_.Exception.Message)" | Out-Null; return }
    Start-Process $setup -ArgumentList '/SILENT', '/CLOSEAPPLICATIONS'
    [System.Windows.Forms.Application]::Exit()
}

# ---------------------------------------------------------------- settings window

function Show-Settings {
    $f = New-AppForm "$AppName settings" 720 1020
    $f.FormBorderStyle = 'FixedSingle'; $f.MaximizeBox = $false; $f.AutoScroll = $true
    $f.AutoScrollMargin = New-Object System.Drawing.Size(0, 20)   # room under the last section
    $note = New-Text $f 'Changes are saved as you make them.' 22 10 'muted'

    $c = New-Card $f 'Appearance' 20 36 680 90
    $x = 16
    foreach ($opt in @(@('system', 'Same as Windows'), @('light', 'Light'), @('dark', 'Dark'))) {
        $rb = New-Object System.Windows.Forms.RadioButton
        $rb.Text = $opt[1]; $rb.Tag = $opt[0]; $rb.AutoSize = $true; $rb.Location = New-Object System.Drawing.Point($x, 50)
        $rb.Checked = ($settings.theme -eq $opt[0])
        $rb.Add_CheckedChanged({ if ($this.Checked) { $settings.theme = [string]$this.Tag; Save-Settings; Set-Theme } })
        $c.Controls.Add($rb); $x += 170
    }

    $c = New-Card $f 'Updates' 20 136 680 100
    $upd = New-Object System.Windows.Forms.CheckBox; $upd.Text = 'Check for new versions automatically'
    $upd.Checked = [bool]$settings.autoUpdate; $upd.AutoSize = $true; $upd.Location = New-Object System.Drawing.Point(16, 52)
    $upd.Add_CheckedChanged({ $settings.autoUpdate = $upd.Checked; Save-Settings })
    $c.Controls.Add($upd)
    $chk = New-Btn $c 'Check now' 540 46 124
    $chk.Add_Click({ Invoke-UpdateCheck $true })
    New-Text $c "Installed version: $AppVersion" 300 54 'muted' | Out-Null

    $c = New-Card $f 'Unity' 20 246 680 150
    $uStatus = New-Text $c (Get-UnityStatusText) 16 44 'text' 640
    $uBox = New-Box $c ($(try { Find-Unity $settings.unityPath } catch { $settings.unityPath })) 16 72 432
    $uBrowse = New-Btn $c 'Browse…' 456 70 100
    $uFind = New-Btn $c 'Find again' 564 70 100
    $uInstall = New-Btn $c 'Install Unity' 16 106 160
    $uHub = New-Btn $c 'Open Unity Hub' 184 106 160
    $uLog = New-Text $c '' 352 112 'muted' 312
    $uBox.Add_TextChanged({ if (Test-Path $uBox.Text) { $settings.unityPath = $uBox.Text; Save-Settings; $uStatus.Text = Get-UnityStatusText } })
    $uBrowse.Add_Click({ $d = New-Object System.Windows.Forms.OpenFileDialog; $d.Filter = 'Unity.exe|Unity.exe'; if ($d.ShowDialog() -eq 'OK') { $uBox.Text = $d.FileName } })
    $uFind.Add_Click({ $settings.unityPath = ''; $uBox.Text = $(try { Find-Unity '' } catch { '' }); $uStatus.Text = Get-UnityStatusText })
    $uHub.Add_Click({ if (Test-Path $HubExe) { Start-Process $HubExe } else { Start-Process 'https://unity.com/download' } })
    $uInstall.Add_Click({
        Start-UnityInstall $uInstall $uLog $uBox $uStatus
    })

    $c = New-Card $f 'Projects folder' 20 406 680 116
    $pBox = New-Box $c $settings.projectsFolder 16 46 540
    $pBrowse = New-Btn $c 'Browse…' 564 44 100
    $vccChk = New-Object System.Windows.Forms.CheckBox; $vccChk.AutoSize = $true; $vccChk.Location = New-Object System.Drawing.Point(16, 82)
    $vccChk.Text = 'Add new projects to the VRChat Creator Companion / ALCOM project list'
    $vccChk.Checked = [bool]$settings.addToVcc
    if (-not (Test-VccInstalled)) { $vccChk.Enabled = $false; $vccChk.Text += ' (neither is installed)' }
    $vccChk.Add_CheckedChanged({ $settings.addToVcc = $vccChk.Checked; Save-Settings })
    $c.Controls.Add($vccChk)
    $pBox.Add_TextChanged({ $settings.projectsFolder = $pBox.Text; Save-Settings })
    $pBrowse.Add_Click({ $r = Select-Folder $pBox.Text; if ($r) { $pBox.Text = $r } })

    $c = New-Card $f 'Paid / extra shaders (pick one per project on the main window)' 20 532 680 160
    $sBox = New-Object System.Windows.Forms.ListBox; $sBox.Location = New-Object System.Drawing.Point(16, 44); $sBox.Size = New-Object System.Drawing.Size(540, 100)
    foreach ($s in @($settings.shaderPaths)) { if ($s) { [void]$sBox.Items.Add($s) } }
    $c.Controls.Add($sBox)
    $saveShaders = { $settings.shaderPaths = @($sBox.Items | ForEach-Object { [string]$_ }); Save-Settings }
    $sFile = New-Btn $c 'Add file…' 564 44 100
    $sFile.Add_Click({ $d = New-Object System.Windows.Forms.OpenFileDialog; $d.Filter = 'Unity packages (*.unitypackage)|*.unitypackage'; if ($d.ShowDialog() -eq 'OK') { [void]$sBox.Items.Add($d.FileName); & $saveShaders } })
    $sFolder = New-Btn $c 'Add folder…' 564 80 100
    $sFolder.Add_Click({ $r = Select-Folder ''; if ($r) { [void]$sBox.Items.Add($r); & $saveShaders } })
    $sRem = New-Btn $c 'Remove' 564 116 100
    $sRem.Add_Click({ if ($sBox.SelectedIndex -ge 0) { $sBox.Items.RemoveAt($sBox.SelectedIndex); & $saveShaders } })

    $c = New-Card $f 'Platforms and setup' 20 702 680 80
    $quest = New-Object System.Windows.Forms.CheckBox; $quest.Text = 'VRChat Quest / Android'; $quest.AutoSize = $true
    $quest.Checked = @($settings.platforms) -contains 'vrchat-quest'; $quest.Location = New-Object System.Drawing.Point(16, 46)
    $quest.Add_CheckedChanged({ $settings.platforms = @('vrchat-pc') + @(if ($quest.Checked) { 'vrchat-quest' }); Save-Settings })
    $c.Controls.Add($quest)
    $again = New-Btn $c 'Run setup again' 504 40 160
    $again.Add_Click({ $f.Close(); Show-SetupWizard; Update-MainInfo })

    # Package versions: newest compatible by default, or a specific version.
    $c = New-Card $f 'Package versions' 20 792 680 212
    New-Text $c 'New projects get the newest version that works with Unity 2022.3, unless you pick one here.' 16 40 'muted' 640 | Out-Null
    $index = try { Get-VpmIndex -PreferCache } catch { $null }
    $y = 68
    foreach ($pkg in @(@('com.vrchat.avatars', 'VRChat Avatars SDK'), @('nadena.dev.modular-avatar', 'Modular Avatar'),
            @('com.anatawa12.avatar-optimizer', 'AAO Avatar Optimizer'), @('com.ramtype0.meshia.mesh-simplification', 'Meshia'))) {
        New-Text $c $pkg[1] 16 ($y + 4) 'text' | Out-Null
        $cb = New-Object System.Windows.Forms.ComboBox
        $cb.DropDownStyle = 'DropDownList'; $cb.Location = New-Object System.Drawing.Point(220, $y); $cb.Width = 444; $cb.Tag = $pkg[0]
        $versions = if ($index) { @(Get-CompatibleVersions $index $pkg[0]) } else { @() }
        $latest = if ($versions.Count) { " ($($versions[0]))" } else { '' }
        [void]$cb.Items.Add("Newest compatible$latest")
        foreach ($v in $versions) { [void]$cb.Items.Add($v) }
        $pin = [string]$settings.packageVersions[$pkg[0]]
        if ($pin -and -not $cb.Items.Contains($pin)) { [void]$cb.Items.Add($pin) }
        $cb.SelectedIndex = if ($pin) { $cb.Items.IndexOf($pin) } else { 0 }
        $cb.Add_SelectedIndexChanged({
            $settings.packageVersions[[string]$this.Tag] = if ($this.SelectedIndex -le 0) { '' } else { [string]$this.SelectedItem }
            Save-Settings
        })
        $c.Controls.Add($cb)
        $y += 34
    }
    if (-not $index) { New-Text $c 'Could not load the version lists (offline?). Builds still use the newest compatible versions.' 16 ($y + 4) 'muted' 640 | Out-Null }

    # VRM export: author name written into the files, and the VRM version the AI companion app reads.
    $c = New-Card $f 'VRM export' 20 1016 680 132
    New-Text $c 'Author name in the VRM files' 16 48 'text' | Out-Null
    $authorBox = New-Box $c ([string]$settings.vrmAuthor) 260 44 404
    $authorBox.Add_TextChanged({ $settings.vrmAuthor = $authorBox.Text; Save-Settings })
    New-Text $c 'AI companion app reads' 16 86 'text' | Out-Null
    $vv = New-Object System.Windows.Forms.ComboBox
    $vv.DropDownStyle = 'DropDownList'; $vv.Location = New-Object System.Drawing.Point(260, 82); $vv.Width = 404
    [void]$vv.Items.Add('VRM 1.0 (three-vrm, Unity, Godot; recommended)'); [void]$vv.Items.Add('VRM 0.x (older apps)')
    $vv.SelectedIndex = if ([string]$settings.vrmCompanionVersion -eq '0.x') { 1 } else { 0 }
    $vv.Add_SelectedIndexChanged({ $settings.vrmCompanionVersion = if ($vv.SelectedIndex -eq 1) { '0.x' } else { '1.0' }; Save-Settings })
    $c.Controls.Add($vv)

    # Blender: reduces the triangles of ranked scenes, without a window.
    $c = New-Card $f 'Blender' 20 1160 680 168
    $bUse = New-Object System.Windows.Forms.CheckBox; $bUse.AutoSize = $true; $bUse.Location = New-Object System.Drawing.Point(16, 44)
    $bUse.Text = 'Optimise ranked scenes with Blender (runs by itself, in the background)'
    $bUse.Checked = [bool]$settings.useBlender
    $bUse.Add_CheckedChanged({ $settings.useBlender = $bUse.Checked; Save-Settings })
    $c.Controls.Add($bUse)
    $bBox = New-Box $c ([string]$settings.blenderPath) 16 76 540
    $bBrowse = New-Btn $c 'Browse…' 564 74 100
    $bBox.Add_TextChanged({ if (-not $bBox.Text -or (Test-Path $bBox.Text)) { $settings.blenderPath = $bBox.Text; Save-Settings } })
    $bBrowse.Add_Click({ $d = New-Object System.Windows.Forms.OpenFileDialog; $d.Filter = 'blender.exe|blender.exe'; if ($d.ShowDialog() -eq 'OK') { $bBox.Text = $d.FileName } })
    New-Text $c 'Leave empty to use the Blender on this PC (5.2 or newer).' 16 112 'muted' 648 | Out-Null
    New-Text $c 'Without one, a build downloads it once from blender.org.' 16 134 'muted' 648 | Out-Null

    # Marshmallow PB: where the person's own copy is.
    $c = New-Card $f 'Marshmallow PB (chest physics)' 20 1340 680 116
    $mBox = New-Box $c ([string]$settings.marshmallowPath) 16 46 432; $mBox.ReadOnly = $true
    $mFile = New-Btn $c 'File…' 456 44 100
    $mFolder = New-Btn $c 'Folder…' 564 44 100
    New-Text $c 'Your own copy; nothing from it is included in Mouseembler.' 16 84 'muted' | Out-Null
    $mBuy = New-Btn $c 'Buy it on Booth…' 456 78 208
    $mFile.Add_Click({ if (Set-MarshmallowPath (Select-MarshmallowFile)) { $mBox.Text = $settings.marshmallowPath } })
    $mFolder.Add_Click({ if (Set-MarshmallowPath (Select-Folder $settings.marshmallowPath)) { $mBox.Text = $settings.marshmallowPath } })
    $mBuy.Add_Click({ Start-Process $MarshmallowUrl })

    $f.Add_FormClosed({ Update-MainInfo })
    [void]$f.ShowDialog()
}

# ---------------------------------------------------------------- main window

$form = New-AppForm $AppName 900 900
$form.MinimumSize = New-Object System.Drawing.Size(760, 600)

$header = New-Object System.Windows.Forms.Panel
$header.Tag = 'header'; $header.Dock = 'Top'; $header.Height = 76
# Sized to the window before anything is anchored to its right edge, or the anchor pushes it off screen.
$header.Width = $form.ClientSize.Width
if ($AppIcon) {
    $pic = New-Object System.Windows.Forms.PictureBox
    $pic.Image = (New-AppImage); $pic.SizeMode = 'Zoom'; $pic.Padding = New-Object System.Windows.Forms.Padding(2)
    $pic.Location = New-Object System.Drawing.Point(20, 14); $pic.Size = New-Object System.Drawing.Size(48, 48)
    $header.Controls.Add($pic)
}
$title = New-Text $header $AppName 80 12 'text'; $title.Font = $FontTitle
$sub = New-Text $header "Version $AppVersion  ·  turns a folder of Booth packages into ready-to-upload avatar scenes" 82 46 'muted'
$settingsBtn = New-Btn $header '⚙  Settings' ($form.ClientSize.Width - 140) 22 120 34
$settingsBtn.Anchor = 'Top,Right'
$form.Controls.Add($header)

$body = New-Object System.Windows.Forms.Panel
$body.Dock = 'Fill'; $body.AutoScroll = $true
$body.Size = New-Object System.Drawing.Size($form.ClientSize.Width, ($form.ClientSize.Height - 76))
$form.Controls.Add($body)
$body.BringToFront()
$W = 860

# Avatar card
$card = New-Card $body 'Avatar' 20 16 $W 168
New-Text $card 'Avatar assets folder (a base avatar and the outfits for it; .unitypackage or .zip, subfolders included)' 16 44 'muted' | Out-Null
$assetsBox = New-Box $card $settings.assetsFolder 16 66 ($W - 150)
$assetsBrowse = New-Btn $card 'Browse…' ($W - 124) 64 108; $assetsBrowse.Anchor = 'Top,Right'
$assetsBrowse.Add_Click({ $r = Select-Folder $assetsBox.Text; if ($r) { $assetsBox.Text = $r } })
New-Text $card 'Project name' 16 104 'muted' | Out-Null
$nameBox = New-Box $card '' 110 100 260; $nameBox.Anchor = 'Top,Left'
$info = New-Text $card '' 16 136 'muted' ($W - 32)

# Outfits card
# Shader card: the project's one toon shader, locked once the project is built.
$cardS = New-Card $body 'Shader' 20 178 $W 154
New-Text $cardS 'Every material in the project is converted to this shader. Poiyomi Pro is paid: you choose the folder with your own copy.' 16 40 'muted' ($W - 32) | Out-Null
$shaderBox = New-Object System.Windows.Forms.ComboBox
$shaderBox.DropDownStyle = 'DropDownList'; $shaderBox.Location = New-Object System.Drawing.Point(16, 62); $shaderBox.Width = 420
$cardS.Controls.Add($shaderBox)
$lockBtn = New-Object System.Windows.Forms.Button
$lockBtn.Location = New-Object System.Drawing.Point(444, 60); $lockBtn.Size = New-Object System.Drawing.Size(34, 27)
$lockBtn.FlatStyle = 'Flat'; $lockBtn.FlatAppearance.BorderSize = 0; $lockBtn.Tag = 'lock'; $lockBtn.Cursor = [System.Windows.Forms.Cursors]::Hand
$lockBtn.Font = New-Object System.Drawing.Font('Segoe UI Emoji', 11)
$cardS.Controls.Add($lockBtn)
$lockNote = New-Text $cardS '' 488 66 'muted' ($W - 504)
$tip = New-Object System.Windows.Forms.ToolTip
# The look: presets the shader's authors ship with it, put on each scene's own material copies.
New-Text $cardS 'Look' 16 98 'text' | Out-Null
$lookBox = New-Object System.Windows.Forms.ComboBox
$lookBox.DropDownStyle = 'DropDownList'; $lookBox.Location = New-Object System.Drawing.Point(60, 94); $lookBox.Width = 376
$cardS.Controls.Add($lookBox)
New-Text $cardS 'The shader''s own presets. Eyes and textures stay as they are.' 444 98 'muted' ($W - 460) | Out-Null
$proNote = New-Text $cardS '' 16 128 'muted' ($W - 180)
$proBtn = New-Btn $cardS 'Change folder…' ($W - 148) 122 132 27; $proBtn.Anchor = 'Top,Right'
$card2 = New-Card $body 'Outfits' 20 344 $W 338
New-Text $card2 'Outfit for the Excellent and Good scenes (worn all the time there; the base''s own clothes are removed), or All outfits' 16 44 'muted' | Out-Null
$outfitBox = New-Object System.Windows.Forms.ComboBox
$outfitBox.DropDownStyle = 'DropDownList'; $outfitBox.Location = New-Object System.Drawing.Point(16, 66); $outfitBox.Width = $W - 32; $outfitBox.Anchor = 'Top,Left,Right'
$card2.Controls.Add($outfitBox)
$faceBox = New-Object System.Windows.Forms.CheckBox
$faceBox.Text = 'Set up face and eye tracking (VRChat SDK built-in Face Tracking)'; $faceBox.AutoSize = $true
$faceBox.Location = New-Object System.Drawing.Point(16, 102); $faceBox.Checked = [bool]$settings.faceTracking
$faceBox.Add_CheckedChanged({ $settings.faceTracking = $faceBox.Checked; Save-Settings })
$card2.Controls.Add($faceBox)
$texBox = New-Object System.Windows.Forms.CheckBox
$texBox.Text = 'Limit texture sizes (main 1024, normal maps / masks 256)'; $texBox.AutoSize = $true
$texBox.Location = New-Object System.Drawing.Point(16, 130); $texBox.Checked = [bool]$settings.textureLimits
$texBox.Add_CheckedChanged({ $settings.textureLimits = $texBox.Checked; Save-Settings })
$card2.Controls.Add($texBox)
$mpbBox = New-Object System.Windows.Forms.CheckBox
$mpbBox.Text = 'Marshmallow chest physics (needs your own copy of Marshmallow PB)'; $mpbBox.AutoSize = $true
$mpbBox.Location = New-Object System.Drawing.Point(16, 158); $mpbBox.Checked = [bool]$settings.marshmallow
$card2.Controls.Add($mpbBox)
$mpbNote = New-Text $card2 '' 480 160 'muted' ($W - 496)
function Update-MarshmallowNote {
    $p = [string]$settings.marshmallowPath
    $mpbNote.Text = if (-not $p) { 'Asks for the file when you tick it.' } elseif (Test-Path -LiteralPath $p) { "Using $(Split-Path -Leaf $p) (change in Settings)" } else { 'File not found; pick it again in Settings.' }
    $tip.SetToolTip($mpbNote, $p)
}
Update-MarshmallowNote
$mpbBox.Add_CheckedChanged({
    # The first tick (or one after the file moved) asks for the location, or offers to buy it.
    if ($mpbBox.Checked -and (-not $settings.marshmallowPath -or -not (Test-Path -LiteralPath $settings.marshmallowPath))) {
        if (-not (Show-MarshmallowPrompt)) { $mpbBox.Checked = $false; return }
    }
    $settings.marshmallow = $mpbBox.Checked; Save-Settings
    Update-MarshmallowNote
})
New-Text $card2 'Combined outfits (optional): tick 2 or 3 outfits to put on one avatar together, switched in the menu' 16 190 'muted' | Out-Null
$comboList = New-Object System.Windows.Forms.CheckedListBox
$comboList.CheckOnClick = $true; $comboList.Location = New-Object System.Drawing.Point(16, 212); $comboList.Size = New-Object System.Drawing.Size(($W - 32), 110)
$comboList.Anchor = 'Top,Left,Right'
$card2.Controls.Add($comboList)
$comboList.Add_ItemCheck({
    param($s, $e)
    if ($e.NewValue -eq 'Checked' -and $comboList.CheckedItems.Count -ge 3) { $e.NewValue = 'Unchecked'; Show-Message 'Pick up to 3 outfits to combine.' | Out-Null }
    $n = $comboList.CheckedItems.Count + $(if ($e.NewValue -eq 'Checked') { 1 } else { -1 })
    $comboNote.Visible = $n -ge 2
})
# No system-blue selection bar in the list: ticking is what matters.
$comboList.Add_SelectedIndexChanged({ $comboList.BeginInvoke([Action]{ $comboList.ClearSelected() }) | Out-Null })

# Extra parts card: ears, tails and other add-ons, from the avatar folder and from any other folders.
$cardP = New-Card $body 'Extra parts' 20 576 $W 408
New-Text $cardP 'Ears, tails, hair and other add-ons kept in other folders. Add as many folders or files as you like, then tick what this avatar should wear.' 16 42 'muted' ($W - 32) | Out-Null
$partPaths = New-Object System.Windows.Forms.ListBox
$partPaths.Location = New-Object System.Drawing.Point(16, 66); $partPaths.Size = New-Object System.Drawing.Size(($W - 156), 94); $partPaths.Anchor = 'Top,Left,Right'
$partPaths.IntegralHeight = $false
# Each line shows the folder or file, and behind it why it gives no parts, when it doesn't.
$script:partSourceNotes = @{}
$partPaths.DrawMode = 'OwnerDrawFixed'; $partPaths.ItemHeight = 20
$partPaths.Add_DrawItem({
    param($s, $e)
    if ($e.Index -lt 0) { return }
    $p = Get-Palette
    $selected = ($e.State -band [System.Windows.Forms.DrawItemState]::Selected) -ne 0
    $b = New-Object System.Drawing.SolidBrush $(if ($selected) { $p.Accent } else { $p.Field })
    $e.Graphics.FillRectangle($b, $e.Bounds); $b.Dispose()
    $path = [string]$s.Items[$e.Index]; $note = [string]$script:partSourceNotes[$path]; $noteWidth = 0
    $middle = [System.Windows.Forms.TextFormatFlags]::VerticalCenter -bor [System.Windows.Forms.TextFormatFlags]::NoPrefix
    if ($note) {
        $noteWidth = [System.Windows.Forms.TextRenderer]::MeasureText($note, $s.Font).Width + 8
        $noteColor = if ($selected -or $p.Dark) { $p.Highlight } else { [System.Drawing.Color]::FromArgb(160, 60, 20) }
        [System.Windows.Forms.TextRenderer]::DrawText($e.Graphics, $note, $s.Font, (New-Object System.Drawing.Rectangle(($e.Bounds.Right - $noteWidth), $e.Bounds.Y, $noteWidth, $e.Bounds.Height)), $noteColor, $middle)
    }
    [System.Windows.Forms.TextRenderer]::DrawText($e.Graphics, $path, $s.Font, (New-Object System.Drawing.Rectangle(($e.Bounds.X + 2), $e.Bounds.Y, [Math]::Max(20, $e.Bounds.Width - $noteWidth - 4), $e.Bounds.Height)),
        $(if ($selected) { [System.Drawing.Color]::White } else { $p.Text }), ($middle -bor [System.Windows.Forms.TextFormatFlags]::PathEllipsis))
})
$partPaths.Add_Resize({ $partPaths.Invalidate() })
foreach ($p in @($settings.extraPartPaths)) { if ($p) { [void]$partPaths.Items.Add([string]$p) } }
$cardP.Controls.Add($partPaths)
$partAddDir = New-Btn $cardP 'Add folder…' ($W - 130) 66 114 28; $partAddDir.Anchor = 'Top,Right'
$partAddFile = New-Btn $cardP 'Add files…' ($W - 130) 99 114 28; $partAddFile.Anchor = 'Top,Right'
$partRemove = New-Btn $cardP 'Remove' ($W - 130) 132 114 28; $partRemove.Anchor = 'Top,Right'

$partGrid = New-Object System.Windows.Forms.DataGridView
$partGrid.Location = New-Object System.Drawing.Point(16, 172); $partGrid.Size = New-Object System.Drawing.Size(($W - 32), 186); $partGrid.Anchor = 'Top,Left,Right'
$partGrid.AllowUserToAddRows = $false; $partGrid.AllowUserToDeleteRows = $false; $partGrid.AllowUserToResizeRows = $false
$partGrid.RowHeadersVisible = $false; $partGrid.MultiSelect = $false; $partGrid.EditMode = 'EditOnEnter'
$partGrid.AutoSizeColumnsMode = 'Fill'; $partGrid.BorderStyle = 'FixedSingle'; $partGrid.RowTemplate.Height = 26
$partGrid.ColumnHeadersHeightSizeMode = 'DisableResizing'; $partGrid.ColumnHeadersHeight = 28
$partGrid.ColumnHeadersBorderStyle = 'Single'
$partSlotOf = [ordered]@{}
foreach ($s in 'ears', 'tail', 'ears,tail', 'hair', 'horns', 'wings', '') { $partSlotOf[(Get-SlotLabel $s)] = $s }
foreach ($col in @(@('use', 'Use', 'Check', 40), @('name', 'Package', 'Text', 270), @('where', 'Folder', 'Text', 170), @('slot', 'It is', 'Combo', 130), @('mode', 'On the avatar', 'Combo', 180))) {
    $dc = switch ($col[2]) {
        'Check' { New-Object System.Windows.Forms.DataGridViewCheckBoxColumn }
        'Text' { New-Object System.Windows.Forms.DataGridViewTextBoxColumn }
        'Combo' { New-Object System.Windows.Forms.DataGridViewComboBoxColumn }
    }
    $dc.Name = $col[0]; $dc.HeaderText = $col[1]; $dc.FillWeight = $col[3]; $dc.SortMode = 'NotSortable'
    if ($col[2] -eq 'Text') { $dc.ReadOnly = $true }
    if ($col[2] -eq 'Combo') { $dc.FlatStyle = 'Flat'; $dc.MinimumWidth = $col[3] }
    [void]$partGrid.Columns.Add($dc)
}
[void]$partGrid.Columns['slot'].Items.AddRange([object[]]@($partSlotOf.Keys))
[void]$partGrid.Columns['mode'].Items.AddRange([object[]]@($PartModes['add'], $PartModes['replace'], $PartModes['full']))
$cardP.Controls.Add($partGrid)
$partNote = New-Text $cardP 'Side by side: worn next to the avatar''s own, with a menu toggle. Replace: its own part is taken off.' 16 364 'muted' ($W - 32)
$partNote2 = New-Text $cardP 'Both go in every ticked rank. Full scene only: a menu toggle in the Full scene. The imported avatar is never changed.' 16 385 'muted' ($W - 32)

# Performance ranks card: which scenes to make.
$cardR = New-Card $body 'Performance ranks' 20 638 $W 118
New-Text $cardR 'A scene is made for each ticked rank. Ranked scenes drop whatever they need to reach that rank; Full keeps everything.' 16 42 'muted' ($W - 32) | Out-Null
$comboNote = New-Text $cardR 'Combined outfits get a scene per ticked rank too. Hidden outfits still count, so they may fall a little short.' 16 92 'muted' ($W - 32)
$comboNote.Visible = $false
$rankBoxes = [ordered]@{}
$rx = 16
foreach ($r in 'Excellent', 'Good', 'Medium', 'Poor', 'Full') {
    $cb = New-Object System.Windows.Forms.CheckBox
    $cb.Text = $r; $cb.AutoSize = $true; $cb.Location = New-Object System.Drawing.Point($rx, 66)
    $cb.Checked = (@($settings.ranks) -contains $r)
    $cb.Add_CheckedChanged({
        $settings.ranks = @($rankBoxes.Keys | Where-Object { $rankBoxes[$_].Checked })
        Save-Settings
    })
    $cardR.Controls.Add($cb)
    $rankBoxes[$r] = $cb
    $rx += 120
}

# VRM card: VRM files for apps outside VRChat. VRM has no menus, so each outfit becomes its own file.
$cardV = New-Card $body 'VRM export' 20 768 $W 122
New-Text $cardV 'Makes a .vrm for each outfit and the base''s own clothes, with MToon materials, expressions and spring bones.' 16 42 'muted' ($W - 32) | Out-Null
$vrmBoxes = [ordered]@{}
$vx = 16
foreach ($app in $VrmAppInfo.Keys) {
    $cb = New-Object System.Windows.Forms.CheckBox
    $cb.Text = $VrmAppInfo[$app].Label; $cb.Tag = $app; $cb.AutoSize = $true; $cb.Location = New-Object System.Drawing.Point($vx, 68)
    $cb.Checked = (@($settings.vrmApps) -contains $app)
    $tip.SetToolTip($cb, $VrmAppInfo[$app].Detail)
    $cb.Add_CheckedChanged({
        $settings.vrmApps = @($vrmBoxes.Keys | Where-Object { $vrmBoxes[$_].Checked })
        Save-Settings
    })
    $cardV.Controls.Add($cb)
    $vrmBoxes[$app] = $cb
    $vx += 200
}
$vrmNote = New-Text $cardV 'Saved in the project''s VRM Exports folder. Author name and the companion app''s VRM version are in Settings.' 16 94 'muted' ($W - 32)

# Build row
$buildBtn = New-Btn $body 'Build avatar project' 20 880 220 44 'primary'
$buildBtn.Font = $FontCard
$openBtn = New-Btn $body 'Open in Unity' 250 880 160 44
$openBtn.Enabled = $false

# Progress card
$card3 = New-Card $body 'Progress' 20 938 $W 330
$progress = New-Object System.Windows.Forms.ProgressBar
$progress.Location = New-Object System.Drawing.Point(16, 46); $progress.Size = New-Object System.Drawing.Size(($W - 32), 10); $progress.Anchor = 'Top,Left,Right'
$card3.Controls.Add($progress)
$stepLabel = New-Text $card3 'Ready.' 16 64 'text' ($W - 32)
$liveLabel = New-Text $card3 '' 16 86 'muted' ($W - 32)
$logBox = New-Object System.Windows.Forms.TextBox
$logBox.Multiline = $true; $logBox.ReadOnly = $true; $logBox.ScrollBars = 'Both'; $logBox.WordWrap = $false
$logBox.Font = New-Object System.Drawing.Font('Consolas', 9)
$logBox.Location = New-Object System.Drawing.Point(16, 112); $logBox.Size = New-Object System.Drawing.Size(($W - 32), 200); $logBox.Anchor = 'Top,Left,Right'
$card3.Controls.Add($logBox)

# Stacks the sections in this order, so adding or resizing one never needs the others moved by hand.
$stackY = 16
foreach ($row in @($card, $cardS, $card2, $cardP, $cardR, $cardV, @($buildBtn, $openBtn), $card3)) {
    foreach ($c in @($row)) { $c.Top = $stackY }
    $stackY += @($row)[0].Height + 12
}

# Cards follow the window width.
$body.Add_Resize({
    $w = [Math]::Max(700, $body.ClientSize.Width - 40)
    foreach ($c in @($card, $cardS, $card2, $cardP, $cardR, $cardV, $card3)) { $c.Width = $w }
})

function Update-MainInfo {
    Update-MarshmallowNote
    if (Get-Command Update-ShaderList -ErrorAction SilentlyContinue) { Update-ShaderList; Update-ShaderLock }
    $u = try { Find-Unity $settings.unityPath } catch { $null }
    # The folder last: it is the one that can be too long for the line.
    $info.Text = $(if ($u) { "Unity $(Get-UnityExeVersion $u)" } else { 'Unity not found (Settings)' }) +
        "  ·  $(@($settings.shaderPaths | Where-Object { $_ }).Count) extra shader package(s)  ·  Projects go in $($settings.projectsFolder)"
}

$firstOutfitLabel = '(the first outfit found)'
$allOutfitsLabel = '(All outfits: a scene for every rank of every outfit, one folder per outfit)'
function Update-OutfitList {
    $outfitBox.Items.Clear(); [void]$outfitBox.Items.Add($firstOutfitLabel); [void]$outfitBox.Items.Add($allOutfitsLabel)
    $comboList.Items.Clear()
    foreach ($o in (Get-OutfitCandidates $assetsBox.Text)) { [void]$outfitBox.Items.Add($o); [void]$comboList.Items.Add($o) }
    $outfitBox.SelectedIndex = 0
}
# ---------------------------------------------------------------- extra parts list

$script:partItems = @()
$script:partsLoading = $false
$script:partChoices = @(Get-PartChoices)
# Files added one by one are meant for this avatar, so they start ticked; a folder can hold a whole collection.
$script:partsJustAdded = @()
# The avatar folder the choices belong to; empty until there is one.
function Get-PartAvatar { if ($assetsBox.Text -and (Test-Path -LiteralPath $assetsBox.Text)) { $assetsBox.Text } else { '' } }
function Update-PartList {
    $script:partsLoading = $true
    try {
        [void]$partGrid.EndEdit()
        $partGrid.Rows.Clear()
        [System.Windows.Forms.Cursor]::Current = [System.Windows.Forms.Cursors]::WaitCursor
        $script:partItems = @(Get-PartCandidates $assetsBox.Text @($partPaths.Items | ForEach-Object { [string]$_ }))
        $avatar = Get-PartAvatar
        if ($avatar -and @($script:partChoices | Where-Object { -not $_.avatar }).Count) {
            $script:partChoices = @(Move-PartChoices $script:partChoices $avatar)
            Save-PartChoices $script:partChoices
        }
        foreach ($i in $script:partItems) {
            # A choice made for the zip also counts for the package unpacked from it.
            $mine = @($script:partChoices | Where-Object { [string]$_.avatar -eq $avatar })
            $saved = @($mine | Where-Object { $_.path -eq $i.Path }) + @($mine | Where-Object { $i.Zips -contains $_.path }) | Select-Object -First 1
            $justAdded = $script:partsJustAdded -contains $i.Path
            # In the avatar folder ears and tails were always added to the Full scene; that stays until changed.
            $use = if ($justAdded) { $true } elseif ($saved) { [bool]$saved.use } else { -not $i.Extra -and $i.Slots -ne 'hair' }
            $slots = if ($saved) { [string]$saved.slots } else { $i.Slots }
            $mode = if ($saved -and $PartModes.Contains([string]$saved.mode)) { [string]$saved.mode } elseif ($i.Slots -eq 'hair') { 'replace' } elseif ($i.Extra) { 'add' } else { 'full' }
            $label = Get-SlotLabel $slots
            if (-not $partSlotOf.Contains($label)) { $partSlotOf[$label] = $slots; [void]$partGrid.Columns['slot'].Items.Add($label) }
            $n = $partGrid.Rows.Add($use, $i.Name, $i.Where, $label, $PartModes[$mode])
            $partGrid.Rows[$n].Tag = $i
            foreach ($cell in 'name', 'where') { $partGrid.Rows[$n].Cells[$cell].ToolTipText = $i.Path }
        }
        # Remembered right away, or the tick of an added file would be gone the next time the window opens.
        if ($script:partsJustAdded.Count) {
            foreach ($row in $partGrid.Rows) { if ($script:partsJustAdded -contains $row.Tag.Path) { Set-PartChoice (Get-PartRow $row) } }
            $script:partsJustAdded = @()
            Save-PartChoices $script:partChoices
        }
        $partPaths.Invalidate()
    } finally { $script:partsLoading = $false; [System.Windows.Forms.Cursor]::Current = [System.Windows.Forms.Cursors]::Default }
}
function Get-PartRow($row) {
    $mode = @($PartModes.Keys | Where-Object { $PartModes[$_] -eq [string]$row.Cells['mode'].Value })[0]
    [pscustomobject]@{ avatar = [string](Get-PartAvatar); path = $row.Tag.Path; use = [bool]$row.Cells['use'].Value; slots = $partSlotOf[[string]$row.Cells['slot'].Value]; mode = $mode }
}
function Set-PartChoice($choice) {
    $script:partChoices = @($script:partChoices | Where-Object { $_.avatar -ne $choice.avatar -or $_.path -ne $choice.path }) + $choice
}
$partGrid.Add_CurrentCellDirtyStateChanged({ if ($partGrid.IsCurrentCellDirty) { [void]$partGrid.CommitEdit([System.Windows.Forms.DataGridViewDataErrorContexts]::Commit) } })
$partGrid.Add_DataError({ param($s, $e) $e.ThrowException = $false })
$partGrid.Add_CellValueChanged({
    param($s, $e)
    if ($script:partsLoading -or $e.RowIndex -lt 0) { return }
    $row = $partGrid.Rows[$e.RowIndex]
    $script:partsLoading = $true
    try {
        # Only a known body part has something to replace.
        $slot = [string]$row.Cells['slot'].Value; $mode = [string]$row.Cells['mode'].Value
        if ($mode -eq $PartModes['replace'] -and -not $partSlotOf[$slot]) {
            $row.Cells['mode'].Value = $PartModes['add']
            [void]$partGrid.RefreshEdit()   # the open drop-down keeps the refused choice otherwise
        }
    } finally { $script:partsLoading = $false }
    Set-PartChoice (Get-PartRow $row)
    Save-PartChoices $script:partChoices
})
# The tick boxes match the rest of the window (purple with a yellow tick).
$partGrid.Add_CellPainting({
    param($s, $e)
    if ($e.RowIndex -lt 0 -or $e.ColumnIndex -ne 0) { return }
    $e.PaintBackground($e.CellBounds, $false)
    $p = Get-Palette; $g = $e.Graphics
    $x = $e.CellBounds.X + [int](($e.CellBounds.Width - 14) / 2); $y = $e.CellBounds.Y + [int](($e.CellBounds.Height - 14) / 2)
    $on = [bool]$e.FormattedValue
    $fill = New-Object System.Drawing.SolidBrush $(if ($on) { $p.Accent } else { $p.Field })
    $pen = New-Object System.Drawing.Pen $(if ($on) { $p.Highlight } else { $p.Lavender }), 1.5
    $g.FillRectangle($fill, $x, $y, 14, 14); $g.DrawRectangle($pen, $x, $y, 14, 14)
    if ($on) {
        $tick = New-Object System.Drawing.Pen $p.Highlight, 2
        $g.DrawLines($tick, [System.Drawing.Point[]]@((New-Object System.Drawing.Point(($x + 3), ($y + 7))), (New-Object System.Drawing.Point(($x + 6), ($y + 10))), (New-Object System.Drawing.Point(($x + 11), ($y + 4)))))
        $tick.Dispose()
    }
    $fill.Dispose(); $pen.Dispose()
    $e.Handled = $true
})
function Add-PartPath([string[]]$paths) {
    foreach ($p in $paths) { if ($p -and -not $partPaths.Items.Contains($p)) { [void]$partPaths.Items.Add($p) } }
    $settings.extraPartPaths = @($partPaths.Items | ForEach-Object { [string]$_ }); Save-Settings
    Update-PartList
    if ($paths.Count -and $script:marshmallowSkipped) { Show-Message 'Marshmallow is chest physics, not a part to wear, so it is not in this list. Use the Marshmallow tick box in the Outfits section instead.' | Out-Null }
}
$partAddDir.Add_Click({ $r = Select-Folder ''; if ($r) { Add-PartPath @($r) } })
$partAddFile.Add_Click({
    $d = New-Object System.Windows.Forms.OpenFileDialog; $d.Multiselect = $true
    $d.Filter = 'Avatar parts (*.unitypackage;*.zip)|*.unitypackage;*.zip'
    if ($d.ShowDialog() -eq 'OK') { $script:partsJustAdded += @($d.FileNames); Add-PartPath @($d.FileNames) }
})
$partRemove.Add_Click({
    if ($partPaths.SelectedIndex -lt 0) { Show-Message 'Select the folder or file to remove in the list first.' | Out-Null; return }
    $partPaths.Items.RemoveAt($partPaths.SelectedIndex); Add-PartPath @()
})
# The ticked parts, and the ones in the avatar folder that were unticked (those would be added otherwise).
function Save-PartsForBuild {
    [void]$partGrid.EndEdit()
    $parts = @(foreach ($row in $partGrid.Rows) {
        $c = Get-PartRow $row
        if ($c.use) { [ordered]@{ path = $c.path; slots = $c.slots; mode = $c.mode } }
        elseif (-not $row.Tag.Extra) { [ordered]@{ path = $c.path; slots = $c.slots; mode = 'skip' } }
    })
    if (-not $parts.Count) { return '' }
    $file = Join-Path $env:TEMP ("Mouseembler-parts-{0:yyyyMMdd-HHmmss}.json" -f (Get-Date))
    (@{ parts = $parts } | ConvertTo-Json -Depth 4) | Set-Content $file -Encoding utf8
    return $file
}

# ---------------------------------------------------------------- shader picker and lock

$script:shaderChoices = @()
$script:shaderUnlocked = $false
$script:replaceShader = $false
function Update-ShaderList {
    $keep = Get-SelectedShader
    $script:shaderChoices = @($FreeShaders.Keys) + $PoiyomiPro + @($settings.shaderPaths | Where-Object { $_ -and $_ -match '\.unitypackage$' })
    $shaderBox.Items.Clear()
    foreach ($c in $script:shaderChoices) {
        [void]$shaderBox.Items.Add($(if ($FreeShaders.Contains($c) -or $c -eq $PoiyomiPro) { Get-ShaderLabel $c } else { "$(Get-ShaderLabel $c)  (from Settings)" }))
    }
    Set-SelectedShader $(if ($keep) { $keep } elseif ($settings.defaultShader) { $settings.defaultShader } else { 'poiyomi-toon' })
}
function Get-SelectedShader { if ($shaderBox.SelectedIndex -ge 0 -and $shaderBox.SelectedIndex -lt $script:shaderChoices.Count) { $script:shaderChoices[$shaderBox.SelectedIndex] } }
function Set-SelectedShader([string]$choice) {
    $i = [array]::IndexOf($script:shaderChoices, $choice)
    if ($i -lt 0 -and $choice) {
        # A shader file the project was built with but which is no longer in Settings.
        $script:shaderChoices += $choice; [void]$shaderBox.Items.Add("$(Get-ShaderLabel $choice)  (no longer in Settings)"); $i = $script:shaderChoices.Count - 1
    }
    $shaderBox.SelectedIndex = [Math]::Max(0, $i)
    $script:lastShader = Get-SelectedShader
    Update-LookList
}
# The looks for the picked shader, and the Poiyomi Pro folder when that is the shader.
$script:lookKeys = @()
function Update-LookList {
    $choice = Get-SelectedShader
    $family = Get-ShaderFamily $choice
    $looks = if ($family) { $ShaderPresets[$family] } else { [ordered]@{ original = 'As the creators made it' } }
    $script:lookKeys = @($looks.Keys)
    $lookBox.Items.Clear()
    foreach ($k in $script:lookKeys) { [void]$lookBox.Items.Add($looks[$k]) }
    # An existing project keeps the look it was last built with.
    $proj = Get-ProjectShader (Get-CurrentProjectDir)
    $want = if ($proj -and $proj.preset -and $proj.choice -eq $choice) { [string]$proj.preset } elseif ($family) { [string]$settings.shaderPresets[$family] } else { 'original' }
    $lookBox.SelectedIndex = [Math]::Max(0, [array]::IndexOf($script:lookKeys, $want))
    $lookBox.Enabled = $script:lookKeys.Count -gt 1
    $pro = $choice -eq $PoiyomiPro
    $proNote.Visible = $pro; $proBtn.Visible = $pro
    $proNote.Text = "Poiyomi Pro folder: $(if ($settings.poiyomiProFolder) { $settings.poiyomiProFolder } else { 'not chosen yet' })"
}
function Get-SelectedLook { if ($lookBox.SelectedIndex -ge 0) { $script:lookKeys[$lookBox.SelectedIndex] } else { 'original' } }
function Get-CurrentProjectDir { Join-Path $settings.projectsFolder $(if ($nameBox.Text) { $nameBox.Text } else { 'x' }) }
# Locked (red) when the project already exists with a shader; unlocked (green) for new projects or after unlocking.
function Update-ShaderLock {
    $proj = Get-ProjectShader (Get-CurrentProjectDir)
    if ($proj -and -not $script:shaderUnlocked) {
        Set-SelectedShader ([string]$proj.choice)
        $shaderBox.Enabled = $false
        $lockBtn.Text = [string][char]::ConvertFromUtf32(0x1F512); $lockBtn.BackColor = [System.Drawing.Color]::FromArgb(200, 50, 50)
        $lockNote.Text = "Locked to $($proj.label). Click the padlock to change."
        $tip.SetToolTip($lockBtn, 'Locked. Click to change the shader of this project.')
    } else {
        $shaderBox.Enabled = $true
        Update-LookList
        $lockBtn.Text = [string][char]::ConvertFromUtf32(0x1F513); $lockBtn.BackColor = [System.Drawing.Color]::FromArgb(40, 160, 80)
        $lockNote.Text = if ($proj) { "Unlocked. " + $(if ($script:replaceShader) { "The old shader ($($proj.label)) will be removed and every material converted." } else { "The old shader ($($proj.label)) stays as well." }) } else { 'New project: pick any shader. It locks after the first build.' }
        $tip.SetToolTip($lockBtn, $(if ($proj) { 'Unlocked. Click to lock it again.' } else { 'Unlocked for a new project.' }))
    }
    $lockBtn.ForeColor = [System.Drawing.Color]::White
}
$lockBtn.Add_Click({
    $proj = Get-ProjectShader (Get-CurrentProjectDir)
    if (-not $proj) { return }
    if ($script:shaderUnlocked) { $script:shaderUnlocked = $false; $script:replaceShader = $false; Update-ShaderLock; return }
    $answer = [System.Windows.Forms.MessageBox]::Show(
        "Adding more than one shader to a project can cause errors (pink materials, broken shader editors and failed uploads).`r`n`r`n" +
        "Remove the old shader ($($proj.label)) first? Every material is then converted to the new shader on the next build.`r`n`r`n" +
        "Yes = remove the old shader (recommended)`r`nNo = keep both shaders`r`nCancel = stay locked",
        $AppName, 'YesNoCancel', 'Warning')
    if ($answer -eq 'Cancel') { return }
    $script:replaceShader = ($answer -eq 'Yes')
    $script:shaderUnlocked = $true
    Update-ShaderLock
})
# Only when the person picks: Poiyomi Pro asks for its folder, and cancelling goes back to the shader before it.
$shaderBox.Add_SelectionChangeCommitted({
    if ((Get-SelectedShader) -eq $PoiyomiPro -and -not (Find-PoiyomiPro $settings.poiyomiProFolder) -and -not (Select-PoiyomiProFolder)) {
        Set-SelectedShader $(if ($script:lastShader -and $script:lastShader -ne $PoiyomiPro) { $script:lastShader } else { 'poiyomi-toon' })
        return
    }
    $script:lastShader = Get-SelectedShader
    Update-LookList
})
$proBtn.Add_Click({ if (Select-PoiyomiProFolder) { Update-LookList } })
$lookBox.Add_SelectionChangeCommitted({
    $family = Get-ShaderFamily (Get-SelectedShader)
    if ($family) { $settings.shaderPresets[$family] = Get-SelectedLook; Save-Settings }
})
$shaderBox.Add_SelectedIndexChanged({
    if ($shaderBox.Enabled -and -not (Get-ProjectShader (Get-CurrentProjectDir))) { $settings.defaultShader = Get-SelectedShader; Save-Settings }
})
$nameBox.Add_TextChanged({ $script:shaderUnlocked = $false; $script:replaceShader = $false; Update-ShaderLock })

$assetsBox.Add_TextChanged({
    if ($assetsBox.Text) { $nameBox.Text = (Split-Path -Leaf $assetsBox.Text.TrimEnd('\')) -replace '[^\w\-]', '' }
    if ($assetsBox.Text -and (Test-Path $assetsBox.Text)) { $settings.assetsFolder = $assetsBox.Text; Save-Settings; Update-OutfitList; Update-PartList }
})
if ($assetsBox.Text) { $nameBox.Text = (Split-Path -Leaf $assetsBox.Text.TrimEnd('\')) -replace '[^\w\-]', '' }
Update-OutfitList
Update-PartList
Update-ShaderList
Update-ShaderLock
Update-MainInfo

$settingsBtn.Add_Click({ Show-Settings })

# ---------------------------------------------------------------- build progress

$script:buildStarted = $null
$script:ranksDone = 0
$script:scenesTotal = [Math]::Max(1, @($settings.ranks).Count)
function Update-Progress([string]$line) {
    $pct = $null
    if ($line -match 'Resolving VRChat SDK') { $pct = 3; $stepLabel.Text = 'Downloading the VRChat SDK, Modular Avatar, AAO and Meshia' }
    elseif ($line -match 'Step 1 of 2') { $pct = 10; $stepLabel.Text = 'Step 1 of 2: starting Unity and scanning the avatar folder' }
    elseif ($line -match 'Importing (\d+)/(\d+): (.*)$') {
        $pct = 10 + [int](60 * ([int]$Matches[1] - 1) / [int]$Matches[2])
        $stepLabel.Text = "Step 1 of 2: importing package $($Matches[1]) of $($Matches[2]): $($Matches[3])"
    }
    elseif ($line -match 'Building (\d+) scene') { $script:scenesTotal = [Math]::Max(1, [int]$Matches[1]) }
    elseif ($line -match 'Step 2 of 2') { $pct = 70; $script:ranksDone = 0; $stepLabel.Text = 'Step 2 of 2: building the rank scenes' }
    elseif ($line -match '\] (Excellent|Good|Medium|Poor|Full) Ok: Placed base') { $stepLabel.Text = "Step 2 of 2: building the $($Matches[1]) scene ($($script:ranksDone + 1) of $($script:scenesTotal))" }
    elseif ($line -match 'Adding UniVRM') { $stepLabel.Text = 'Adding UniVRM for the VRM export' }
    elseif ($line -match '\]   VRM: (.+)$') { $stepLabel.Text = "Step 2 of 2: making the VRM for $($Matches[1])" }
    elseif ($line -match 'RESULT (.+?)\s+Assets/') {
        $script:ranksDone++
        $pct = 70 + [int](30 * $script:ranksDone / $script:scenesTotal)
        $stepLabel.Text = "Step 2 of 2: $($Matches[1]) scene measured ($($script:ranksDone) of $($script:scenesTotal))"
    }
    if ($null -ne $pct) { $progress.Value = [Math]::Max($progress.Value, [Math]::Min(100, $pct)) }
}

# Opening Unity: wait for the build's batch-mode Unity to let go of the project, start the editor, and show
# a moving bar until its window appears, so it is clear something is happening.
$script:openState = $null
$openTimer = New-Object System.Windows.Forms.Timer
$openTimer.Interval = 1000
$openTimer.Add_Tick({
    $s = $script:openState
    if (-not $s) { $openTimer.Stop(); return }
    $elapsed = [int]((Get-Date) - $s.Started).TotalSeconds
    $procs = @(Get-UnityForProject $s.Project)
    if (-not $s.Launched) {
        if (($procs | Where-Object { $_.CommandLine -match '-batchmode' }) -and $elapsed -lt 90) { $stepLabel.Text = "Opening Unity: waiting for the build to finish closing… ($elapsed s)"; return }
        $editor = $procs | Where-Object { $_.CommandLine -notmatch '-batchmode' } | Select-Object -First 1
        if ($editor) {
            try { (New-Object -ComObject WScript.Shell).AppActivate([int]$editor.ProcessId) | Out-Null } catch { }
        } else {
            $lock = Join-Path $s.Project 'Temp\UnityLockfile'
            if (Test-Path $lock) { try { Remove-Item $lock -Force -ErrorAction Stop } catch { } }
            Start-Process $s.Unity -ArgumentList @('-projectPath', "`"$($s.Project)`"") | Out-Null
        }
        $s.Launched = $true; $s.LaunchedAt = Get-Date
        return
    }
    $since = [int]((Get-Date) - $s.LaunchedAt).TotalSeconds
    $win = Get-Process Unity -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowTitle -and $_.MainWindowTitle -like "*$(Split-Path -Leaf $s.Project)*" } | Select-Object -First 1
    if ($win -and $win.MainWindowTitle -notmatch 'Completing|Importing|Loading|Initializing|Compiling') {
        $openTimer.Stop(); $script:openState = $null
        $progress.Style = 'Continuous'; $progress.Value = 100
        $stepLabel.Text = "Unity is open. Log in to the VRChat SDK (VRChat SDK > Show Control Panel), pick a scene and upload."
        $liveLabel.Text = ''
        return
    }
    $stepLabel.Text = "Opening the project in Unity… ($since s; the first time can take a few minutes)"
    $liveLabel.Text = if ($win) { "Unity: $($win.MainWindowTitle)" } else { 'Unity is starting…' }
    if ($since -gt 600) { $openTimer.Stop(); $script:openState = $null; $progress.Style = 'Continuous'; $stepLabel.Text = 'Unity is taking a long time to open; check the Unity window.' }
})

function Open-InUnity([string]$project) {
    $u = try { Find-Unity $settings.unityPath } catch { $null }
    if (-not $u) { Show-Message 'Unity was not found. Set it in Settings.' | Out-Null; return }
    $progress.Style = 'Marquee'; $progress.MarqueeAnimationSpeed = 30
    $stepLabel.Text = 'Opening the project in Unity…'
    $script:openState = @{ Project = $project; Unity = $u; Started = Get-Date; Launched = $false }
    $openTimer.Start()
}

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
        if (-not $ok -and $null -eq $script:worker.ExitCode -and (Test-Path $script:logFile)) {
            $ok = [bool](Select-String -Path $script:logFile -SimpleMatch -Quiet -Pattern '] Done. Project:')
        }
        $script:worker = $null
        $timer.Stop()
        if ($ok) { $script:shaderUnlocked = $false; $script:replaceShader = $false; Update-ShaderLock }
        $buildBtn.Enabled = $true
        $openBtn.Enabled = $ok
        $mins = if ($script:buildStarted) { [int]((Get-Date) - $script:buildStarted).TotalMinutes } else { 0 }
        $liveLabel.Text = ''
        if ($ok) {
            $progress.Value = 100
            $logBox.AppendText("`r`nAll done in $mins min. Opening the project in Unity…`r`n")
            Open-InUnity $script:lastProject
        } else {
            $stepLabel.Text = "Stopped after $mins min. See the log below."
            $logBox.AppendText("`r`nThe build stopped. The lines above say why.`r`n")
        }
    }
})

$buildBtn.Add_Click({
    if (-not $assetsBox.Text -or -not (Test-Path $assetsBox.Text)) { Show-Message 'Pick the folder that holds the avatar packages first.' | Out-Null; return }
    $u = try { Find-Unity $settings.unityPath } catch { $null }
    if (-not $u) { Show-Message "Unity $UnityVersion was not found. Install it or pick it in Settings > Unity." | Out-Null; Show-Settings; return }
    if ($comboList.CheckedItems.Count -eq 1) { Show-Message 'Tick at least 2 outfits to combine, or none.' | Out-Null; return }
    $ranks = @($rankBoxes.Keys | Where-Object { $rankBoxes[$_].Checked })
    $vrmApps = @($vrmBoxes.Keys | Where-Object { $vrmBoxes[$_].Checked })
    if ($ranks.Count -eq 0 -and $vrmApps.Count -eq 0) { Show-Message 'Tick at least one performance rank or VRM app to build.' | Out-Null; return }
    # VRM only: the Full scene is still made, as the VRChat version of the same avatar.
    if ($ranks.Count -eq 0) { $ranks = @('Full') }

    if ((Get-SelectedShader) -eq $PoiyomiPro -and -not (Find-PoiyomiPro $settings.poiyomiProFolder)) {
        if (-not (Select-PoiyomiProFolder)) { return }
        $proNote.Text = "Poiyomi Pro folder: $($settings.poiyomiProFolder)"
    }
    if ($mpbBox.Checked) {
        # Checked before the long build starts, in case the file was moved or deleted since.
        $mp = Get-MarshmallowPackages $settings.marshmallowPath
        if ($mp.Error -and -not (Show-MarshmallowPrompt)) { return }
        Update-MarshmallowNote
    }

    $name = if ($nameBox.Text) { $nameBox.Text } else { (Split-Path -Leaf $assetsBox.Text.TrimEnd('\')) -replace '[^\w\-]', '' }
    $script:lastProject = Join-Path $settings.projectsFolder $name
    $script:logFile = Join-Path $env:TEMP ("Mouseembler-{0:yyyyMMdd-HHmmss}.log" -f (Get-Date))
    $script:logSeen = 0
    $logBox.Clear(); $progress.Style = 'Continuous'; $progress.Value = 0
    $stepLabel.Text = 'Starting…'; $liveLabel.Text = ''
    $script:buildStarted = Get-Date
    $openTimer.Stop(); $script:openState = $null

    $argsList = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$ScriptPath`"", '-Run',
        '-Assets', "`"$($assetsBox.Text)`"", '-ProjectsFolder', "`"$($settings.projectsFolder)`"", '-ProjectName', "`"$name`"", '-UnityPath', "`"$u`"")
    $argsList += '-Shader'; $argsList += "`"$(Get-SelectedShader)`""
    $argsList += '-ShaderPreset'; $argsList += (Get-SelectedLook)
    if ($script:replaceShader) { $argsList += '-ReplaceShader' }
    if ($outfitBox.SelectedItem -eq $allOutfitsLabel) { $argsList += '-AllOutfits' }
    elseif ($outfitBox.SelectedItem -and $outfitBox.SelectedItem -ne $firstOutfitLabel) { $argsList += '-RankOutfit'; $argsList += "`"$($outfitBox.SelectedItem)`"" }
    if ($faceBox.Checked) { $argsList += '-FaceTracking' }
    if (-not $texBox.Checked) { $argsList += '-NoTextureLimits' }
    if ($mpbBox.Checked) { $argsList += '-Marshmallow'; $argsList += "`"$($settings.marshmallowPath.TrimEnd('\'))`"" }
    $argsList += '-Ranks'; $argsList += ($ranks -join ',')
    if ($vrmApps.Count) { $argsList += '-Vrm'; $argsList += ($vrmApps -join ',') }
    $partsForBuild = Save-PartsForBuild
    if ($partsForBuild) { $argsList += '-Parts'; $argsList += "`"$partsForBuild`"" }
    if ($comboList.CheckedItems.Count -ge 2) {
        $argsList += '-ComboOutfits'; $argsList += "`"$(@($comboList.CheckedItems) -join '|')`""
    }

    $script:worker = Start-Process powershell.exe -ArgumentList $argsList -WindowStyle Hidden -PassThru `
        -RedirectStandardOutput $script:logFile -RedirectStandardError ($script:logFile + '.err')
    # Touch the handle now: without it, a process started with -PassThru reports no exit code once it ends.
    $null = $script:worker.Handle
    $buildBtn.Enabled = $false; $openBtn.Enabled = $false
    $timer.Start()
})

$openBtn.Add_Click({ if ($script:lastProject) { Open-InUnity $script:lastProject } })

# ---------------------------------------------------------------- start

# Follow Windows' light/dark mode and accent colour live (when the theme is "Same as Windows").
$script:themeKey = ''
$themeTimer = New-Object System.Windows.Forms.Timer
$themeTimer.Interval = 2000
$themeTimer.Add_Tick({
    $t = Get-Palette
    $key = "$($settings.theme)/$($t.Dark)/$($t.Accent.ToArgb())"
    if ($key -ne $script:themeKey) { $script:themeKey = $key; Set-Theme }
})
$themeTimer.Start()

$form.Add_Shown({
    if (-not $settings.setupDone) { Show-SetupWizard; Update-MainInfo; Set-Theme }
    if ($settings.autoUpdate -and $AppVersion -notmatch 'dev') { Invoke-UpdateCheck $false }
})
Set-Theme
[void]$form.ShowDialog()
