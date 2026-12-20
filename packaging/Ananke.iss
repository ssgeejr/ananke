#ifndef AppVersion
  #error AppVersion is required
#endif
#ifndef PublishDir
  #error PublishDir is required
#endif
#ifndef DependencyDir
  #error DependencyDir is required
#endif
#ifndef OutputDir
  #error OutputDir is required
#endif

[Setup]
AppId={{FBD93790-3E37-4D20-8E9A-C6A8BBB26A63}
AppName=Ananke
AppVersion={#AppVersion}
AppPublisher=814north
AppPublisherURL=https://github.com/ssgeejr/ananke
DefaultDirName={%USERPROFILE}\AppData\Ananke
DisableDirPage=yes
UsePreviousAppDir=no
DefaultGroupName=Ananke
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
AppMutex=Local\Ananke.Controller.8090
CloseApplications=no
RestartApplications=no
UninstallDisplayIcon={app}\Ananke.exe
SetupIconFile=..\src\Assets\Ananke.ico
OutputDir={#OutputDir}
OutputBaseFilename=Ananke-Setup-{#AppVersion}-win-x64
Compression=lzma2
SolidCompression=yes
WizardStyle=modern

[Dirs]
Name: "{app}"; Flags: uninsneveruninstall
Name: "{%USERPROFILE}\config\ananke"; Flags: uninsneveruninstall
Name: "{%USERPROFILE}\config\ananke\models"; Flags: uninsneveruninstall

[Files]
Source: "{#PublishDir}\Ananke.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#DependencyDir}\WinSW-x64.exe"; DestDir: "{app}"; Flags: onlyifdoesntexist
Source: "config.toml"; DestDir: "{%USERPROFILE}\config\ananke"; Flags: onlyifdoesntexist uninsneveruninstall
Source: "{#DependencyDir}\WinSW-LICENSE.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "Ananke-LICENSE.txt"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\Ananke\Ananke"; Filename: "{app}\Ananke.exe"; WorkingDir: "{app}"
Name: "{userdesktop}\Ananke"; Filename: "{app}\Ananke.exe"; WorkingDir: "{app}"

[Run]
Filename: "{app}\Ananke.exe"; Description: "Open Ananke"; Flags: nowait postinstall skipifsilent

[Code]
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  BackupDir: String;
  ExistingExe: String;
begin
  Result := '';
  if CompareText(WizardDirValue, ExpandConstant('{%USERPROFILE}\AppData\Ananke')) <> 0 then
  begin
    Result := 'Ananke uses your profile AppData\Ananke directory. Remove the custom installation directory option.';
    exit;
  end;
  if FileExists(ExpandConstant('{app}\WinSW-x64.exe')) then
    if CompareText(GetSHA256OfFile(ExpandConstant('{app}\WinSW-x64.exe')),
      '05b82d46ad331cc16bdc00de5c6332c1ef818df8ceefcd49c726553209b3a0da') <> 0 then
    begin
      Result := 'A different WinSW executable already exists in Ananke. Resolve the version conflict before retrying.';
      exit;
    end;
  ExistingExe := ExpandConstant('{app}\Ananke.exe');
  if FileExists(ExistingExe) then
  begin
    BackupDir := ExpandConstant('{%USERPROFILE}\config\ananke\backups\controller-') +
      GetDateTimeString('yyyymmdd-hhnnss', '-', ':');
    if not ForceDirectories(BackupDir) then
      Result := 'Could not create a controller backup directory.'
    else if not FileCopy(ExistingExe, BackupDir + '\Ananke.exe', True) then
      Result := 'Could not back up the previous controller.'
    else if CompareText(GetSHA256OfFile(ExistingExe),
      GetSHA256OfFile(BackupDir + '\Ananke.exe')) <> 0 then
      Result := 'Controller backup verification failed.';
  end;
end;
