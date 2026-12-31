# kil0bit System Monitor v4

<div align="center">

<img src="icon.png" width="100" height="100" alt="kil0bit System Monitor" />

**The high-precision, low-latency system monitor for Windows 11.**  
Built with C#, WPF, and raw Win32 power  

[Releases](https://github.com/Cophla/kil0bit-system-monitor/releases) | [User Guide](GUIDE.md) | [Report Bug](https://github.com/kil0bit-kb/kil0bit-system-monitor/issues)

[![GitHub release](https://img.shields.io/github/v/release/kil0bit-kb/kil0bit-system-monitor?style=flat-square)](https://github.com/Cophla/kil0bit-system-monitor/releases)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg?style=flat-square)](LICENSE)
[![.NET 11](https://img.shields.io/badge/.NET-11.0-blueviolet?style=flat-square)](https://dotnet.microsoft.com/en-us/download/dotnet/11.0)

</div>

---

## ✨ Why kil0bit System Monitor?

Kil0bit System Monitor is a modern successor to legacy taskbar monitors. It’s designed specifically for **Windows 11 power users** who need accurate, real-time metrics without the bloat of Electron or the overhead of high-level monitoring tools.

### 📊 Core Features
- **🚀 Ultra-Lightweight** — Dropped WinUI 3 for a lean WPF + Win32 engine. Tiny binary, zero bloat.
- **⚡ Ultra-Low Overhead** — Uses low-level Win32 APIs and GDI+ for near-zero CPU usage.
- **🖥️ Taskbar Integration** — Sits directly inside your taskbar. Always visible, never in your way.
- **📐 Flexible Layout** — Enable "Snap to Taskbar" for a native look, or disable it to **free-float** the overlay anywhere on your desktop.
- **🏠 High-Performance Dashboard** — A modern, snappy control center built for speed.
- **🎨 Pixel-Perfect Design** — Glassmorphism, Mica effects, and fully customizable themes.
- **🛡️ High-DPI Ready** — Precision rendering that looks sharp on 4K, Ultrawides, and multi-monitor setups.
- **⚙️ Power-User Settings** — Customize sensors (CPU, GPU, Network, Disk), colors, and smart startup behavior.

---

## ✨ v4
- **🪶 Lightweight installer**: The setup executable is about 2.9 MiB and uses the separately installed .NET 11 Desktop Runtime.
- **🚀 Multi-Disk Monitoring**: Track activity across all your drives simultaneously with a dynamic 3x3 layout.
- **📐 Smart Alignment**: Pixel-perfect layout stability across Icon, Text, and Compact modes.
- **🛡️ Admin-Less Telemetry**: Access hardware telemetry without UAC elevation or system crashes.
- **🖥️ Taskbar Stability**: Hybrid Owned-Appbar integration for rock-solid visibility during system interactions.
- **🏠 Refined Dashboard**: Modern, high-contrast Welcome screen with glassmorphism effects.

## 📸 Screenshots

### 🛠️ Professional Dashboard
![Settings Dashboard](Assets/preview/dashboard.png)

### 📊 Multi-Disk Monitoring & Settings
![Monitoring Config](Assets/preview/monitoring.png)

### 📈 Refined Overlay Modes

<div align="center">
  <p><b>Detailed Mode (Maximum Telemetry)</b></p>
  <img src="Assets/preview/detailed.png" width="500" alt="Detailed Style" />
  <p><b>Compact Mode (Clean & Minimal)</b></p>
  <img src="Assets/preview/compact.png" width="500" alt="Compact Style" />
</div>

---

### 1. Install the .NET Desktop Runtime

Install the [.NET 11 Desktop Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/11.0) for your system.

### 2. Download the Installer
Head over to the [**Releases**](https://github.com/Cophla/kil0bit-system-monitor/releases) page and download:
- **`Kil0bitSystemMonitor-v4.0.3-Setup.exe`**

### 3. Run & Enjoy
Approve the Windows prompt to install the monitor in Program Files. The monitor starts with standard privileges by default. If CPU temperature needs elevated access, select **Enable administrator launch** during setup from the administrator account that will use the monitor. The installed shortcuts and **Launch on Startup** use that option. On upgrade, leaving it unchecked removes the previous elevated launch tasks.

---

## 🔨 Build from Source

### Prerequisites
- **.NET 11 SDK**.
- **Inno Setup 6** to build the installer.
- **Windows 11** (recommended) or Windows 10 (Build 19041+).

### Steps
```powershell
# Clone the repository
git clone https://github.com/kil0bit-kb/kil0bit-system-monitor.git
cd kil0bit-system-monitor

# Build the project
dotnet build -c Release
```
The resulting executable will be in `bin/Release/net11.0-windows7.0/`.

### Build the installer

Run this from the repository root in PowerShell.

```powershell
$version = '4.0.3'
.\Get-PawnIOSetup.ps1
dotnet publish .\Kil0bitSystemMonitor.csproj -c Release --self-contained false `
  -p:PublishSingleFile=false -p:DebugType=none -p:DebugSymbols=false `
  "-p:Version=$version" -o release-output
if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }
& 'C:\Program Files (x86)\Inno Setup 6\ISCC.exe' .\installer.iss "/DAppVersion=$version"
```

The installer is written to `Output/Kil0bitSystemMonitor-v4.0.3-Setup.exe`.

---

## 🧰 The Tech Stack

| Layer | Technology |
|---|---|
| **Language** | C# |
| **Framework** | WPF + ModernWPF |
| **Runtime** | .NET 11 Desktop Runtime |
| **Graphics** | Win32 GDI+ (BitBlt, AlphaBlend) |
| **Persistence** | JSON (`ConfigService`) |

---

## ❤️ Credits & Support

| Platform | Link |
|---|---|
| 📺 YouTube | [@kilObit](https://www.youtube.com/@kilObit) |
| ✍️ Blog | [kil0bit.blogspot.com](https://kil0bit.blogspot.com/) |
| ❤️ Support the Dev | [Patreon](https://www.patreon.com/cw/KB_kilObit) |

CPU core temperature readings use [Libre Hardware Monitor 0.9.6](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/tree/v0.9.6), licensed under the [Mozilla Public License 2.0](https://www.mozilla.org/MPL/2.0/).

Setup includes the official [PawnIO 2.2.0 installer](https://github.com/namazso/PawnIO.Setup/releases/tag/2.2.0) for CPU temperature monitoring on 64-bit Windows. When setup detects a missing or older version, select **Install the PawnIO driver for CPU temperature monitoring** if you want it. A compatible installed driver remains available. If **Hottest CPU Core** shows **N/A**, check that PawnIO is installed, restart if setup requested it, and try running the monitor as administrator. **TMP** in the CPU section shows the hottest available core or falls back to the CPU package temperature.

The PawnIO driver is distributed under the [GNU GPL and its linking exception](https://github.com/namazso/PawnIO#readme). [PawnIO driver source code](https://github.com/namazso/PawnIO)

Built with ❤️ by **KB - kil0bit**.
