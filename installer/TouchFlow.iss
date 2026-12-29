; Per-user installer: no administrator rights needed.
; Built by build.ps1, which passes the published app folder as AppFiles.
#ifndef AppFiles
  #define AppFiles "..\artifacts\app"
#endif
#ifndef OutDir
  #define OutDir "..\dist"
#endif
#define AppVersion "1.0.1"

[Setup]
AppId={{6E0B6B0E-5D0B-4E0C-9C0D-7A3F1F0C2A11}
AppName=TouchFlow
AppVersion={#AppVersion}
AppVerName=TouchFlow {#AppVersion}
AppPublisher=TouchFlow
AppComments=Your Trackpad. Your Control.
DefaultDirName={autopf}\TouchFlow
DefaultGroupName=TouchFlow
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir={#OutDir}
OutputBaseFilename=TouchFlow-Setup-{#AppVersion}
SetupIconFile=..\src\TouchFlow.UI\Assets\TouchFlow.ico
UninstallDisplayIcon={app}\TouchFlow.exe
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; Matches the app's single-instance mutex, so files are never replaced while it runs.
AppMutex=TouchFlow.SingleInstance

[Tasks]
Name: "startup"; Description: "Start TouchFlow when I sign in to Windows"
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Files]
Source: "{#AppFiles}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\TouchFlow"; Filename: "{app}\TouchFlow.exe"
Name: "{autodesktop}\TouchFlow"; Filename: "{app}\TouchFlow.exe"; Tasks: desktopicon

[Registry]
; Same value the in-app "Start with Windows" switch writes.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "TouchFlow"; ValueData: """{app}\TouchFlow.exe"" --background"; Tasks: startup

[Run]
Filename: "{app}\TouchFlow.exe"; Description: "{cm:LaunchProgram,TouchFlow}"; Flags: nowait postinstall skipifsilent

[Code]
procedure CurUninstallStepChanged(Step: TUninstallStep);
begin
  if Step = usPostUninstall then
  begin
    // The app may have added this itself after installation.
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'TouchFlow');
    if not UninstallSilent then
      if MsgBox('Also delete your TouchFlow settings and profiles?', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
        DelTree(ExpandConstant('{localappdata}\TouchFlow'), True, True, True);
  end;
end;
