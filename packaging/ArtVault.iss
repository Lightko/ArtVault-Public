; ArtVault installer (Classic + 16+ + 18+).
; Do not add any other product names to this script.
; Uninstaller never deletes collection DB/media or bootstrap/settings.

#define MyAppName "ArtVault"
#define MyAppVersion "1.1.5"
#define MyAppPublisher "Lightko"
#define MyAppURL "https://github.com/Lightko/ArtVault-Public"
#define MyAppExeName "ArtVault.exe"
#define MyAppId "{{A7C3E91B-4D2F-4A8E-9B1C-6E5D8F0A2B34}"
#define Payload AddBackslash(SourcePath) + "..\artifacts\release-artvault-win-x64\"

#if !FileExists(Payload + "hostfxr.dll") || !FileExists(Payload + "coreclr.dll") || !FileExists(Payload + "wwwroot\index.html")
  #error "Run PublishRelease.ps1 to publish the self-contained ArtVault payload before compiling."
#endif
#if GetVersionNumbersString(Payload + MyAppExeName) != MyAppVersion + ".0"
  #error "The published ArtVault.exe does not match the installer version."
#endif

[Setup]
AppId={#MyAppId}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}
VersionInfoVersion={#MyAppVersion}.0
VersionInfoCompany={#MyAppPublisher}
VersionInfoProductName={#MyAppName}
VersionInfoProductVersion={#MyAppVersion}
DefaultDirName={localappdata}\Programs\ArtVault
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\dist\v{#MyAppVersion}
OutputBaseFilename=ArtVault-Setup-{#MyAppVersion}
SetupIconFile=..\src\ArtVault.Desktop\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
DirExistsWarning=no
UsePreviousAppDir=yes
SetupMutex=Local\Lightko.ArtVault.Setup
CloseApplications=yes
RestartApplications=no
InfoBeforeFile=README-user.txt
DisableDirPage=auto

[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
russian.LaunchAfterInstall=Запустить ArtVault
russian.DiscoverLegacy=Найти старое хранилище после запуска
russian.UninstallDataKept=Коллекция и настройки ArtVault сохранены и не были удалены.%n%nКаталог настроек:%n%1
english.LaunchAfterInstall=Launch ArtVault
english.DiscoverLegacy=Find existing storage after launch
english.UninstallDataKept=Your ArtVault collection and settings were kept and were not deleted.%n%nSettings folder:%n%1
russian.WebView2Required=Установите Microsoft Edge WebView2 Runtime (Evergreen) и повторите установку ArtVault.%n%nhttps://developer.microsoft.com/microsoft-edge/webview2/
english.WebView2Required=Install Microsoft Edge WebView2 Runtime (Evergreen), then rerun ArtVault Setup.%n%nhttps://developer.microsoft.com/microsoft-edge/webview2/
russian.CloseArtVaultQuestion=ArtVault открыт. Закрыть его и продолжить обновление?
english.CloseArtVaultQuestion=ArtVault is running. Close it and continue the upgrade?
russian.CloseArtVaultRequired=Закройте ArtVault в папке установки и запустите обновление повторно.
english.CloseArtVaultRequired=Close ArtVault in the installation folder and run the update again.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#Payload}*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

; Finish page checkboxes (pick one if both would start two processes).
[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchAfterInstall}"; Flags: nowait postinstall skipifsilent
Filename: "{app}\{#MyAppExeName}"; Parameters: "--discover-legacy"; Description: "{cm:DiscoverLegacy}"; Flags: nowait postinstall skipifsilent unchecked

[Code]
const
  WebView2Client = 'Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}';

function HasWebView2Version(Root: Integer; Key: String): Boolean;
var
  Ver: String;
  Packed: Int64;
begin
  Result := RegQueryStringValue(Root, Key, 'pv', Ver) and
    StrToVersion(Trim(Ver), Packed) and (Packed > 0);
end;

function InstallerMayCloseApps: Boolean;
var
  I: Integer;
  NoClose: Boolean;
begin
  Result := True;
  NoClose := False;
  for I := 1 to ParamCount do
  begin
    if CompareText(ParamStr(I), '/CLOSEAPPLICATIONS') = 0 then
      Exit;
    if CompareText(ParamStr(I), '/NOCLOSEAPPLICATIONS') = 0 then
      NoClose := True;
  end;
  Result := not NoClose;
end;

function CheckInstalledArtVault(CloseApp: Boolean): Integer;
var
  InstalledExe, Command: String;
begin
  InstalledExe := AddBackslash(ExpandConstant('{app}')) + '{#MyAppExeName}';
  StringChangeEx(InstalledExe, '''', '''''', True);
  Command :=
    '$target = [IO.Path]::GetFullPath(''' + InstalledExe + '''); ' +
    '$running = @(Get-Process -Name ArtVault -ErrorAction SilentlyContinue | ' +
    'Where-Object { [string]::Equals($_.Path, $target, [StringComparison]::OrdinalIgnoreCase) }); ' +
    'if (!$running.Count) { exit 0 }; ';
  if CloseApp then
    Command := Command +
      'foreach ($app in $running) { ' +
      '  try { if (!$app.HasExited) { [void]$app.CloseMainWindow(); ' +
      '    if (!$app.WaitForExit(10000)) { exit 10 } } } ' +
      '  catch { if (!$app.HasExited) { exit 10 } } ' +
      '}; exit 0'
  else
    Command := Command + 'exit 10';

  if not Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
      '-NoLogo -NoProfile -NonInteractive -Command "' + Command + '"',
      '', SW_HIDE, ewWaitUntilTerminated, Result) then
    Result := -1;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Status: Integer;
begin
  Result := '';
  if not (HasWebView2Version(HKLM32, 'SOFTWARE\' + WebView2Client) or
          HasWebView2Version(HKCU, 'SOFTWARE\' + WebView2Client)) then
  begin
    NeedsRestart := False;
    Result := CustomMessage('WebView2Required');
    Log(Result);
    Exit;
  end;

  if not FileExists(ExpandConstant('{app}\{#MyAppExeName}')) then
    Exit;
  Status := CheckInstalledArtVault(False);
  if Status = 10 then
  begin
    if InstallerMayCloseApps and (WizardSilent or
        (SuppressibleMsgBox(CustomMessage('CloseArtVaultQuestion'), mbConfirmation, MB_YESNO, IDYES) = IDYES)) then
      Status := CheckInstalledArtVault(True);
    if Status <> 0 then
      Result := CustomMessage('CloseArtVaultRequired');
  end;
  if Status <> 0 then
    Log('ArtVault shutdown check returned ' + IntToStr(Status));
end;

function ResolveSettingsHint: String;
var
  BootstrapPath: String;
  Lines: TArrayOfString;
  I: Integer;
  Line, DataRoot: String;
begin
  DataRoot := '';
  BootstrapPath := ExpandConstant('{localappdata}\Lightko\ArtVault\bootstrap.json');
  if FileExists(BootstrapPath) then
  begin
    if LoadStringsFromFile(BootstrapPath, Lines) then
    begin
      for I := 0 to GetArrayLength(Lines) - 1 do
      begin
        Line := Trim(Lines[I]);
        if Pos('"dataRoot"', Line) > 0 then
        begin
          Line := Copy(Line, Pos(':', Line) + 1, MaxInt);
          Line := Trim(Line);
          if (Length(Line) > 0) and (Line[1] = '"') then
            Delete(Line, 1, 1);
          if (Length(Line) > 0) and (Line[Length(Line)] = ',') then
            Delete(Line, Length(Line), 1);
          if (Length(Line) > 0) and (Line[Length(Line)] = '"') then
            Delete(Line, Length(Line), 1);
          StringChangeEx(Line, '\\', '\', True);
          DataRoot := Line;
          Break;
        end;
      end;
    end;
  end;

  Result := ExpandConstant('{localappdata}\Lightko\ArtVault');
  if DataRoot <> '' then
    Result := Result + #13#10 + DataRoot;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  { Never delete DB/media/bootstrap/settings. No «delete user data» checkbox. }
  if CurUninstallStep <> usPostUninstall then
    Exit;
  if UninstallSilent then
    Exit;

  { SuppressibleMsgBox honors /SUPPRESSMSGBOXES and UninstallSilent. }
  SuppressibleMsgBox(
    FmtMessage(CustomMessage('UninstallDataKept'), [ResolveSettingsHint]),
    mbInformation, MB_OK, IDOK);
end;
