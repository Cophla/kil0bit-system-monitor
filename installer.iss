; Kil0bit System Monitor Inno Setup script

#define PawnIOInstaller "PawnIO_setup.exe"
#define PawnIOSha256 "1f519a22e47187f70a1379a48ca604981c4fcf694f4e65b734aaa74a9fba3032"
#if LowerCase(GetSHA256OfFile(AddBackslash(SourcePath) + PawnIOInstaller)) != PawnIOSha256
  #error PawnIO_setup.exe must match the official PawnIO 2.2.0 installer.
#endif

; The framework-dependent publish stores the sensor library under its runtime folders.
#if !FileExists(AddBackslash(SourcePath) + "release-output\runtimes\win-x64\lib\net10.0\LibreHardwareMonitorLib.dll")
  #error The published Libre Hardware Monitor library is missing from release-output.
#endif

[Setup]
AppId={{D3F1E2A3-4B5C-6D7E-8F9A-0B1C2D3E4F5G}
AppName=Kil0bit System Monitor
AppVersion={#AppVersion}
AppMutex=Local\Kil0bitSystemMonitor_SingleInstance_Mutex
AppPublisher=KB - kil0bit
AppPublisherURL=https://github.com/kil0bit-kb/kil0bit-system-monitor
AppSupportURL=https://github.com/kil0bit-kb/kil0bit-system-monitor/issues
AppUpdatesURL=https://github.com/kil0bit-kb/kil0bit-system-monitor/releases
DefaultDirName={autopf}\Kil0bit System Monitor
DisableProgramGroupPage=yes
PrivilegesRequired=admin
DisableDirPage=yes
UsePreviousAppDir=no
OutputBaseFilename=Kil0bitSystemMonitor-v{#AppVersion}-Setup
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
SetupIconFile=icon.ico
UninstallDisplayIcon={app}\Kil0bitSystemMonitor.exe

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "pawnio"; Description: "Install the PawnIO driver for CPU temperature monitoring"; Flags: unchecked; Check: NeedsPawnIO
Name: "adminlaunch"; Description: "Enable administrator launch (Needed for CPU temperature monitoring)"; Flags: unchecked
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PawnIOInstaller}"; Flags: dontcopy noencryption
Source: "RegisterLaunchTasks.ps1"; Flags: dontcopy
; The source path will be where dotnet publish outputs the files
Source: "release-output\Kil0bitSystemMonitor.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "release-output\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
; Include the icon for the installer itself
Source: "icon.ico"; DestDir: "{app}"; Flags: ignoreversion
Source: "README.md"; DestDir: "{app}"; Flags: ignoreversion; AfterInstall: RegisterLaunchTasks

[Icons]
Name: "{userprograms}\Kil0bit System Monitor"; Filename: "{sys}\schtasks.exe"; Parameters: "/Run /TN ""Kil0bit System Monitor"""; IconFilename: "{app}\icon.ico"; Check: ElevatedLaunchReady
Name: "{userdesktop}\Kil0bit System Monitor"; Filename: "{sys}\schtasks.exe"; Parameters: "/Run /TN ""Kil0bit System Monitor"""; IconFilename: "{app}\icon.ico"; Tasks: desktopicon; Check: ElevatedLaunchReady
Name: "{userprograms}\Kil0bit System Monitor"; Filename: "{app}\Kil0bitSystemMonitor.exe"; Check: not ElevatedLaunchReady
Name: "{userdesktop}\Kil0bit System Monitor"; Filename: "{app}\Kil0bitSystemMonitor.exe"; Tasks: desktopicon; Check: not ElevatedLaunchReady

[Registry]
Root: HKCU; Subkey: "Software\Kil0bit\SystemMonitor"; ValueType: string; ValueName: "ScheduledExecutable"; ValueData: "{app}\Kil0bitSystemMonitor.exe"; Flags: uninsdeletevalue; Check: ElevatedLaunchReady
Root: HKCU; Subkey: "Software\Kil0bit\SystemMonitor"; ValueType: none; ValueName: "ScheduledExecutable"; Flags: deletevalue; Check: not ElevatedLaunchReady
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "Kil0bitSystemMonitor"; Flags: uninsdeletevalue

[Run]
Filename: "{sys}\schtasks.exe"; Parameters: "/Run /TN ""Kil0bit System Monitor"""; Description: "{cm:LaunchProgram,Kil0bit System Monitor}"; Flags: runhidden postinstall skipifsilent; Check: ElevatedLaunchReady and MayLaunchMonitor
Filename: "{app}\Kil0bitSystemMonitor.exe"; Description: "{cm:LaunchProgram,Kil0bit System Monitor}"; Flags: nowait postinstall skipifsilent; Check: not ElevatedLaunchReady and MayLaunchMonitor

[UninstallRun]
Filename: "{sys}\schtasks.exe"; Parameters: "/Delete /TN ""Kil0bit System Monitor"" /F"; Flags: runhidden; RunOnceId: "DeleteMonitorLaunchTask"
Filename: "{sys}\schtasks.exe"; Parameters: "/Delete /TN ""Kil0bit System Monitor Startup"" /F"; Flags: runhidden; RunOnceId: "DeleteMonitorStartupTask"

[Code]
var
  LaunchTasksRegistered: Boolean;
  PawnIORestartRequired: Boolean;

function NeedsPawnIO: Boolean;
var
  Major, Minor: Cardinal;
begin
  Result := False;
  if not IsWin64 then
    Exit;
  Result := not (
    RegKeyExists(HKLM, 'SYSTEM\CurrentControlSet\Services\PawnIO') and
    RegQueryDWordValue(HKLM64, 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO', 'VersionMajor', Major) and
    RegQueryDWordValue(HKLM64, 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO', 'VersionMinor', Minor) and
    ((Major > 2) or ((Major = 2) and (Minor >= 2))));
end;

function NeedRestart: Boolean;
begin
  Result := PawnIORestartRequired;
end;

function MayLaunchMonitor: Boolean;
begin
  Result := not PawnIORestartRequired;
end;

function ElevatedLaunchReady: Boolean;
begin
  Result := LaunchTasksRegistered;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ExitCode: Integer;
begin
  Result := '';
  if CompareText(ExpandConstant('{app}'), ExpandConstant('{autopf}\Kil0bit System Monitor')) <> 0 then
  begin
    Result := 'Install Kil0bit System Monitor in its default Program Files folder to enable administrator launch.';
    Exit;
  end;

  if not (WizardIsTaskSelected('pawnio') and NeedsPawnIO) then
    Exit;

  ExtractTemporaryFile('{#PawnIOInstaller}');
  if not Exec(ExpandConstant('{tmp}\{#PawnIOInstaller}'), '-install -silent',
    '', SW_HIDE, ewWaitUntilTerminated, ExitCode) then
    Log(Format('Could not start PawnIO setup (Windows error %d).', [ExitCode]))
  else
  begin
    Log(Format('PawnIO setup returned exit code %d.', [ExitCode]));
    if (ExitCode = 0) or (ExitCode = 3010) then
    begin
      PawnIORestartRequired := ExitCode = 3010;
      Exit;
    end;
  end;

  SuppressibleMsgBox(Format('PawnIO setup failed (code %d). Kil0bit System Monitor will still install. CPU temperature may be unavailable until PawnIO is installed.', [ExitCode]), mbInformation, MB_OK, IDOK);
end;

procedure RegisterLaunchTasks;
var
  Arguments, StartupKey, StartupCommand, OutputLine: String;
  ExitCode, I: Integer;
  Output: TExecOutput;
  EnableAdminLaunch, TasksUpdated: Boolean;
begin
  EnableAdminLaunch := WizardIsTaskSelected('adminlaunch');
  ExtractTemporaryFile('RegisterLaunchTasks.ps1');
  Arguments := '-NoProfile -NonInteractive -ExecutionPolicy RemoteSigned -File "' +
    ExpandConstant('{tmp}\RegisterLaunchTasks.ps1') + '" -InstallDirectory "' + ExpandConstant('{app}') + '"';
  if not EnableAdminLaunch then
    Arguments := Arguments + ' -Disable';
  ExitCode := -1;
  TasksUpdated := False;
  if ExecAndCaptureOutput(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'), Arguments,
    '', SW_HIDE, ewWaitUntilTerminated, ExitCode, Output) then
  begin
    TasksUpdated := ExitCode = 0;
    for I := 0 to GetArrayLength(Output.StdErr) - 1 do
    begin
      OutputLine := Output.StdErr[I];
      Log(OutputLine);
    end;
  end;
  LaunchTasksRegistered := EnableAdminLaunch and TasksUpdated;

  if not TasksUpdated then
  begin
    Log(Format('Administrator launch task update failed with exit code %d.', [ExitCode]));
    if EnableAdminLaunch then
      SuppressibleMsgBox('Setup could not enable administrator launch. You can start the monitor normally or use Run as administrator.', mbInformation, MB_OK, IDOK)
    else
      SuppressibleMsgBox('Setup could not remove existing administrator launch tasks. New shortcuts start the monitor normally. Review the Kil0bit System Monitor tasks in Windows Task Scheduler.', mbInformation, MB_OK, IDOK);
  end;

  StartupKey := 'Software\Microsoft\Windows\CurrentVersion\Run';
  if not RegValueExists(HKCU, StartupKey, 'Kil0bitSystemMonitor') then
    Exit;
  if LaunchTasksRegistered then
    StartupCommand := '"' + ExpandConstant('{sys}\schtasks.exe') + '" /Run /TN "Kil0bit System Monitor Startup"'
  else
    StartupCommand := '"' + ExpandConstant('{app}\Kil0bitSystemMonitor.exe') + '" --startup';
  RegWriteStringValue(HKCU, StartupKey, 'Kil0bitSystemMonitor', StartupCommand);
end;
