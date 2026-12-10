; Manager-only package. Never add IPBan lifecycle commands, ProgramData cleanup,
; broad directory wildcards, or installer-time runtime configuration here.
#ifndef ProductVersion
  #error ProductVersion must be supplied by Build-Installer.ps1
#endif
#define Root AddBackslash(SourcePath) + "..\.."
#ifndef PortableRoot
  #define PortableRoot Root + "\artifacts\portable"
#endif

[Setup]
AppId={{77A25141-5B02-4566-ABDA-84EB07736EFA}
AppName=EXPC IPBan Manager
AppVersion={#ProductVersion}
AppVerName=EXPC IPBan Manager v{#ProductVersion}
AppPublisher=EXPC
VersionInfoVersion={#ProductVersion}.0
VersionInfoProductVersion={#ProductVersion}
DefaultDirName={localappdata}\Programs\EXPC\IPBan Manager
DefaultGroupName=EXPC IPBan Manager
DisableProgramGroupPage=yes
DisableWelcomePage=no
DisableDirPage=yes
UsePreviousAppDir=no
; Non-administrative install MODE selects HKCU/current-user registration, even when
; Setup is explicitly launched elevated by the owning administrator (checked below).
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir={#Root}\artifacts\installer
OutputBaseFilename=EXPC-IPBan-Manager-v{#ProductVersion}-Setup-x64
SetupIconFile={#Root}\assets\EXPC-IPBan.ico
UninstallDisplayIcon={app}\EXPC.IPBanManager.exe
UninstallDisplayName=EXPC IPBan Manager
AppMutex=Global\EXPC.IPBanManager.GUI
CloseApplications=no
RestartApplications=no
Compression=lzma2
SolidCompression=yes
WizardStyle=modern dark
SetupLogging=yes
Uninstallable=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"

[Files]
Source: "{#PortableRoot}\EXPC.IPBanManager.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PortableRoot}\LICENSES\*"; DestDir: "{app}\LICENSES"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\EXPC IPBan Manager\EXPC IPBan Manager"; Filename: "{app}\EXPC.IPBanManager.exe"; WorkingDir: "{app}"; IconFilename: "{app}\EXPC.IPBanManager.exe"; IconIndex: 0
Name: "{userdesktop}\EXPC IPBan Manager"; Filename: "{app}\EXPC.IPBanManager.exe"; WorkingDir: "{app}"; IconFilename: "{app}\EXPC.IPBanManager.exe"; IconIndex: 0

[CustomMessages]
english.ProtectedDirectory=This directory is reserved for IPBan or runtime data. Select a separate EXPC Manager application directory.
russian.ProtectedDirectory=Этот каталог предназначен для IPBan или runtime-данных. Выберите отдельный каталог приложения EXPC Manager.
english.OwnerAdmin=Close Setup and run it as administrator under the Windows administrator profile that will own Manager. Installation is current-user only.
russian.OwnerAdmin=Закройте Setup и запустите его от имени администратора в профиле Windows, которому будет принадлежать Manager. Установка только для этого пользователя.
english.LegacyUnsafe=Old Manager installation could not be positively verified. Migration stopped; IPBan and runtime data were not changed.
russian.LegacyUnsafe=Старая установка Manager не подтверждена. Миграция остановлена; IPBan и runtime-данные не изменены.
english.MigrationFailed=New current-user Manager is installed, but old Manager cleanup is incomplete. Do not claim migration success. Retry Setup or inspect the old Manager installation; IPBan data must be preserved.
russian.MigrationFailed=Новый Manager установлен для текущего пользователя, но очистка старого Manager не завершена. Миграция НЕ подтверждена. Повторите Setup или проверьте старый Manager; данные IPBan необходимо сохранить.

[Code]
const
  LegacyKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{77A25141-5B02-4566-ABDA-84EB07736EFA}_is1';
var
  LegacyPlanned, MigrationFailed: Boolean;
  LegacyUninstallerHash, LegacyUninstallDataHash: String;

function WithinPath(Candidate, ProtectedPath: String): Boolean;
begin
  Result := (CompareText(Candidate, ProtectedPath) = 0) or
    (Pos(Lowercase(AddBackslash(ProtectedPath)), Lowercase(AddBackslash(Candidate))) = 1);
end;

function GetFileAttributes(FileName: String): LongWord;
  external 'GetFileAttributesW@kernel32.dll stdcall';

function OrdinaryPath(Target: String): Boolean;
var Parent: String; Attributes: LongWord;
begin
  Result := True;
  while Target <> '' do begin
    Attributes := GetFileAttributes(Target);
    if (Attributes <> $FFFFFFFF) and ((Attributes and $400) <> 0) then begin Result := False; Exit; end;
    Parent := ExtractFileDir(Target);
    if Parent = Target then Exit;
    Target := Parent;
  end;
end;

function LegacyDirectory(): String;
begin
  Result := ExpandConstant('{commonpf64}\EXPC\IPBan Manager');
end;

function KnownLegacyHash(Version, Hash: String): Boolean;
begin
  Result := ((Version = '0.5.0') and (CompareText(Hash, 'EDF469DB6DC13656C3334C7FAFBCCC9E821DECE0121D5EA256B37F412E30C685') = 0)) or
    ((Version = '0.5.1') and (CompareText(Hash, '530D171A13873E04825F4DE09736BC731925950C7172812BC3425EB196A52AFB') = 0)) or
    ((Version = '0.5.2') and (CompareText(Hash, '51FCDC25CAA1A8307A928A480758980854C39945569596AF7328DD985B7B2357') = 0)) or
    ((Version = '0.5.3') and (CompareText(Hash, '8F222551C478842A177D1B78D00829BC35C2975E1AAD8D172077A0198800B6E7') = 0)) or
    ((Version = '0.5.4') and (CompareText(Hash, '54192798B3D8A8A6FCACA1EFF8D18525BFF799F9818BE8040CCDCF90BA85CCCD') = 0));
end;

function VerifyLegacy(): Boolean;
var Location, DisplayName, Version, UninstallCommand, BinaryVersion, ExpectedCommand: String;
begin
  Result := False;
  if RegKeyExists(HKLM32, LegacyKey) then Exit;
  if not RegQueryStringValue(HKLM64, LegacyKey, 'InstallLocation', Location) then Exit;
  if CompareText(RemoveBackslashUnlessRoot(Location), LegacyDirectory()) <> 0 then Exit;
  if not OrdinaryPath(LegacyDirectory()) then Exit;
  if not OrdinaryPath(LegacyDirectory() + '\EXPC.IPBanManager.exe') then Exit;
  if not RegQueryStringValue(HKLM64, LegacyKey, 'DisplayName', DisplayName) then Exit;
  if DisplayName <> 'EXPC IPBan Manager' then Exit;
  if not RegQueryStringValue(HKLM64, LegacyKey, 'DisplayVersion', Version) then Exit;
  if not GetVersionNumbersString(LegacyDirectory() + '\EXPC.IPBanManager.exe', BinaryVersion) then Exit;
  if BinaryVersion <> Version + '.0' then Exit;
  if not KnownLegacyHash(Version, GetSHA256OfFile(LegacyDirectory() + '\EXPC.IPBanManager.exe')) then Exit;
  if not FileExists(LegacyDirectory() + '\unins000.exe') then Exit;
  if not FileExists(LegacyDirectory() + '\unins000.dat') then Exit;
  if not OrdinaryPath(LegacyDirectory() + '\unins000.exe') or not OrdinaryPath(LegacyDirectory() + '\unins000.dat') then Exit;
  if not RegQueryStringValue(HKLM64, LegacyKey, 'UninstallString', UninstallCommand) then Exit;
  ExpectedCommand := '"' + LegacyDirectory() + '\unins000.exe"';
  if CompareText(UninstallCommand, ExpectedCommand) <> 0 then Exit;
  Result := True;
end;

function ProtectedTarget(): Boolean;
var Target: String;
    Parent: String;
    Attributes: LongWord;
begin
  Target := RemoveBackslashUnlessRoot(ExpandFileName(WizardDirValue));
  Result := (CompareText(Target, ExpandConstant('{localappdata}\Programs\EXPC\IPBan Manager')) <> 0) or
    (Length(Target) <= 3) or WithinPath(Target, 'C:\Tools\IPBan') or
    WithinPath(Target, ExpandConstant('{commonpf64}\IPBan')) or
    WithinPath(Target, ExpandConstant('{commonappdata}\EXPC\IPBanManager'));
  while not Result do
  begin
    Attributes := GetFileAttributes(Target);
    if (Attributes <> $FFFFFFFF) and ((Attributes and $400) <> 0) then Result := True;
    Parent := ExtractFileDir(Target);
    if (Parent = Target) or (Parent = '') then Break;
    Target := Parent;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if not IsAdmin or IsAdminInstallMode then begin Result := CustomMessage('OwnerAdmin'); Exit; end;
  if ProtectedTarget() then begin Result := CustomMessage('ProtectedDirectory'); Exit; end;
  LegacyPlanned := RegKeyExists(HKLM64, LegacyKey) or RegKeyExists(HKLM32, LegacyKey);
  if LegacyPlanned then begin
    if not VerifyLegacy() then begin Result := CustomMessage('LegacyUnsafe'); Exit; end;
    LegacyUninstallerHash := GetSHA256OfFile(LegacyDirectory() + '\unins000.exe');
    LegacyUninstallDataHash := GetSHA256OfFile(LegacyDirectory() + '\unins000.dat');
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var ExitCode: Integer;
begin
  if (CurStep <> ssPostInstall) or not LegacyPlanned then Exit;
  MigrationFailed := True;
  { New payload is already installed: a failed migration never strands the user without Manager. }
  if not VerifyLegacy() then Exit;
  if CompareText(GetSHA256OfFile(LegacyDirectory() + '\unins000.exe'), LegacyUninstallerHash) <> 0 then Exit;
  if CompareText(GetSHA256OfFile(LegacyDirectory() + '\unins000.dat'), LegacyUninstallDataHash) <> 0 then Exit;
  { Never execute a registry-provided command. Only this verified, canonical Manager uninstaller. }
  if not Exec(LegacyDirectory() + '\unins000.exe', '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART', LegacyDirectory(), SW_HIDE, ewWaitUntilTerminated, ExitCode) then Exit;
  if ExitCode <> 0 then Exit;
  if RegKeyExists(HKLM64, LegacyKey) then Exit;
  if FileExists(ExpandConstant('{commondesktop}\EXPC IPBan Manager.lnk')) then Exit;
  if FileExists(ExpandConstant('{commonprograms}\EXPC IPBan Manager\EXPC IPBan Manager.lnk')) then Exit;
  MigrationFailed := False;
  Log('Manager-only migration completed. IPBan backend and ProgramData excluded.');
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if (CurPageID = wpFinished) and MigrationFailed then WizardForm.FinishedLabel.Caption := CustomMessage('MigrationFailed');
end;

function GetCustomSetupExitCode(): Integer;
begin
  if MigrationFailed then Result := 10 else Result := 0;
end;
