; Inno Setup 7: iscc /DAppVersion=0.1.0 /DSource=<published files> vintner.iss
; Installs for the current user, without administrator rights.

[Setup]
AppId={{6B0E7C0A-3C55-4E0B-9A57-2F1D3E8B4C61}
AppName=Vintner
AppVersion={#AppVersion}
AppPublisher=Vintner contributors
AppPublisherURL=https://github.com/Guang233/Vintner
AppSupportURL=https://github.com/Guang233/Vintner/issues
DefaultDirName={autopf}\Vintner
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
; Held by a running Vintner (Program.cs), also when only its tray icon shows.
AppMutex=Vintner.Running
LicenseFile={#SourcePath}\..\..\LICENSE
SetupIconFile=vintner.ico
UninstallDisplayIcon={app}\Vintner.exe
UninstallDisplayName=Vintner
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
OutputDir={#SourcePath}\..\..\artifacts
OutputBaseFilename=vintner-{#AppVersion}-win-x64-setup

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "zh"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
Name: "ja"; MessagesFile: "compiler:Languages\Japanese.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Files]
; User data is elsewhere (%LOCALAPPDATA%\Vintner) and is neither replaced nor removed.
Source: "{#Source}\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion

[Icons]
Name: "{autoprograms}\Vintner"; Filename: "{app}\Vintner.exe"
Name: "{autodesktop}\Vintner"; Filename: "{app}\Vintner.exe"; Tasks: desktopicon

[Registry]
; "Start when signing in" is turned on in Vintner's settings; it goes away with the program.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "Vintner"; ValueType: none; Flags: uninsdeletevalue dontcreatekey

[Run]
Filename: "{app}\Vintner.exe"; Description: "{cm:LaunchProgram,Vintner}"; Flags: nowait postinstall skipifsilent
