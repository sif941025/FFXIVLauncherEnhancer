#define MyAppName "FFXIV Launcher Enhancer Beta"
#ifndef MyAppVersion
  #define MyAppVersion "1.0.2.0"
#endif
#define MyAppPublisher "SIF Shifts"
#define MyAppExeName "FFXIVLauncherEnhancer.exe"

[Setup]
SetupIconFile=..\src\FFXIVLauncherEnhancer\Assets\FFXIVLauncherEnhancer.ico
AppId={{7D86B6B7-3E7C-4E0B-9D1A-BA2E3A8D4C21}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={localappdata}\Programs\FFXIV Launcher Enhancer Beta
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=..\installer-output
OutputBaseFilename=FFXIVLauncherEnhancer-Beta-Setup-win-x64
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ShowLanguageDialog=yes
UninstallDisplayIcon={app}\{#MyAppExeName}
ArchitecturesInstallIn64BitMode=x64
ArchitecturesAllowed=x64
CloseApplications=yes
RestartApplications=yes
SetupLogging=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "chinesetraditional"; MessagesFile: "Languages\ChineseTraditional.isl"

[CustomMessages]
english.DesktopIconTask=Create a desktop shortcut
chinesetraditional.DesktopIconTask=建立桌面捷徑
english.AdditionalShortcuts=Additional shortcuts:
chinesetraditional.AdditionalShortcuts=額外捷徑：
english.LaunchApp=Launch {#MyAppName}
chinesetraditional.LaunchApp=啟動 {#MyAppName}

[Tasks]
Name: "desktopicon"; Description: "{cm:DesktopIconTask}"; GroupDescription: "{cm:AdditionalShortcuts}"; Flags: unchecked

[Files]
Source: "..\artifacts\beta-win-x64\{#MyAppExeName}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"; IconIndex: 0
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"; IconIndex: 0; Tasks: desktopicon

[Run]
Filename: "{app}\\{#MyAppExeName}"; Description: "{cm:LaunchApp}"; Flags: nowait
