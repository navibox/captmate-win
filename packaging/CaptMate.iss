; CaptMate Windows installer (Inno Setup 6)
#define AppName "CaptMate"
#define AppVersion "0.1.0"
#define AppPublisher "navibox"
#define AppExeName "CaptMate.exe"
[Setup]
AppId={{7D68C2E4-44D8-4E67-9B0A-4D6B42A82B11}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher={#AppPublisher}
DefaultDirName={autopf}\CaptMate
DefaultGroupName={#AppName}
UninstallDisplayIcon={app}\{#AppExeName}
OutputDir=..\artifacts
OutputBaseFilename=CaptMate-Setup-Windows-x64
ArchitecturesInstallIn64BitMode=x64
ArchitecturesAllowed=x64
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin
[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional shortcuts:"
[Files]
Source: "..\artifacts\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
[Icons]
Name: "{group}\CaptMate"; Filename: "{app}\{#AppExeName}"
Name: "{autodesktop}\CaptMate"; Filename: "{app}\{#AppExeName}"; Tasks: desktopicon
[Run]
Filename: "{app}\{#AppExeName}"; Description: "Launch CaptMate"; Flags: postinstall nowait skipifsilent
