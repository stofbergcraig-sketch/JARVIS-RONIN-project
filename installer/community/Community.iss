#define Payload GetEnv("RONIN_COMMUNITY_PAYLOAD")
#if Payload == "" || !FileExists(Payload + "\CommunitySetup.exe") || !FileExists(Payload + "\RONIN.community.sha256")
  #error Build the checked community payload using build-setup.ps1
#endif
[Setup]
AppName=RONIN Community
AppPublisher=RONIN
AppPublisherURL=https://github.com/stofbergcraig-sketch/JARVIS-RONIN-project
AppVersion=1.0.0-preview
VersionInfoVersion=1.0.0.0
#ifdef CommunityFixture
AppId=Ronin.Community.Fixture
DefaultDirName={src}\Community Test
CreateUninstallRegKey=no
OutputBaseFilename=Test-Community
Compression=none
#else
AppId=Ronin.Community
DefaultDirName={localappdata}\Programs\RONIN Community
#ifdef CommunityWeb
OutputBaseFilename=RONIN-Community-Web-Setup
Compression=lzma2/max
#else
OutputBaseFilename=RONIN-Community-Setup
Compression=lzma2/fast
#endif
SolidCompression=yes
LZMANumBlockThreads=1
#endif
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.22000
DisableProgramGroupPage=yes
DisableDirPage=yes
DisableReadyPage=no
UsePreviousAppDir=no
UsePreviousTasks=no
AllowUNCPath=no
AllowRootDirectory=no
SetupIconFile=..\..\apps\desktop\ronin.ico
UninstallDisplayIcon={app}\RONIN.exe
WizardStyle=modern
CloseApplications=no
RestartApplications=no
Uninstallable=yes
[Tasks]
Name: "runtimes"; Description: "Install missing Microsoft components for 3D and dictation (WebView2 and Visual C++ x64)"; GroupDescription: "Online setup. Shared components stay installed if you remove RONIN."
Name: "chat"; Description: "Set up Ollama and Qwen 3.5 4B for local chat (up to 6.5 GB to download, allow 12 GB free)"
Name: "freecad"; Description: "FreeCAD 26.3 for editable parts (361 MB download)"; GroupDescription: "Optional portable tools"; Flags: unchecked
Name: "blender"; Description: "Blender 5.3.1 for native scenes (425 MB download)"; Flags: unchecked
Name: "node"; Description: "Node.js 24 for Local Link (91 MB download, no automatic pairing)"; Flags: unchecked
[Files]
#ifdef CommunityWeb
#include "Recognition.iss"
Source: "{#Payload}\*"; DestDir: "{app}"; Excludes: "speech\*.onnx,speech\*.bin"; Flags: ignoreversion recursesubdirs
#else
Source: "{#Payload}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs
#endif
[Icons]
#ifdef CommunityFixture
Name: "{app}\Fixtures\RONIN Community"; Filename: "{app}\RONIN.exe"; WorkingDir: "{app}"; AppUserModelID: "Ronin.Community"
#else
Name: "{userprograms}\RONIN Community"; Filename: "{app}\RONIN.exe"; WorkingDir: "{app}"; AppUserModelID: "Ronin.Community"
Name: "{userprograms}\RONIN Community setup guide"; Filename: "{app}\START.txt"
#endif

[Code]
var
  Problems: String;
function Linked(const Path: String): Boolean;
var
  Entry: TFindRec;
begin
  Result := False;
  if FindFirst(Path, Entry) then begin
    Result := (Entry.Attributes and $400) <> 0;
    FindClose(Entry);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Release: Cardinal;
  Folder, Expected: String;
begin
  Result := '';
  Folder := ExpandConstant('{app}');
#ifdef CommunityFixture
  Expected := ExpandConstant('{src}\Community Test');
#else
  Expected := ExpandConstant('{localappdata}\Programs\RONIN Community');
#endif
  if (CompareText(Folder,Expected) <> 0) or Linked(Folder) or Linked(ExtractFileDir(Folder)) then
    Result := 'Use the standard local RONIN Community folder without links.'
  else if DirExists(Folder) then
    Result := 'This preview only supports a fresh folder. Uninstall the previous Community preview first. Check any remaining files before moving them. Your profile is stored separately.'
  else if not RegQueryDWordValue(HKLM64, 'SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full',
      'Release', Release) or (Release < 533320) or not FileExists(ExpandConstant('{sys}\winsqlite3.dll')) then
    Result := 'Run Windows Update for .NET Framework 4.8.1 and Windows SQLite, then try again.';
end;

function UpdateReadyMemo(Space, NewLine, UserInfo, DirInfo, TypeInfo, ComponentsInfo,
  GroupInfo, TasksInfo: String): String;
begin
  Result := DirInfo + NewLine + NewLine + TasksInfo + NewLine + NewLine +
#ifdef CommunityWeb
    'This web installer needs internet for 372 MB of verified speech recognition models.' + NewLine +
#endif
    'RONIN includes local dictation and text replies. The private voice stays with its owner.' + NewLine +
    'Selected downloads run after copying. Microsoft components can request approval. Ollama can run in the tray. Third-party tools and local models remain after uninstall.';
end;

procedure Component(const Id, Name: String);
var
  Code: Integer;
begin
  WizardForm.StatusLabel.Caption := 'Setting up ' + Name + '...';
  Code := -1;
  if not Exec(ExpandConstant('{app}\CommunitySetup.exe'), Id, ExpandConstant('{app}'),
      SW_SHOW, ewWaitUntilTerminated, Code) or (Code <> 0) then begin
    Log(Format('%s setup incomplete (%d)', [Name,Code]));
    Problems := Problems + #13#10 + Name + ' (' + IntToStr(Code) + ')';
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if (CurStep <> ssPostInstall) or WizardSilent then Exit;
  Problems := '';
  if WizardIsTaskSelected('runtimes') then begin
    Component('vc','Microsoft Visual C++');
    Component('webview','Microsoft WebView2');
  end;
  if WizardIsTaskSelected('chat') then Component('chat','Ollama and Qwen');
  if WizardIsTaskSelected('freecad') then Component('freecad','FreeCAD');
  if WizardIsTaskSelected('blender') then Component('blender','Blender');
  if WizardIsTaskSelected('node') then Component('node','Local Link runtime');
  if Problems <> '' then begin
    WizardForm.FinishedLabel.Caption :=
      'RONIN is installed. Some components need attention. Open the setup guide in Start to retry them.';
    MsgBox('These components need attention:' + Problems + #13#10 + #13#10 +
      'For code 3010, restart Windows. See RONIN Community setup guide in Start for retry commands.', mbInformation, MB_OK);
  end;
end;
