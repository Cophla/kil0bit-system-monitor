; MeterBar Inno Setup script

#define PawnIOInstaller "PawnIO_setup.exe"
#define CpuHelperInstaller "MeterBarCpuSensorHelper-Setup.exe"
#define CpuHelperSha256 GetSHA256OfFile(AddBackslash(SourcePath) + "Output\" + CpuHelperInstaller)
#define MonitorAppId "{D3F1E2A3-4B5C-6D7E-8F9A-0B1C2D3E4F5G}"
#define PawnIOSha256 "1f519a22e47187f70a1379a48ca604981c4fcf694f4e65b734aaa74a9fba3032"
#if LowerCase(GetSHA256OfFile(AddBackslash(SourcePath) + PawnIOInstaller)) != PawnIOSha256
  #error PawnIO_setup.exe must match the official PawnIO 2.2.0 installer.
#endif

; The win-x64 publish places the selected sensor library at the root.
#if !FileExists(AddBackslash(SourcePath) + "meterbar-publish\LibreHardwareMonitorLib.dll")
  #error The published Libre Hardware Monitor library is missing from meterbar-publish.
#endif

[Setup]
AppId={{#MonitorAppId}
AppName=MeterBar — The System Monitor
AppVersion={#AppVersion}
AppMutex=Local\MeterBar_SingleInstance_Mutex,Local\Kil0bitSystemMonitor_SingleInstance_Mutex
AppPublisher=Cophla
AppPublisherURL=https://github.com/Cophla/MeterBar
AppSupportURL=https://github.com/Cophla/MeterBar/issues
AppUpdatesURL=https://github.com/Cophla/MeterBar/releases
DefaultDirName={autopf}\MeterBar
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
DisableProgramGroupPage=yes
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=dialog
UsePreviousPrivileges=no
UsePreviousTasks=no
DisableDirPage=yes
UsePreviousAppDir=no
OutputBaseFilename=MeterBar-v{#AppVersion}-Setup
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
SetupIconFile=icon.ico
UninstallDisplayIcon={app}\MeterBar.exe

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "cpusensorhelper"; Description: "Enable CPU temperature support (requires administrator approval)"; Check: IsPersonalSensorSetup
Name: "pawnio"; Description: "Install the PawnIO driver for CPU temperature monitoring"; Check: NeedsPawnIO
Name: "adminlaunch"; Description: "Run the monitor as administrator to access CPU temperature sensors"; Check: IsAdminInstallMode
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "Output\{#CpuHelperInstaller}"; Flags: dontcopy
Source: "{#PawnIOInstaller}"; Flags: dontcopy noencryption
Source: "RegisterLaunchTasks.ps1"; Flags: dontcopy
; The source path will be where dotnet publish outputs the files
Source: "meterbar-publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
; Include the icon for the installer itself
Source: "icon.ico"; DestDir: "{app}"; Flags: ignoreversion
Source: "LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "README.md"; DestDir: "{app}"; Flags: ignoreversion; AfterInstall: RegisterLaunchTasks

[InstallDelete]
Type: files; Name: "{commonprograms}\Kil0bit System Monitor.lnk"; Check: IsAdminInstallMode
Type: files; Name: "{commondesktop}\Kil0bit System Monitor.lnk"; Check: IsAdminInstallMode
Type: files; Name: "{userprograms}\Kil0bit System Monitor (Administrator).lnk"; Check: IsAdminInstallMode
Type: files; Name: "{userprograms}\Kil0bit System Monitor (Personal).lnk"; Check: not IsAdminInstallMode
Type: files; Name: "{userdesktop}\Kil0bit System Monitor (Personal).lnk"; Check: not IsAdminInstallMode
Type: files; Name: "{userprograms}\Kil0bit System Monitor.lnk"; Check: IsAdminInstallMode

[Icons]
Name: "{commonprograms}\MeterBar"; Filename: "{app}\MeterBar.exe"; Check: IsAdminInstallMode
Name: "{userprograms}\MeterBar (Personal)"; Filename: "{app}\MeterBar.exe"; Check: not IsAdminInstallMode
Name: "{userprograms}\MeterBar (Administrator)"; Filename: "{sys}\schtasks.exe"; Parameters: "/Run /TN ""MeterBar"""; IconFilename: "{app}\icon.ico"; Check: ElevatedLaunchReady
Name: "{commondesktop}\MeterBar"; Filename: "{app}\MeterBar.exe"; Tasks: desktopicon; Check: IsAdminInstallMode
Name: "{userdesktop}\MeterBar (Personal)"; Filename: "{app}\MeterBar.exe"; Tasks: desktopicon; Check: not IsAdminInstallMode

[Registry]
Root: HKCU; Subkey: "Software\MeterBar"; ValueType: string; ValueName: "PersonalExecutable"; ValueData: "{app}\MeterBar.exe"; Flags: uninsdeletevalue; Check: not IsAdminInstallMode
Root: HKCU; Subkey: "Software\MeterBar"; ValueType: string; ValueName: "ScheduledExecutable"; ValueData: "{app}\MeterBar.exe"; Flags: uninsdeletevalue; Check: ElevatedLaunchReady
Root: HKCU; Subkey: "Software\MeterBar"; ValueType: none; ValueName: "ScheduledExecutable"; Flags: deletevalue; Check: IsAdminInstallMode and not ElevatedLaunchReady
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "MeterBar"; Flags: uninsdeletevalue; Check: IsAdminInstallMode
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "MeterBarPersonal"; Flags: uninsdeletevalue; Check: not IsAdminInstallMode

[Run]
Filename: "{sys}\schtasks.exe"; Parameters: "/Run /TN ""MeterBar"""; Description: "{cm:LaunchProgram,MeterBar}"; Flags: runhidden postinstall skipifsilent; Check: ElevatedLaunchReady and MayLaunchMonitor
Filename: "{app}\MeterBar.exe"; Description: "{cm:LaunchProgram,MeterBar}"; Flags: nowait postinstall skipifsilent; Check: not ElevatedLaunchReady and MayLaunchMonitor

[UninstallRun]
Filename: "{sys}\schtasks.exe"; Parameters: "/Delete /TN ""MeterBar"" /F"; Flags: runhidden; RunOnceId: "DeleteMonitorLaunchTask"; Check: IsAdminInstallMode
Filename: "{sys}\schtasks.exe"; Parameters: "/Delete /TN ""MeterBar Startup"" /F"; Flags: runhidden; RunOnceId: "DeleteMonitorStartupTask"; Check: IsAdminInstallMode

[Code]
#include "InstallerUpgrade.issinc"
#include "DesktopRuntime.issinc"

var
  LaunchTasksRegistered: Boolean;
  PawnIORestartRequired: Boolean;
  SettingsFileToDelete: String;
  LegacySettingsFileToDelete: String;

function InitializeUninstall: Boolean;
var
  SettingsDirectory, SettingsFile, LegacySettingsFile: String;
begin
  Result := True;
  if UninstallSilent then Exit;

  if IsAdminInstallMode then
  begin
    SettingsDirectory := ExpandConstant('{userappdata}\meterbar');
    LegacySettingsFile := ExpandConstant('{userappdata}\kil0bit-system-monitor\config.json');
  end
  else
  begin
    SettingsDirectory := ExpandConstant('{userappdata}\meterbar-personal');
    LegacySettingsFile := ExpandConstant('{userappdata}\kil0bit-system-monitor-personal\config.json');
  end;

  SettingsFile := AddBackslash(SettingsDirectory) + 'config.json';
  if not FileExists(SettingsFile) and not FileExists(LegacySettingsFile) then Exit;
  if MsgBox('Delete this installation''s saved settings for the Windows account running the uninstaller?' + #13#10 +
    'This also removes any saved settings from the previous installation of the same scope.',
    mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
  begin
    SettingsFileToDelete := SettingsFile;
    LegacySettingsFileToDelete := LegacySettingsFile;
  end;
end;

procedure DeleteSavedSettings(SettingsFile: String);
begin
  if (SettingsFile = '') or not FileExists(SettingsFile) then Exit;
  if DeleteFile(SettingsFile) then
    RemoveDir(ExtractFileDir(SettingsFile))
  else
    MsgBox('The saved settings could not be deleted. Close the monitor and remove this file to reset it:' + #13#10 +
      SettingsFile, mbInformation, MB_OK);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep <> usPostUninstall then Exit;
  DeleteSavedSettings(SettingsFileToDelete);
  DeleteSavedSettings(LegacySettingsFileToDelete);
end;

function IsPersonalSensorSetup: Boolean;
begin
  Result := IsWin64 and not IsAdminInstallMode;
end;

function NeedsPawnIO: Boolean;
var
  Major, Minor: Cardinal;
begin
  Result := False;
  if not IsAdminInstallMode or not IsWin64 then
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

function InstallPersonalCpuHelper(var ExitCode: Integer): Boolean;
var
  HelperPath: String;
  LockedHelper: TFileStream;
begin
  Result := False;
  ExitCode := -1;
  try
    ExtractTemporaryFile('{#CpuHelperInstaller}');
    HelperPath := ExpandConstant('{tmp}\{#CpuHelperInstaller}');
    { Keep the verified file open with read sharing only while Windows launches it. }
    LockedHelper := TFileStream.Create(HelperPath, fmOpenRead or fmShareDenyWrite);
    try
      if CompareText(GetSHA256OfStream(LockedHelper), '{#CpuHelperSha256}') <> 0 then
      begin
        Log('The extracted CPU temperature helper did not match the copy embedded in Setup.');
        Exit;
      end;
      Result := ShellExec('runas', HelperPath, '/VERYSILENT /NORESTART', '', SW_SHOW,
        ewWaitUntilTerminated, ExitCode) and (ExitCode = 0);
    finally
      LockedHelper.Free;
    end;
  except
    Log('Could not verify or start the CPU temperature helper: ' + GetExceptionMessage);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ExitCode: Integer;
  LegacyPersonalDirectory, LegacyGlobal32Directory, LegacyGlobal64Directory: String;
begin
  Result := '';
  if not HasDesktopRuntime then
  begin
    Result := DesktopRuntimeRequired + #13#10 + DesktopRuntimeUrl;
    Exit;
  end;
  if CompareText(ExpandConstant('{app}'), ExpandConstant('{autopf}\MeterBar')) <> 0 then
  begin
    Result := 'Install MeterBar in the default folder for the selected installation scope.';
    Exit;
  end;

  LegacyPersonalDirectory := ExpandConstant('{userpf}\Kil0bit System Monitor');
  LegacyGlobal32Directory := ExpandConstant('{commonpf32}\Kil0bit System Monitor');
  LegacyGlobal64Directory := ExpandConstant('{commonpf64}\Kil0bit System Monitor');
  if IsAdminInstallMode then
  begin
    if FileExists(ExpandConstant('{userpf}\MeterBar\MeterBar.exe')) or
      FileExists(LegacyPersonalDirectory + '\Kil0bitSystemMonitor.exe') then
    begin
      Result := 'Uninstall your existing personal copy before installing for all users.';
      Exit;
    end;
    Result := RemoveLegacyInstall(HKLM32, '{#MonitorAppId}', LegacyGlobal32Directory);
    if (Result = '') and LegacyInstallAt(HKLM64, '{#MonitorAppId}', LegacyGlobal64Directory) then
      Result := RemoveLegacyInstall(HKLM64, '{#MonitorAppId}', LegacyGlobal64Directory);
  end
  else if FileExists(ExpandConstant('{commonpf64}\MeterBar\MeterBar.exe')) or
    FileExists(LegacyGlobal32Directory + '\Kil0bitSystemMonitor.exe') or
    FileExists(LegacyGlobal64Directory + '\Kil0bitSystemMonitor.exe') then
  begin
    Result := 'The all-users copy is already installed. Use that copy, or uninstall it before installing a personal copy.';
    Exit;
  end
  else if LegacyInstallAt(HKCU, '{#MonitorAppId}', LegacyPersonalDirectory) then
    Result := RemoveLegacyInstall(HKCU, '{#MonitorAppId}', LegacyPersonalDirectory);

  if Result <> '' then Exit;

  if IsPersonalSensorSetup and WizardIsTaskSelected('cpusensorhelper') then
  begin
    if not InstallPersonalCpuHelper(ExitCode) then
      SuppressibleMsgBox(Format('The CPU temperature helper was not installed (code %d). Setup will continue.', [ExitCode]),
        mbInformation, MB_OK, IDOK);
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

  SuppressibleMsgBox(Format('PawnIO setup failed (code %d). MeterBar will still install. CPU temperature may be unavailable until PawnIO is installed.', [ExitCode]), mbInformation, MB_OK, IDOK);
end;

procedure RegisterLaunchTasks;
var
  Arguments, StartupKey, StartupCommand, OutputLine: String;
  ExitCode, I: Integer;
  Output: TExecOutput;
  EnableAdminLaunch, TasksUpdated: Boolean;
begin
  if not IsAdminInstallMode then Exit;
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
      SuppressibleMsgBox('Setup could not remove existing administrator launch tasks. New shortcuts start the monitor normally. Review the MeterBar tasks in Windows Task Scheduler.', mbInformation, MB_OK, IDOK);
  end;

  StartupKey := 'Software\Microsoft\Windows\CurrentVersion\Run';
  if not RegValueExists(HKCU, StartupKey, 'MeterBar') then
    Exit;
  if LaunchTasksRegistered then
    StartupCommand := '"' + ExpandConstant('{sys}\schtasks.exe') + '" /Run /TN "MeterBar Startup"'
  else
    StartupCommand := '"' + ExpandConstant('{app}\MeterBar.exe') + '" --startup';
  RegWriteStringValue(HKCU, StartupKey, 'MeterBar', StartupCommand);
end;
