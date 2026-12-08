#define MyAppName "Lunora Atlas"
#define MyAppVersion "1.0.0"
#define MyAppPublisher "Lunora"
#define PayloadRoot "..\artifacts\release\Lunora-Atlas-1.0.0"
#define AtlasIcon "..\src\Lunora.Dayline.Desktop\Assets\AtlasIcons\botanical.ico"
#define WizardBranding "Assets\Branding"

[Setup]
AppId={{B1A2FDD7-1D23-4B58-ACB3-7D9288E2B634}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL=https://github.com/IbisClamoris/Lunora-Atlas
AppSupportURL=https://github.com/IbisClamoris/Lunora-Atlas/issues
AppUpdatesURL=https://github.com/IbisClamoris/Lunora-Atlas/releases
DefaultDirName={localappdata}\Programs\Lunora Atlas
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64
OutputDir=Output
OutputBaseFilename=Lunora-Atlas-Setup-{#MyAppVersion}
SetupIconFile={#AtlasIcon}
UninstallDisplayIcon={app}\desktop\Lunora.Atlas.exe
VersionInfoDescription=Lunora Atlas Setup
VersionInfoProductName=Lunora Atlas
VersionInfoCompany=Lunora
VersionInfoVersion={#MyAppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
WizardSizePercent=115
WizardImageFile={#WizardBranding}\wizard_image.bmp
WizardSmallImageFile={#WizardBranding}\wizard_small.bmp
WizardImageBackColor=clNavy
WizardSmallImageBackColor=clNavy
UsePreviousAppDir=yes
UsePreviousGroup=yes
SetupLogging=yes
CloseApplications=yes
RestartApplications=no
RestartIfNeededByRun=no
Uninstallable=yes
UninstallDisplayName=Lunora Atlas

[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
russian.WelcomeTitle=Добро пожаловать в Lunora Atlas
russian.WelcomeText=Пространство для ваших проектов, задач и планов.%n%nУстановим Atlas и сохраним ваши данные.
russian.FinishedTitle=Установка Lunora Atlas завершена
russian.FinishedText=Atlas готов к работе. Запустите приложение, чтобы продолжить.
russian.DesktopShortcut=Создать ярлык на рабочем столе
russian.ShortcutGroup=Дополнительные ярлыки:
russian.LaunchApp=Запустить Lunora Atlas
english.WelcomeTitle=Welcome to Lunora Atlas
english.WelcomeText=Your space for projects, tasks and plans.%n%nLet's install Atlas and keep your data safe.
english.FinishedTitle=Lunora Atlas setup is complete
english.FinishedText=Atlas is ready. Launch the app to continue.
english.DesktopShortcut=Create a desktop shortcut
english.ShortcutGroup=Additional shortcuts:
english.LaunchApp=Launch Lunora Atlas

[Messages]
WelcomeLabel1={cm:WelcomeTitle}
WelcomeLabel2={cm:WelcomeText}
FinishedHeadingLabel={cm:FinishedTitle}
FinishedLabel={cm:FinishedText}

[Tasks]
Name: "desktopicon"; Description: "{cm:DesktopShortcut}"; GroupDescription: "{cm:ShortcutGroup}"; Flags: unchecked

[Files]
Source: "{#PayloadRoot}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\Lunora Atlas"; Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\Launch-Lunora-Atlas.ps1"""; WorkingDir: "{app}"; IconFilename: "{app}\desktop\Assets\AtlasIcons\botanical.ico"; IconIndex: 0
Name: "{autodesktop}\Lunora Atlas"; Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\Launch-Lunora-Atlas.ps1"""; WorkingDir: "{app}"; Tasks: desktopicon; IconFilename: "{app}\desktop\Assets\AtlasIcons\botanical.ico"; IconIndex: 0

[Run]
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\Launch-Lunora-Atlas.ps1"""; WorkingDir: "{app}"; Description: "{cm:LaunchApp}"; Flags: postinstall nowait skipifsilent
