; Aether Prohlizec — Inno Setup Script (Czech UI, per-user, no admin required)
#define MyAppName "Aether Prohlížeč"
#define MyAppVersion "1.5"
#define MyAppPublisher "Aether"
#define MyAppExeName "AetherBrowser.exe"

[Setup]
AppId={{A7E4B0C2-9E1D-4D3A-B7F8-2C10AE742400}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={localappdata}\Programs\AetherBrowser
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=t:\app-prohlizec\dist
OutputBaseFilename=AetherBrowser-Setup-1.5
SetupIconFile=t:\app-prohlizec\AetherBrowser\assets\aether.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

[Languages]
Name: "czech"; MessagesFile: "compiler:Languages\Czech.isl"

[Tasks]
Name: "desktopicon"; Description: "Vytvořit zástupce na ploše"; GroupDescription: "Další ikony:"; Flags: checkedonce

[Files]
Source: "t:\app-prohlizec\publish\win-x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Spustit {#MyAppName}"; Flags: nowait postinstall skipifsilent
