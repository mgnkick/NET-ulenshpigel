#define AppName "NET-ulenshpigel"
#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif
#define AppPublisher "NET-ulenshpigel"
#define AppExeName "NET-ulenshpigel.exe"

[Setup]
AppId={{A7B3F5D1-9C42-4E8B-A6D1-7F0C2E9B4510}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher={#AppPublisher}
DefaultDirName={autopf}\NET-ulenshpigel
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
OutputDir=..\artifacts\installer
OutputBaseFilename=NET-ulenshpigel-Setup
SetupIconFile=
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
ArchitecturesInstallIn64BitMode=x64
PrivilegesRequired=admin
UninstallDisplayIcon={app}\{#AppExeName}

[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"

[Tasks]
Name: "desktopicon"; Description: "Создать ярлык на рабочем столе"; GroupDescription: "Дополнительные ярлыки:"; Flags: unchecked

[Files]
Source: "..\artifacts\app\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\NET-ulenshpigel"; Filename: "{app}\{#AppExeName}"
Name: "{autodesktop}\NET-ulenshpigel"; Filename: "{app}\{#AppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExeName}"; Description: "Запустить NET-ulenshpigel"; Flags: postinstall nowait skipifsilent
