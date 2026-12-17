#define MyAppName "FFXIV Launcher Enhancer"
#ifndef MyAppVersion
  #define MyAppVersion "1.0.0"
#endif
#define MyAppPublisher "SIF Shifts"
#define MyAppExeName "FFXIVLauncherEnhancer.exe"

[Setup]
SetupIconFile=..\src\FFXIVLauncherEnhancer\Assets\FFXIVLauncherEnhancer.ico
AppId={{C6F2B9B7-4D4A-4D2B-9D36-4D7F4B1B0A11}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={localappdata}\Programs\FFXIV Launcher Enhancer
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=..\installer-output
OutputBaseFilename=FFXIVLauncherEnhancer-Setup-win-x64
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
Source: "..\artifacts\win-x64\{#MyAppExeName}"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\artifacts\${cfg.channel}\Resources\*"; DestDir: "{app}\Resources"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"; IconIndex: 0
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"; IconIndex: 0; Tasks: desktopicon

[Run]
Filename: "{app}\\{#MyAppExeName}"; Description: "{cm:LaunchApp}"; Flags: nowait
