; Miffin's Avatar Mouseembler installer (Inno Setup 6).
; Built by .github/workflows/release.yml for every v* tag; the version comes from /DAppVersion.
#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#define AppName "Miffin's Avatar Mouseembler"

[Setup]
AppId={{6E3C1B52-8F0D-4A57-9C1E-4D2B7A8E5F31}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=Miffin
AppPublisherURL=https://github.com/MouseProjects/avatar-assembler
AppUpdatesURL=https://github.com/MouseProjects/avatar-assembler/releases
; Per user, no admin needed: %LOCALAPPDATA%\Programs\Mouseembler (where most modern apps install for one user).
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\Mouseembler
DisableProgramGroupPage=yes
UsePreviousAppDir=yes
OutputDir=..\build
OutputBaseFilename=MouseemblerSetup-{#AppVersion}
SetupIconFile=..\App\Mouseembler.ico
UninstallDisplayIcon={app}\Mouseembler.exe
UninstallDisplayName={#AppName}
WizardStyle=modern
WizardImageFile=..\build\wizard-large.bmp
WizardSmallImageFile=..\build\wizard-small.bmp
Compression=lzma2
SolidCompression=yes
CloseApplications=force
; Any program holding one of the app's files (the window runs in PowerShell) is closed for the update.
CloseApplicationsFilter=*.*

[Tasks]
Name: "desktopicon"; Description: "Add a shortcut to the desktop"; GroupDescription: "Shortcuts:"
Name: "autoupdate"; Description: "Check for new versions automatically (you can change this later in Settings)"; GroupDescription: "Updates:"

[Files]
Source: "..\build\Mouseembler.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\VERSION"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\CHANGELOG.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\App\*"; DestDir: "{app}\App"; Flags: ignoreversion recursesubdirs
Source: "..\Packages\com.miffin.avatar-assembler\*"; DestDir: "{app}\Packages\com.miffin.avatar-assembler"; Flags: ignoreversion recursesubdirs

[InstallDelete]
; The Unity package is replaced whole, so files removed in a new version do not linger.
Type: filesandordirs; Name: "{app}\Packages\com.miffin.avatar-assembler"

[Icons]
; The Start menu entry is what makes it show up in Windows search.
Name: "{userprograms}\{#AppName}"; Filename: "{app}\Mouseembler.exe"; IconFilename: "{app}\App\Mouseembler.ico"; AppUserModelID: "Miffin.Mouseembler"
Name: "{userdesktop}\{#AppName}"; Filename: "{app}\Mouseembler.exe"; IconFilename: "{app}\App\Mouseembler.ico"; AppUserModelID: "Miffin.Mouseembler"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Mouseembler"; ValueType: dword; ValueName: "AutoUpdate"; ValueData: "1"; Tasks: autoupdate; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Mouseembler"; ValueType: dword; ValueName: "AutoUpdate"; ValueData: "0"; Tasks: not autoupdate; Flags: uninsdeletekey

[Run]
Filename: "{app}\Mouseembler.exe"; Description: "Start {#AppName} (the first start runs the setup: Unity, platforms and folders)"; Flags: postinstall nowait skipifsilent
; After an automatic update the app is restarted.
Filename: "{app}\Mouseembler.exe"; Flags: nowait; Check: WizardSilent
