#define ExeName "GameStatsTracker.Desktop.exe"
#if Channel == "ClosedBeta"
  #define DisplayName "GameStatsTracker (Closed Beta)"
  #define FolderName "GameStatsTracker-Beta"
#else
  #define DisplayName "GameStatsTracker"
  #define FolderName "GameStatsTracker"
#endif

[Setup]
AppId=KR04I.GameStatsTracker.{#Channel}
AppName={#DisplayName}
AppVersion={#AppVersion}
#if Channel == "Stable"
AppVerName={#DisplayName} v{#AppVersion}
UninstallDisplayName={#DisplayName} v{#AppVersion}
VersionInfoVersion={#AppVersion}.{#Revision}
VersionInfoProductVersion={#AppVersion}
VersionInfoProductTextVersion={#AppVersion}
#endif
AppPublisher=KR04I
AppPublisherURL=https://github.com/{#Repository}
SetupIconFile=..\..\GameStatsTracker.Desktop\Assets\GST_Logo.ico
WizardSmallImageFile=..\..\GameStatsTracker.Desktop\Assets\GST_Logo.png
AppMutex=GameStatsTracker.{#Channel}
DefaultDirName={localappdata}\Programs\{#FolderName}
UninstallDisplayIcon={app}\{#ExeName}
DisableProgramGroupPage=yes
DisableDirPage=no
UsePreviousAppDir=yes
AllowRootDirectory=no
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
CloseApplications=no
RestartApplications=no
WizardStyle=modern
Compression=lzma2/normal
SolidCompression=yes
OutputDir={#Assets}
OutputBaseFilename=GameStatsTracker-{#AppVersion}-win-x64-Setup

[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Files]
Source: "{#Desktop}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\{#DisplayName}"; Filename: "{app}\{#ExeName}"; WorkingDir: "{app}"

[Run]
Filename: "{app}\{#ExeName}"; WorkingDir: "{app}"; Description: "{cm:LaunchProgram,{#DisplayName}}"; Flags: nowait postinstall skipifsilent
Filename: "{app}\{#ExeName}"; WorkingDir: "{app}"; Flags: nowait skipifnotsilent; Check: IsUpdate

[Code]
function IsUpdate: Boolean;
begin
  Result := ExpandConstant('{param:GSTUPDATE|0}') = '1';
end;

function InitializeSetup: Boolean;
var
  Attempt: Integer;
begin
  Result := True;
  if IsUpdate then
  begin
    { The caller exits only after successfully starting Setup. Never force-close another instance. }
    for Attempt := 1 to 100 do
    begin
      if not CheckForMutexes('GameStatsTracker.{#Channel}') then Exit;
      Sleep(100);
    end;
  end;
end;
