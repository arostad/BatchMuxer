; BatchMuxer per-user installer (Inno Setup 6).
; Built from the already-signed self-contained win-x64 publish folder:
;   ISCC.exe /DMyAppVersion=0.1.16 /DPublishDir=<signed publish folder> /DOutputDir=<folder> installer\BatchMuxer.iss
; No admin: installs to %LOCALAPPDATA%\Programs\BatchMuxer and writes only HKCU.

#ifndef MyAppVersion
  #define MyAppVersion "0.1.16"
#endif
#ifndef PublishDir
  #define PublishDir "..\artifacts\publish"
#endif
#ifndef OutputDir
  #define OutputDir "..\artifacts\release"
#endif

#define AppExe "BatchMuxer.App.exe"
; Fixed AppId: upgrades and reinstalls replace the same install. Never change it.
#define AppIdGuid "3307BDB6-8867-4944-BB9A-BB3A950D7F9B"

[Setup]
AppId={{{#AppIdGuid}}
AppName=BatchMuxer
AppVersion={#MyAppVersion}
AppVerName=BatchMuxer {#MyAppVersion}
AppPublisher=Andy Rostad
AppPublisherURL=https://github.com/arostad/BatchMuxer
AppSupportURL=https://github.com/arostad/BatchMuxer/issues
AppUpdatesURL=https://github.com/arostad/BatchMuxer/releases
AppCopyright=Copyright (c) 2026 Andy Rostad. MIT License.
VersionInfoCompany=Andy Rostad
VersionInfoDescription=BatchMuxer Setup
VersionInfoProductName=BatchMuxer
VersionInfoProductTextVersion={#MyAppVersion}
UninstallDisplayName=BatchMuxer
UninstallDisplayIcon={app}\{#AppExe}
SetupIconFile=..\src\BatchMuxer.App\Assets\BatchMuxer.ico
LicenseFile=..\LICENSE
InfoBeforeFile=privacy.txt
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=
DefaultDirName={localappdata}\Programs\BatchMuxer
DisableProgramGroupPage=yes
UsePreviousAppDir=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
CloseApplications=yes
RestartApplications=no
Compression=lzma2/ultra64
SolidCompression=yes
LZMAUseSeparateProcess=yes
WizardStyle=modern
OutputDir={#OutputDir}
#ifndef OutputBase
  #define OutputBase "BatchMuxer-Installer-v" + MyAppVersion
#endif
OutputBaseFilename={#OutputBase}

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "updatecheck"; Description: "Check for updates at launch (anonymous country and region count only)"; GroupDescription: "Updates:"

[Files]
; Everything in the publish folder, which CI signs before compiling this installer.
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\BatchMuxer"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"
Name: "{userdesktop}\BatchMuxer"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,BatchMuxer}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
Type: dirifempty; Name: "{app}"

[Code]
function SettingsFilePath: String;
begin
  Result := ExpandConstant('{localappdata}\BatchMuxer\settings.json');
end;

{ True only when settings.json explicitly turns launch update checks off. }
function UpdateChecksDisabledInSettings: Boolean;
var
  RawBytes: AnsiString;
  JsonText: String;
begin
  Result := False;
  if FileExists(SettingsFilePath) and LoadStringFromFile(SettingsFilePath, RawBytes) then
  begin
    JsonText := String(RawBytes);
    StringChangeEx(JsonText, ' ', '', True);
    StringChangeEx(JsonText, #9, '', True);
    StringChangeEx(JsonText, #13, '', True);
    StringChangeEx(JsonText, #10, '', True);
    Result := Pos('"CheckForUpdatesAtLaunch":false', JsonText) > 0;
  end;
end;

{ UsePreviousTasks restores the saved task list on upgrade, which leaves a task that did not
  exist in the older install unchecked. Mirror settings.json instead: checked unless the user
  turned launch update checks off. desktopicon keeps whatever Inno restored. }
procedure InitializeWizard;
var
  Tasks: String;
begin
  Tasks := '';
  if WizardIsTaskSelected('desktopicon') then
    Tasks := 'desktopicon';
  if not UpdateChecksDisabledInSettings then
  begin
    if Tasks <> '' then
      Tasks := Tasks + ',';
    Tasks := Tasks + 'updatecheck';
  end;
  WizardSelectTasks(Tasks);
end;

{ Interactive re-check after the user had turned launch update checks off. }
procedure EnableUpdateChecksAtLaunch;
var
  RawBytes: AnsiString;
  JsonText: String;
begin
  if UpdateChecksDisabledInSettings and LoadStringFromFile(SettingsFilePath, RawBytes) then
  begin
    JsonText := String(RawBytes);
    StringChangeEx(JsonText, '"CheckForUpdatesAtLaunch": false', '"CheckForUpdatesAtLaunch": true', True);
    StringChangeEx(JsonText, '"CheckForUpdatesAtLaunch":false', '"CheckForUpdatesAtLaunch":true', True);
    SaveStringToFile(SettingsFilePath, JsonText, False);
  end;
end;
procedure CurStepChanged(CurStep: TSetupStep);
var
  SettingsDir, SettingsPath: String;
  RawBytes: AnsiString;
  JsonText: String;
  BracePos: Integer;
begin
  if (CurStep = ssPostInstall) and (not WizardSilent()) and WizardIsTaskSelected('updatecheck') then
  begin
    EnableUpdateChecksAtLaunch;
  end
  else if (CurStep = ssPostInstall) and (not WizardSilent()) and (not WizardIsTaskSelected('updatecheck')) then
  begin
    SettingsDir := ExpandConstant('{localappdata}\BatchMuxer');
    SettingsPath := SettingsDir + '\settings.json';
    ForceDirectories(SettingsDir);
    if not FileExists(SettingsPath) then
    begin
      SaveStringToFile(SettingsPath, '{"Schema":1,"CheckForUpdatesAtLaunch":false}', False);
    end
    else if LoadStringFromFile(SettingsPath, RawBytes) then
    begin
      JsonText := String(RawBytes);
      if Pos('"CheckForUpdatesAtLaunch"', JsonText) > 0 then
      begin
                SaveStringToFile(SettingsPath, JsonText, False);
      end
      else
      begin
        BracePos := Pos('{', JsonText);
        if BracePos > 0 then
        begin
          Insert('"CheckForUpdatesAtLaunch":false,', JsonText, BracePos + 1);
          SaveStringToFile(SettingsPath, JsonText, False);
        end;
      end;
    end;
  end;
end;
