#define MyAppName "Lunora Atlas"
#define MyAppVersion "1.0.0"
#define MyAppPublisher "Lunora"
#define PayloadRoot "..\artifacts\release\Lunora-Atlas-1.0.0"
#define AtlasIcon "..\src\Lunora.Dayline.Desktop\Assets\AtlasIcons\botanical.ico"

[Setup]
AppId={{B1A2FDD7-1D23-4B58-ACB3-7D9288E2B634}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={localappdata}\Programs\Lunora Atlas
DefaultGroupName={#MyAppName}
SetupIconFile={#AtlasIcon}
UninstallDisplayIcon={app}\desktop\Lunora.Atlas.exe
WizardStyle=modern
PrivilegesRequired=lowest
CloseApplications=yes
Uninstallable=yes
OutputDir=Output
OutputBaseFilename=Lunora_Atlas_Setup_{#MyAppVersion}
Compression=lzma2
SolidCompression=yes

[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Создать ярлык на рабочем столе"; GroupDescription: "Дополнительные параметры:"; Flags: unchecked

[Files]
Source: "{#PayloadRoot}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Lunora Atlas"; Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\Launch-Lunora-Atlas.ps1"""; WorkingDir: "{app}"
Name: "{autodesktop}\Lunora Atlas"; Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\Launch-Lunora-Atlas.ps1"""; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\Launch-Lunora-Atlas.ps1"""; Description: "Запустить Lunora Atlas"; Flags: postinstall nowait skipifsilent