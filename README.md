# MeterBar — The System Monitor

<img src="icon.png" width="80" alt="MeterBar icon" />

MeterBar is a Windows 11 system monitor that shows live hardware readings in a small overlay. Snap it to the taskbar or position it elsewhere on your desktop. MeterBar is a fork of [Kil0bit System Monitor](https://github.com/kil0bit-kb/kil0bit-system-monitor).

[Download MeterBar](https://github.com/Cophla/MeterBar/releases/latest) · [User guide](GUIDE.md) · [Report an issue](https://github.com/Cophla/MeterBar/issues)

## What it monitors

- Network upload and download speeds for the selected adapter.
- CPU usage and the hottest available CPU core, with package temperature as a fallback.
- GPU usage and VRAM for the selected graphics adapter, plus the highest available temperature across all GPUs. Readings depend on hardware and driver support.
- RAM usage in GB or percent and low-memory warnings.
- Free space for each selected drive letter and activity for its physical disk.

Right-click the overlay to open Settings. You can choose readings and hardware, adjust the appearance, and change the refresh interval. Fresh installations default to five seconds. To mute release notifications, turn off **Notify me about new releases** under **Settings → About**.

## Requirements

| Requirement | Details |
| --- | --- |
| Windows | 64-bit Windows 11 on an x64 PC |
| Runtime | [Microsoft .NET 11 Desktop Runtime for Windows x64](https://dotnet.microsoft.com/download/dotnet/11.0). Setup checks for it before installing. |
| Administrator approval | Required for an all-users installation and for optional protected CPU temperature support. |
| CPU temperature | Compatible sensors and the bundled PawnIO driver. Setup can install the optional reader for either installation scope. |

## Install or upgrade

1. Download **MeterBar-v5.0.0-Setup.exe** from [Releases](https://github.com/Cophla/MeterBar/releases/tag/v5.0.0).
2. Run Setup and choose **Install for me only** to install under your Windows profile or **Install for all users** to install under Program Files.
3. Keep the same scope when upgrading. To change scopes, uninstall the existing copy first and choose whether to keep its settings.

For CPU temperature, open **Settings → Monitoring**. If access is needed, select **Enable CPU temperature access** and approve the administrator prompt. Supported sensors will show a reading in the overlay once **Hottest CPU Core** is enabled.

## Build from source

Install the x64 .NET 11 SDK and Inno Setup 6. From PowerShell:

```powershell
git clone https://github.com/Cophla/MeterBar.git
cd MeterBar

$version = '5.0.0'
.\Get-PawnIOSetup.ps1
dotnet publish MeterBar.csproj -c Release -r win-x64 --self-contained false `
  -p:PublishSingleFile=false -p:DebugType=none -p:DebugSymbols=false `
  "-p:Version=$version" -o meterbar-publish
if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }

$compiler = 'C:\Program Files (x86)\Inno Setup 6\ISCC.exe'
& $compiler .\cpu-sensor-helper.iss "/DAppVersion=$version"
if ($LASTEXITCODE -ne 0) { throw 'CPU sensor helper packaging failed.' }
& $compiler .\installer.iss "/DAppVersion=$version"
if ($LASTEXITCODE -ne 0) { throw 'MeterBar packaging failed.' }
```

Setup is written to `Output/MeterBar-v5.0.0-Setup.exe`.

## Licenses

MeterBar is distributed under the [MIT License](LICENSE). CPU sensor readings use [Libre Hardware Monitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/tree/v0.9.6) under [MPL 2.0](https://www.mozilla.org/MPL/2.0/). The bundled [PawnIO installer](https://github.com/namazso/PawnIO.Setup/releases/tag/2.2.0) installs the [PawnIO driver](https://github.com/namazso/PawnIO), which is distributed under the GNU GPL with its linking exception.
