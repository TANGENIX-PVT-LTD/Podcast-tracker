; Builds PodTrackio-Setup.exe: per-user install (no admin prompt), Start menu + desktop shortcut.
#define AppVersion GetEnv("PODTRACKIO_VERSION")
[Setup]
AppId={{6F1C2B9E-5A44-4E0B-9C1D-7B2E8D4F3A10}
AppName=PodTrackio
AppVersion={#AppVersion}
AppPublisher=Tangenix
DefaultDirName={localappdata}\Programs\PodTrackio
DisableProgramGroupPage=yes
DisableDirPage=yes
PrivilegesRequired=lowest
OutputDir=..\out
OutputBaseFilename=PodTrackio-Setup
SetupIconFile=..\src\PodTrackio.App\Assets\PodTrackio.ico
UninstallDisplayIcon={app}\PodTrackio.exe
Compression=lzma2/ultra64
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
WizardStyle=modern
CloseApplications=yes

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"

[Files]
Source: "..\out\app\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\PodTrackio"; Filename: "{app}\PodTrackio.exe"
Name: "{autodesktop}\PodTrackio"; Filename: "{app}\PodTrackio.exe"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Classes\podtrackio"; ValueType: string; ValueData: "URL:PodTrackio"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\podtrackio"; ValueName: "URL Protocol"; ValueType: string; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\podtrackio\shell\open\command"; ValueType: string; ValueData: """{app}\PodTrackio.exe"" ""%1"""

[Run]
Filename: "{app}\PodTrackio.exe"; Description: "Open PodTrackio"; Flags: nowait postinstall

[Code]
// PodTrackio keeps running in the tray when its window is closed, which locks its files.
// Close it before installing or uninstalling.
procedure CloseRunningPodTrackio();
var
  Code: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /T /IM PodTrackio.exe', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Sleep(800);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  CloseRunningPodTrackio();
  Result := '';
end;

function InitializeUninstall(): Boolean;
begin
  CloseRunningPodTrackio();
  Result := True;
end;
