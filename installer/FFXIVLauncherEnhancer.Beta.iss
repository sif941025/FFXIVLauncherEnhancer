#define MyAppName "FFXIV Launcher Enhancer Beta"
#ifndef MyAppVersion
  #define MyAppVersion "1.0.3.0"
#endif
#define MyAppPublisher "SIF Shifts"
#define MyAppExeName "FFXIVLauncherEnhancer.exe"

[Setup]
SetupIconFile=..\src\FFXIVLauncherEnhancer\Assets\FFXIVLauncherEnhancer.ico
AppId={{7D86B6B7-3E7C-4E0B-9D1A-BA2E3A8D4C21}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={cm:NameAndVersion,{#MyAppName},{#MyAppVersion}}
UninstallDisplayName={#MyAppName}
VersionInfoVersion={#MyAppVersion}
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
Name: "japanese"; MessagesFile: "compiler:Languages\Japanese.isl"
Name: "german"; MessagesFile: "compiler:Languages\German.isl"
Name: "french"; MessagesFile: "compiler:Languages\French.isl"
Name: "chinesetraditional"; MessagesFile: "Languages\ChineseTraditional.isl"

[CustomMessages]
english.DesktopIconTask=Create a desktop shortcut
japanese.DesktopIconTask=デスクトップショートカットを作成
german.DesktopIconTask=Desktop-Verknüpfung erstellen
french.DesktopIconTask=Créer un raccourci sur le bureau
chinesetraditional.DesktopIconTask=建立桌面捷徑
english.AdditionalShortcuts=Additional shortcuts:
japanese.AdditionalShortcuts=追加のショートカット：
german.AdditionalShortcuts=Zusätzliche Verknüpfungen:
french.AdditionalShortcuts=Raccourcis supplémentaires :
chinesetraditional.AdditionalShortcuts=額外捷徑：
english.LaunchApp=Launch {#MyAppName}
japanese.LaunchApp={#MyAppName} を起動
german.LaunchApp={#MyAppName} starten
french.LaunchApp=Lancer {#MyAppName}
chinesetraditional.LaunchApp=啟動 {#MyAppName}

[Tasks]
Name: "desktopicon"; Description: "{cm:DesktopIconTask}"; GroupDescription: "{cm:AdditionalShortcuts}"; Flags: unchecked

[Files]
Source: "..\artifacts\beta-win-x64\{#MyAppExeName}"; DestDir: "{app}"; Flags: ignoreversion
Source: "CloseEnhancerBeforeUninstall.ps1"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"; IconIndex: 0
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"; IconIndex: 0; Tasks: desktopicon

[UninstallRun]
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File ""{app}\CloseEnhancerBeforeUninstall.ps1"" -ApplicationPath ""{app}\{#MyAppExeName}"""; Flags: runhidden waituntilterminated; RunOnceId: "CloseEnhancerBeforeUninstall"

[Run]
Filename: "{app}\\{#MyAppExeName}"; Description: "{cm:LaunchApp}"; Flags: nowait
