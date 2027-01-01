[Setup]
AppId=Kil0bit-SharedCpuSensor
AppName=MeterBar CPU Sensor Helper
AppVersion={#AppVersion}
DefaultDirName={commonpf64}\MeterBar CPU Sensor Helper
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
DisableDirPage=yes
UsePreviousAppDir=no
DisableProgramGroupPage=yes
OutputBaseFilename=MeterBarCpuSensorHelper-Setup
SetupIconFile=icon.ico
UninstallDisplayIcon={app}\MeterBar.exe
Compression=lzma2

[Files]
Source: "meterbar-publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "PawnIO_setup.exe"; Flags: dontcopy

[Code]
#include "InstallerUpgrade.issinc"
#include "DesktopRuntime.issinc"

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ExitCode: Integer;
begin
  Result := '';
  if not HasDesktopRuntime then
  begin
    Result := DesktopRuntimeRequired + #13#10 + DesktopRuntimeUrl;
    Exit;
  end;
  if CompareText(ExpandConstant('{app}'), ExpandConstant('{commonpf64}\MeterBar CPU Sensor Helper')) <> 0 then
  begin
    Result := 'The CPU sensor helper must be installed in Program Files.';
    Exit;
  end;
  Result := RemoveLegacyInstall(HKLM32, 'Kil0bit-SharedCpuSensor',
    ExpandConstant('{commonpf32}\Kil0bit CPU Sensor Helper'));
  if (Result = '') and LegacyInstallAt(HKLM64, 'Kil0bit-SharedCpuSensor',
    ExpandConstant('{commonpf64}\Kil0bit CPU Sensor Helper')) then
    Result := RemoveLegacyInstall(HKLM64, 'Kil0bit-SharedCpuSensor',
      ExpandConstant('{commonpf64}\Kil0bit CPU Sensor Helper'));
  if Result <> '' then Exit;
  if RegKeyExists(HKLM, 'SYSTEM\CurrentControlSet\Services\PawnIO') then Exit;
  ExtractTemporaryFile('PawnIO_setup.exe');
  if not Exec(ExpandConstant('{tmp}\PawnIO_setup.exe'), '-install -silent', '', SW_HIDE,
    ewWaitUntilTerminated, ExitCode) or (ExitCode <> 0) then
  begin
    NeedsRestart := ExitCode = 3010;
    Result := Format('PawnIO setup returned code %d. Finish installing PawnIO before retrying.', [ExitCode]);
  end;
end;
