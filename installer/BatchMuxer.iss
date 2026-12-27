; BatchMuxer per-user installer (Inno Setup 6).
; Built from the already-signed self-contained win-x64 publish folder:
;   ISCC.exe /DMyAppVersion=0.1.0-beta.1 /DPublishDir=<signed publish folder> /DOutputDir=<folder> installer\BatchMuxer.iss
; No admin: installs to %LOCALAPPDATA%\Programs\BatchMuxer and writes only HKCU.

#ifndef MyAppVersion
  #define MyAppVersion "0.1.0-beta.1"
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
Name: "updatecheck"; Description: "Check for updates at launch (anonymous country and region count only)"; GroupDescription: "Updates:"; Flags: checkedonce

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
procedure CurStepChanged(CurStep: TSetupStep);
var
  SettingsDir, SettingsPath: String;
  RawBytes: AnsiString;
  JsonText: String;
  BracePos: Integer;
begin
  if (CurStep = ssPostInstall) and (not WizardIsTaskSelected('updatecheck')) then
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
        StringChangeEx(JsonText, '"CheckForUpdatesAtLaunch": true', '"CheckForUpdatesAtLaunch": false', True);
        StringChangeEx(JsonText, '"CheckForUpdatesAtLaunch":true', '"CheckForUpdatesAtLaunch":false', True);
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
