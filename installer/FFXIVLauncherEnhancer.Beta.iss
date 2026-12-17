#define MyAppName "FFXIV Launcher Enhancer Beta"
#ifndef MyAppVersion
  #define MyAppVersion "1.1.0.0"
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
Source: "..\artifacts\${cfg.channel}\Resources\*"; DestDir: "{app}\Resources"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "CloseEnhancerBeforeUninstall.ps1"; DestDir: "{app}"; Flags: ignoreversion
Source: "CloseEnhancerBeforeInstall.ps1"; Flags: dontcopy

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"; IconIndex: 0
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"; IconIndex: 0; Tasks: desktopicon

[UninstallRun]
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File ""{app}\CloseEnhancerBeforeUninstall.ps1"" -ApplicationPath ""{app}\{#MyAppExeName}"""; Flags: runhidden waituntilterminated; RunOnceId: "CloseEnhancerBeforeUninstall"


[Code]
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
  PowerShellPath: String;
  ScriptPath: String;
  ApplicationPath: String;
  Parameters: String;
begin
  Result := '';
  ExtractTemporaryFile('CloseEnhancerBeforeInstall.ps1');

  PowerShellPath := ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe');
  ScriptPath := ExpandConstant('{tmp}\CloseEnhancerBeforeInstall.ps1');
  ApplicationPath := ExpandConstant('{app}\{#MyAppExeName}');
  Parameters := '-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' +
    ScriptPath + '" -ApplicationPath "' + ApplicationPath + '"';

  if not Exec(PowerShellPath, Parameters, '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
  begin
    Result := 'The Beta application could not be checked before updating. Close FFXIV Launcher Enhancer Beta manually, then run the installer again. ' + SysErrorMessage(ResultCode);
    exit;
  end;

  if ResultCode = 0 then
    exit;

  if ResultCode = 10 then
  begin
    { The old app is running elevated. Request UAC only when needed, and close
      only the process whose executable path exactly matches this Beta folder. }
    if not ShellExec('runas', PowerShellPath, Parameters, '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
    begin
      Result := 'Windows did not grant permission to close the running Beta application. Approve the administrator prompt, or close the Beta app manually and retry. ' + SysErrorMessage(ResultCode);
      exit;
    end;

    if ResultCode = 0 then
      exit;
  end;

  Result := 'The existing Beta application is still running or could not be closed. Close FFXIV Launcher Enhancer Beta manually, then retry the update.';
end;

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchApp}"; Flags: nowait
