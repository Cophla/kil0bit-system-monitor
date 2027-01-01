using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Net.NetworkInformation;
using System.Timers;
using System.Management;
using MeterBar.Models;
using LibreHardwareMonitor.Hardware;

namespace MeterBar.Services
{
    public class TelemetryService : IDisposable
    {
        private const double BytesPerWindowsGb = 1_073_741_824;
        private const double LowVramUsageFraction = 0.90;
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, ulong> _gpuVramCapacities =
            new(StringComparer.OrdinalIgnoreCase);
        private readonly PerformanceCounter _cpuCounter;
        private readonly object _cpuSensorLock = new();
        private Computer? _cpuSensors;
        private bool _cpuSensorsUnavailable;
        private bool _cpuSensorsDisposed;
        private class DiskCounterSet : IDisposable {
            public string[] DriveLetters { get; init; } = Array.Empty<string>();
            public PerformanceCounter? Usage { get; init; }
            public void Dispose() => Usage?.Dispose();
        }
        private System.Collections.Generic.Dictionary<string, DiskCounterSet> _diskCounters = new();
        private System.Collections.Generic.Dictionary<string, PerformanceCounter> _gpuCounters = new();
        private string? _selectedGpuLuid; // Lowercase luid e.g. "0x00000000_0x0000e3aa"
        private DxgiAdapters.Adapter? _selectedGpu;
        private System.Collections.Generic.List<DxgiAdapters.Adapter> _gpuAdapters = new();
        private readonly System.Collections.Generic.Dictionary<DxgiAdapters.Adapter, AmdAdlService> _amdGpuServices = new();
        private int _nvidiaGlobalIndex = -1;
        private bool _isNvidiaSelected = false;
        private Process? _smiProcess;
        private sealed record NvidiaSample(Process Process, float Usage, float Temperature, long Timestamp);
        private volatile NvidiaSample? _nvidiaSample;
        private long _lastSmiStart;
        private static readonly TimeSpan SmiRecoveryInterval = TimeSpan.FromSeconds(8);
        private System.Timers.Timer? _timer;
        private AmdAdlService? _adlService;
        
        private long _lastNetUp;
        private long _lastNetDown;
        private DateTime _lastNetTime;
        private string? _lastNetworkAdapter;
        private System.Collections.Generic.List<System.IO.DriveInfo> _cachedDrives = new();
        private DateTime _lastDriveRefresh = DateTime.MinValue;
        private System.Net.NetworkInformation.NetworkInterface[]? _cachedNetworkInterfaces;
        private DateTime _lastNetworkRefresh = DateTime.MinValue;
        private DateTime _lastGpuCounterRefresh = DateTime.MinValue;

        public event Action<SystemMetrics>? MetricsUpdated;

        public static System.Collections.Generic.List<string> GetAvailableDisks()
        {
            var disks = new System.Collections.Generic.List<string>();
            try
            {
                var category = new PerformanceCounterCategory("PhysicalDisk");
                var instances = category.GetInstanceNames();
                foreach (var inst in instances)
                {
                    if (inst != "_Total") disks.Add(inst);
                }
            }
            catch { }
            return disks.OrderBy(d => d).ToList();
        }

        internal static string[] GetDiskDriveLetters(string disk) =>
            disk.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Where(part => part.Length == 2 && part[1] == ':' && char.IsAsciiLetter(part[0]))
                .Select(part => part.ToUpperInvariant())
                .Distinct()
                .ToArray();
        public static System.Collections.Generic.List<string> GetAvailableGpus()
        {
            var adapters = DxgiAdapters.Enumerate();
            if (adapters.Count > 0)
                return adapters.Select(adapter => adapter.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

            var gpus = new System.Collections.Generic.List<string>();
            try
            {
                using (var searcher = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController"))
                using (var results = searcher.Get())
                {
                    foreach (ManagementObject obj in results)
                    {
                        try 
                        {
                            string name = obj["Name"]?.ToString() ?? "Unknown GPU";
                            if (!gpus.Contains(name)) gpus.Add(name);
                        }
                        finally { obj.Dispose(); }
                    }
                }
            }
            catch { }
            return gpus;
        }
        public static System.Collections.Generic.List<string> GetAvailableNetworkAdapters()
        {
            var adapters = new System.Collections.Generic.List<string>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (IsSelectableAdapter(ni))
                    {
                        adapters.Add(ni.Name);
                    }
                }
            }
            catch { }
            return adapters.OrderBy(a => a).ToList();
        }

        private static bool IsSelectableAdapter(NetworkInterface ni)
        {
            if (ni.OperationalStatus != OperationalStatus.Up) return false;
            if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) return false;
            if (ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) return false;

            string name = ni.Name.ToLowerInvariant();
            string desc = ni.Description.ToLowerInvariant();

            // Exclude ONLY redundant system filters and pseudo-layers.
            string[] systemExcludes = { 
                "filter", "packet scheduler", "wfp", "qos", "native mac layer", "microsoft loopback" 
            };

            if (systemExcludes.Any(e => name.Contains(e) || desc.Contains(e))) return false;

            // Microsoft Wi-Fi Direct and other transient internal virtual connections 
            // almost always have an asterisk in the name. We hide these to reduce clutter.
            if (name.Contains("*")) return false;

            // We keep user-visible virtual adapters like VMware, VirtualBox, and VPNs.
            return ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet || 
                   ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ||
                   ni.NetworkInterfaceType == NetworkInterfaceType.GigabitEthernet;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private class MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
            public MEMORYSTATUSEX()
            {
                this.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX lpBuffer);

        private readonly ConfigService _config;
        private readonly object _samplingLock = new();
        private int _gpuRefreshPending;
        private int _diskRefreshPending;
        private int _disposeRequested;
        private bool IsDisposing => System.Threading.Volatile.Read(ref _disposeRequested) != 0;

        public TelemetryService(ConfigService config)
        {
            _config = config;
            _cpuCounter = new PerformanceCounter("Processor", "% Processor Time", "_Total");
            
            _config.Config.PropertyChanged += Config_PropertyChanged;
            
            // Perform heavy initialization in background to keep UI thread free
            _gpuRefreshPending = 1;
            _diskRefreshPending = 1;
            _ = System.Threading.Tasks.Task.Run(() =>
            {
                lock (_samplingLock)
                {
                    if (IsDisposing) return;
                    _timer = new System.Timers.Timer(_config.Config.UpdateInterval) { AutoReset = false };
                    _timer.Elapsed += (s, e) => SampleMetrics();
                    SampleMetrics();
                }
            });
        }

        private void SampleMetrics()
        {
            lock (_samplingLock)
            {
                if (IsDisposing) return;
                try
                {
                    if (System.Threading.Interlocked.Exchange(ref _gpuRefreshPending, 0) != 0) InitializeGpu();
                    if (System.Threading.Interlocked.Exchange(ref _diskRefreshPending, 0) != 0) InitializeDisk();
                    UpdateMetrics();
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Telemetry sampling failed: {ex.Message}");
                }
                finally
                {
                    if (!IsDisposing && _timer != null)
                    {
                        _timer.Interval = _config.Config.UpdateInterval;
                        _timer.Start();
                    }
                }
            }
        }

        private void InitializeGpu()
        {
            try 
            {
                string selectedName = _config.Config.GpuAdapter;
                var adapters = _gpuAdapters = DxgiAdapters.Enumerate();
                _selectedGpu = null;
                _selectedGpuLuid = null;
                _nvidiaGlobalIndex = -1;
                _isNvidiaSelected = false;
                _lastGpuTempTime = DateTime.MinValue;

                foreach (var counter in _gpuCounters.Values) counter.Dispose();
                _gpuCounters.Clear();
                DisposeAmdGpuServices();
                StopSmiReader();

                System.Collections.Generic.List<(int Index, string Name)>? nvidia = null;
                if (selectedName == "Default")
                {
                    // DXGI lists the adapter driving the primary desktop display first.
                    _selectedGpu = adapters.FirstOrDefault();
                }
                else if (selectedName == "All")
                {
                    nvidia = GetNvidiaGpus();
                    var preferredNvidia = nvidia.FirstOrDefault(gpu => gpu.Index == _config.Config.GpuIndex);
                    if (preferredNvidia.Name != null)
                        _selectedGpu = adapters.FirstOrDefault(adapter =>
                            string.Equals(adapter.Name, preferredNvidia.Name, StringComparison.OrdinalIgnoreCase));
                    _selectedGpu ??= adapters.FirstOrDefault(adapter => adapter.VendorId == DxgiAdapters.NvidiaVendorId)
                        ?? adapters.FirstOrDefault();
                }
                else
                {
                    var matches = adapters.Where(adapter =>
                        string.Equals(adapter.Name, selectedName, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
                    if (matches.Length == 1) _selectedGpu = matches[0];
                }

                if (_selectedGpu is { } gpu)
                {
                    if (selectedName != "All") _selectedGpuLuid = gpu.CounterLuid;
                    _isNvidiaSelected = gpu.VendorId == DxgiAdapters.NvidiaVendorId;
                    if (_isNvidiaSelected)
                    {
                        var matchingNvidia = (nvidia ?? GetNvidiaGpus()).Where(device =>
                            string.Equals(device.Name, gpu.Name, StringComparison.OrdinalIgnoreCase)).ToArray();
                        if (matchingNvidia.Length == 1) _nvidiaGlobalIndex = matchingNvidia[0].Index;
                    }
                    else if (gpu.VendorId == DxgiAdapters.AmdVendorId)
                    {
                        _adlService = GetAmdGpuService(gpu);
                    }
                }

                if (_config.Config.ShowGpu) UpdateGpuCounters();
                StartSmiReader();
            }
            catch { }
        }

        private void InitializeDisk()
        {
            try
            {
                foreach (var set in _diskCounters.Values) set.Dispose();
                _diskCounters.Clear();
                if (!_config.Config.ShowDisk && !_config.Config.ShowDiskSpeed) return;

                string selected = _config.Config.SelectedDisks ?? "Default";
                if (selected == "None") return;
                var selectedKeys = selected.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                var diskNames = GetAvailableDisks();
                if (selected == "Default") diskNames = diskNames.Take(1).ToList();

                foreach (var disk in diskNames)
                {
                    var letters = GetDiskDriveLetters(disk);
                    bool selectWholeDisk = selected is "All" or "Default" || selectedKeys.Contains(disk, StringComparer.OrdinalIgnoreCase);
                    var selectedLetters = selectWholeDisk ? letters :
                        letters.Where(letter => selectedKeys.Contains(letter, StringComparer.OrdinalIgnoreCase)).ToArray();
                    if (!selectWholeDisk && selectedLetters.Length == 0) continue;

                    try {
                        var set = new DiskCounterSet {
                            DriveLetters = selectedLetters,
                            Usage = _config.Config.ShowDiskSpeed
                                ? new PerformanceCounter("PhysicalDisk", "% Disk Time", disk)
                                : null
                        };
                        _diskCounters[disk] = set;
                    } catch { }
                }
            }
            catch { }
        }



        private void UpdateGpuCounters()
        {
            if (_selectedGpuLuid == null && _config.Config.GpuAdapter is not ("Default" or "All")) return;
            try
            {
                bool isEmpty = _gpuCounters.Count == 0;
                bool throttleExpired = (DateTime.Now - _lastGpuCounterRefresh).TotalSeconds >= 30;
                // Throttle enumeration to once every 30 seconds to save CPU
                if (!throttleExpired && !isEmpty) return;
                _lastGpuCounterRefresh = DateTime.Now;

                var category = new PerformanceCounterCategory("GPU Engine");
                var instances = category.GetInstanceNames();
                var targetInstances = instances.Where(name => 
                {
                    if (!name.Contains("engtype_3D")) return false;
                    if (_selectedGpuLuid != null) return name.ToLowerInvariant().Contains(_selectedGpuLuid);
                    return true;
                }).ToList();

                // Add new instances
                foreach (var inst in targetInstances)
                {
                    if (!_gpuCounters.ContainsKey(inst))
                    {
                        try { _gpuCounters[inst] = new PerformanceCounter("GPU Engine", "Utilization Percentage", inst); }
                        catch { }
                    }
                }

                // Always clean up stale instances — not just when >100 — to prevent resource leak
                var toRemove = _gpuCounters.Keys.Where(k => !targetInstances.Contains(k)).ToList();
                foreach (var r in toRemove) { _gpuCounters[r].Dispose(); _gpuCounters.Remove(r); }
            }
            catch { }
        }

        private static string? FindNvidiaSmi()
        {
            string systemPath = System.IO.Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe");
            if (System.IO.File.Exists(systemPath)) return systemPath;

            string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            if (string.IsNullOrEmpty(programFiles)) return null;

            string driverPath = System.IO.Path.Combine(programFiles, "NVIDIA Corporation", "NVSMI", "nvidia-smi.exe");
            return System.IO.File.Exists(driverPath) ? driverPath : null;
        }

        private System.Collections.Generic.List<(int Index, string Name)> GetNvidiaGpus()
        {
            var list = new System.Collections.Generic.List<(int Index, string Name)>();
            string? smiPath = FindNvidiaSmi();
            if (smiPath == null) return list;

            try
            {
                using (var process = new Process())
                {
                    process.StartInfo.FileName = smiPath;
                    process.StartInfo.Arguments = "--query-gpu=index,name --format=csv,noheader";
                    process.StartInfo.UseShellExecute = false;
                    process.StartInfo.RedirectStandardOutput = true;
                    process.StartInfo.CreateNoWindow = true;
                    string output = ReadNvidiaOutput(process);
                    foreach (var line in output.Split('\n'))
                    {
                        var fields = line.Split(',', 2, StringSplitOptions.TrimEntries);
                        if (fields.Length == 2 && int.TryParse(fields[0], out int index))
                            list.Add((index, fields[1]));
                    }
                }
            }
            catch { }
            return list;
        }

        private static string ReadNvidiaOutput(Process process)
        {
            process.Start();
            using var timeout = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(1));
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            try
            {
                process.WaitForExitAsync(timeout.Token).GetAwaiter().GetResult();
                return output.GetAwaiter().GetResult();
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested)
            {
                try { process.Kill(); }
                catch (InvalidOperationException) { }
                return "";
            }
        }

        private (long up, long down) GetNetworkStats(string filter)
        {
            long up = 0, down = 0;

            // Cache network interfaces for 30 seconds to avoid high CPU usage from enumeration
            if (_cachedNetworkInterfaces == null || (DateTime.Now - _lastNetworkRefresh).TotalSeconds > 30)
            {
                try 
                { 
                    _cachedNetworkInterfaces = NetworkInterface.GetAllNetworkInterfaces(); 
                    _lastNetworkRefresh = DateTime.Now;
                }
                catch { return (0, 0); }
            }

            foreach (var ni in _cachedNetworkInterfaces)
            {
                if (IsSelectableAdapter(ni))
                {
                    bool match = filter == "All" || filter == "Default" || filter == ni.Name;
                    if (!match && filter == "Wi-Fi" && ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211) match = true;
                    if (!match && filter == "Ethernet" && (ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet || ni.NetworkInterfaceType == NetworkInterfaceType.GigabitEthernet)) match = true;

                    if (match)
                    {
                        var iStats = ni.GetIPStatistics();
                        up += iStats.BytesSent;
                        down += iStats.BytesReceived;
                    }
                }
            }
            return (up, down);
        }

        private void UpdateMetrics()
        {
            var metrics = new SystemMetrics();

            // CPU
            metrics.CpuUsage = _cpuCounter.NextValue();
            (metrics.CpuCoreTemperature, metrics.CpuPackageTemperature) = ReadCpuTemperatures();
            if (_config.Config.ShowCpuCoreTemperature && metrics.CpuCoreTemperature == null)
            {
                var (core, package) = App.CpuSensorHelper.Read();
                metrics.CpuCoreTemperature = core;
                metrics.CpuPackageTemperature ??= package;
            }

            // RAM
            var memStatus = new MEMORYSTATUSEX();
            if (GlobalMemoryStatusEx(memStatus) && memStatus.ullTotalPhys > 0)
            {
                ulong used = memStatus.ullTotalPhys - Math.Min(memStatus.ullAvailPhys, memStatus.ullTotalPhys);
                metrics.RamPercent = (float)used / memStatus.ullTotalPhys * 100f;
                metrics.RamUsedGb = used / BytesPerWindowsGb;
                metrics.RamTotalGb = memStatus.ullTotalPhys / BytesPerWindowsGb;
            }

            // GPU
            if (_isNvidiaSelected && (_config.Config.ShowGpu || _config.Config.ShowTemp))
            {
                if (_nvidiaGlobalIndex >= 0 && GetFreshNvidiaSample() == null &&
                    Stopwatch.GetElapsedTime(_lastSmiStart) >= SmiRecoveryInterval)
                    StartSmiReader();
            }

            if (_config.Config.ShowGpu) metrics.GpuUsage = ReadGpuUsage();
            if (_config.Config.ShowGpuMemory)
                (metrics.GpuMemoryUsedGb, metrics.GpuVramLow) = ReadGpuMemoryUsage();

            UpdateNetworkMetrics(metrics);

            ReadDiskMetrics(metrics);
            if (_config.Config.ShowTemp) metrics.GpuTemperature = GetGpuTemperature();

            if (!IsDisposing) MetricsUpdated?.Invoke(metrics);
        }

        private float ReadGpuUsage()
        {
            float gpuUsage = _isNvidiaSelected ? GetFreshNvidiaSample()?.Usage ?? -1 : -1;
            if (gpuUsage < 0 && !_isNvidiaSelected && _adlService?.IsAvailable == true)
            {
                gpuUsage = _adlService.GetGpuUsage();
            }

            if (gpuUsage < 0 || !float.IsFinite(gpuUsage))
            {
                gpuUsage = 0;
                UpdateGpuCounters();
                var deadCounters = new System.Collections.Generic.List<string>();
                foreach (var kvp in _gpuCounters)
                {
                    try { gpuUsage += kvp.Value.NextValue(); }
                    catch { deadCounters.Add(kvp.Key); }
                }
                foreach (var k in deadCounters) { _gpuCounters[k].Dispose(); _gpuCounters.Remove(k); }
            }
            return Math.Clamp(gpuUsage, 0, 100);
        }

        private void ReadDiskMetrics(SystemMetrics metrics)
        {
            float maxActivity = 0;
            long totalSpaceSize = 0, totalFreeSpace = 0;

            foreach (var entry in _diskCounters)
            {
                var disk = new DiskMetric { Name = entry.Key, ActivityPercent = float.NaN };
                try
                {
                    float activity = entry.Value.Usage?.NextValue() ?? float.NaN;
                    disk.ActivityPercent = Math.Min(100f, activity);
                    if (float.IsFinite(activity)) maxActivity = Math.Max(maxActivity, activity);
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
                {
                    Debug.WriteLine($"Disk activity unavailable for {entry.Key}: {ex.Message}");
                }

                foreach (string mount in _config.Config.ShowDisk ? entry.Value.DriveLetters : Array.Empty<string>())
                {
                    float? freePercent = null;
                    try
                    {
                        var drive = new System.IO.DriveInfo(mount);
                        if (drive.IsReady)
                        {
                            long size = drive.TotalSize;
                            if (size > 0)
                            {
                                long free = drive.TotalFreeSpace;
                                freePercent = (float)(100.0 * free / size);
                                totalSpaceSize += size;
                                totalFreeSpace += free;
                            }
                        }
                    }
                    catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
                    {
                        Debug.WriteLine($"Free space unavailable for {mount}: {ex.Message}");
                    }

                    disk.Volumes.Add((mount.ToUpperInvariant(), freePercent));
                }

                metrics.Disks.Add(disk);
            }

            metrics.DiskPercent = totalSpaceSize > 0 ? (1.0f - (float)totalFreeSpace / totalSpaceSize) * 100f : 0;
            metrics.DiskUsage = Math.Min(100f, maxActivity);

        }



        private void UpdateNetworkMetrics(SystemMetrics metrics)
        {
            var now = DateTime.Now;
            string networkAdapter = _config.Config.NetworkAdapter ?? "Default";
            var netStats = GetNetworkStats(networkAdapter);
            double seconds = (now - _lastNetTime).TotalSeconds;
            if (seconds > 0 && string.Equals(networkAdapter, _lastNetworkAdapter, StringComparison.OrdinalIgnoreCase))
            {
                // Clamp to 0 — counter resets (adapter reconnect, 30s cache refresh) produce
                // negative deltas that must not be displayed as negative speeds.
                metrics.NetUpKbps   = Math.Max(0f, (float)((netStats.up   - _lastNetUp)   / 1024.0 / seconds));
                metrics.NetDownKbps = Math.Max(0f, (float)((netStats.down - _lastNetDown) / 1024.0 / seconds));
                metrics.NetUpText = FormatNet(metrics.NetUpKbps);
                metrics.NetDownText = FormatNet(metrics.NetDownKbps);
            }

            _lastNetUp = netStats.up;
            _lastNetDown = netStats.down;
            _lastNetTime = now;
            _lastNetworkAdapter = networkAdapter;
        }

        private void Config_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(_config.Config.GpuAdapter) or nameof(_config.Config.GpuIndex)
                or nameof(_config.Config.ShowGpu) or nameof(_config.Config.ShowTemp))
                System.Threading.Interlocked.Exchange(ref _gpuRefreshPending, 1);
            if (e.PropertyName is nameof(_config.Config.SelectedDisks) or nameof(_config.Config.ShowDisk)
                or nameof(_config.Config.ShowDiskSpeed))
                System.Threading.Interlocked.Exchange(ref _diskRefreshPending, 1);
        }

        internal void RefreshDefaultGpu()
        {
            if (_config.Config.GpuAdapter == "Default")
                System.Threading.Interlocked.Exchange(ref _gpuRefreshPending, 1);
        }

        private void StartSmiReader()
        {
            StopSmiReader();
            if (!_isNvidiaSelected || _nvidiaGlobalIndex < 0 || IsDisposing ||
                (!_config.Config.ShowGpu && !_config.Config.ShowTemp)) return;
            _lastSmiStart = Stopwatch.GetTimestamp();

            try
            {
                string? smiPath = FindNvidiaSmi();
                if (smiPath == null) return;

                int index = _nvidiaGlobalIndex;

                var process = new Process();
                process.StartInfo.FileName = smiPath;
                string idArg = $" --id={index}";
                
                // Use -l 1 to loop every second and keep the process alive
                process.StartInfo.Arguments = $"--query-gpu=utilization.gpu,temperature.gpu --format=csv,noheader,nounits{idArg} -l 1";
                process.StartInfo.UseShellExecute = false;
                process.StartInfo.RedirectStandardOutput = true;
                process.StartInfo.CreateNoWindow = true;

                process.OutputDataReceived += (sender, args) =>
                {
                    if (!string.IsNullOrWhiteSpace(args.Data))
                    {
                        var parts = args.Data.Split(',');
                        var culture = System.Globalization.CultureInfo.InvariantCulture;
                        const System.Globalization.NumberStyles styles = System.Globalization.NumberStyles.Float;
                        float usage = parts.Length > 0 && float.TryParse(parts[0], styles, culture, out float u) && float.IsFinite(u) ? u : -1;
                        float temperature = parts.Length > 1 && float.TryParse(parts[1], styles, culture, out float t) && float.IsFinite(t) ? t : -1;
                        if ((usage >= 0 || temperature > 0) && ReferenceEquals(process, _smiProcess))
                            _nvidiaSample = new NvidiaSample(process, usage, temperature, Stopwatch.GetTimestamp());
                    }
                };

                try { process.Start(); }
                catch { process.Dispose(); throw; }
                System.Threading.Interlocked.Exchange(ref _smiProcess, process);
                if (IsDisposing) StopSmiReader();
                else process.BeginOutputReadLine();
            }
            catch { StopSmiReader(); }
        }

        private void StopSmiReader()
        {
            Process? process = System.Threading.Interlocked.Exchange(ref _smiProcess, null);
            _nvidiaSample = null;
            try
            {
                if (process != null && !process.HasExited) process.Kill();
            }
            catch { }
            finally { process?.Dispose(); }
        }

        private NvidiaSample? GetFreshNvidiaSample()
        {
            var sample = _nvidiaSample;
            return sample != null && ReferenceEquals(sample.Process, _smiProcess) &&
                Stopwatch.GetElapsedTime(sample.Timestamp) < SmiRecoveryInterval ? sample : null;
        }

        private string FormatNet(float kbps)
        {
            if (kbps >= 1024 * 1024)    // ≥ 1 GB/s
                return $"{(kbps / 1024f / 1024f):F1} GB/s";
            if (kbps >= 1024f)           // ≥ 1 MB/s
            {
                float mbps = kbps / 1024f;
                if (mbps >= 100f) return $"{mbps:F0} MB/s"; // 125 MB/s
                return $"{mbps:F1} MB/s";                   // 99.9 MB/s
            }
            if (kbps >= 100f) return $"{kbps:F0} KB/s";     // 125 KB/s
            return $"{kbps:F1} KB/s";                       // 99.9 KB/s
        }



        private float _lastGpuTemp = -1;
        private DateTime _lastGpuTempTime = DateTime.MinValue;

        private (double? UsedGb, bool VramLow) ReadGpuMemoryUsage()
        {
            string? adapter = _selectedGpuLuid;
            if (adapter == null && _config.Config.GpuAdapter is not ("Default" or "All")) return default;

            try
            {
                var counters = new PerformanceCounterCategory("GPU Adapter Memory").ReadCategory();
                var dedicated = counters["Dedicated Usage"];
                var shared = counters["Shared Usage"];
                if (dedicated == null || shared == null) return default;

                double? bytes = null;
                bool vramLow = false;
                foreach (InstanceData instance in dedicated.Values)
                {
                    if (adapter != null && !instance.InstanceName.StartsWith($"luid_{adapter}_", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var sharedInstance = shared[instance.InstanceName];
                    if (sharedInstance == null || instance.RawValue < 0 || sharedInstance.RawValue < 0) continue;

                    bytes = (bytes ?? 0) + (double)instance.RawValue + sharedInstance.RawValue;
                    if (!vramLow && instance.RawValue > 0)
                    {
                        ulong capacity = _gpuVramCapacities.GetOrAdd(instance.InstanceName, ReadDedicatedVramCapacity);
                        vramLow = capacity > 0 && instance.RawValue >= capacity * LowVramUsageFraction;
                    }
                }

                return (bytes / BytesPerWindowsGb, vramLow);
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
            {
                return default;
            }
        }

        private static ulong ReadDedicatedVramCapacity(string instanceName)
        {
            // GPU memory counter instances encode the high LUID part first.
            string[] parts = instanceName.Split('_');
            if (parts.Length != 5 || !parts[0].Equals("luid", StringComparison.OrdinalIgnoreCase) ||
                !parts[1].StartsWith("0x", StringComparison.OrdinalIgnoreCase) ||
                !parts[2].StartsWith("0x", StringComparison.OrdinalIgnoreCase) ||
                parts[3] != "phys" || parts[4] != "0") return 0;

            const System.Globalization.NumberStyles hex = System.Globalization.NumberStyles.HexNumber;
            if (!int.TryParse(parts[1].AsSpan(2), hex, null, out int high) ||
                !uint.TryParse(parts[2].AsSpan(2), hex, null, out uint low)) return 0;

            var adapter = new D3DKMT_OPENADAPTERFROMLUID { AdapterLuid = new LUID { HighPart = high, LowPart = low } };
            if (D3DKMTOpenAdapterFromLuid(ref adapter) != 0) return 0;

            IntPtr buffer = IntPtr.Zero;
            try
            {
                int size = Marshal.SizeOf<D3DKMT_SEGMENTSIZEINFO>();
                buffer = Marshal.AllocHGlobal(size);
                var query = new D3DKMT_QUERYADAPTERINFO
                {
                    hAdapter = adapter.hAdapter,
                    Type = KMTQUERYADAPTERINFOTYPE.KMTQAITYPE_GETSEGMENTSIZE,
                    pPrivateDriverData = buffer,
                    PrivateDriverDataSize = (uint)size
                };

                return D3DKMTQueryAdapterInfo(ref query) == 0
                    ? Marshal.PtrToStructure<D3DKMT_SEGMENTSIZEINFO>(buffer).DedicatedVideoMemorySize
                    : 0;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
                var close = new D3DKMT_CLOSEADAPTER { hAdapter = adapter.hAdapter };
                D3DKMTCloseAdapter(ref close);
            }
        }

        private (float? Core, float? Package) ReadCpuTemperatures()
        {
            lock (_cpuSensorLock)
            {
                if (_cpuSensorsDisposed) return default;
                if (!_config.Config.ShowCpuCoreTemperature)
                {
                    CloseCpuSensors();
                    _cpuSensorsUnavailable = false;
                    return default;
                }

                if (_cpuSensorsUnavailable) return default;

                try
                {
                    if (_cpuSensors == null)
                    {
                        _cpuSensors = new Computer { IsCpuEnabled = true };
                        _cpuSensors.Open();
                    }

                    return CpuTemperatureReader.Read(_cpuSensors);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"CPU core temperatures unavailable: {ex.Message}");
                    _cpuSensorsUnavailable = true;
                    CloseCpuSensors();
                    return default;
                }
            }
        }

        private void CloseCpuSensors()
        {
            try
            {
                _cpuSensors?.Close();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Could not close CPU temperature sensors: {ex.Message}");
            }
            finally
            {
                _cpuSensors = null;
            }
        }

        private float GetGpuTemperature()
        {
            if ((DateTime.Now - _lastGpuTempTime).TotalSeconds < 2) return _lastGpuTemp;

            float hottest = -1;
            bool needsNvidiaFallback = false;
            var nvidiaSample = GetFreshNvidiaSample();
            foreach (var gpu in _gpuAdapters)
            {
                float temperature = gpu == _selectedGpu ? nvidiaSample?.Temperature ?? -1 : -1;
                if (!IsValidGpuTemperature(temperature))
                    temperature = ReadAdapterTemperature(gpu);
                if (!IsValidGpuTemperature(temperature) && gpu.VendorId == DxgiAdapters.AmdVendorId)
                    temperature = GetAmdGpuService(gpu).GetGpuTemperature();

                if (IsValidGpuTemperature(temperature))
                    hottest = Math.Max(hottest, temperature);
                else if (gpu.VendorId == DxgiAdapters.NvidiaVendorId)
                    needsNvidiaFallback = true;
            }

            if (needsNvidiaFallback)
                hottest = Math.Max(hottest, ReadHighestNvidiaTemperature());

            _lastGpuTemp = hottest;
            _lastGpuTempTime = DateTime.Now;
            return _lastGpuTemp;
        }

        private static bool IsValidGpuTemperature(float temperature) => float.IsFinite(temperature) && temperature > 0;

        private static float ReadHighestNvidiaTemperature()
        {
            float hottest = -1;
            if (FindNvidiaSmi() is not string smiPath) return hottest;

            try
            {
                using var process = new Process
                {
                    StartInfo = new ProcessStartInfo(smiPath, "--query-gpu=temperature.gpu --format=csv,noheader,nounits")
                    {
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        CreateNoWindow = true
                    }
                };
                foreach (string line in ReadNvidiaOutput(process).Split('\n'))
                {
                    if (float.TryParse(line, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out float temperature) &&
                        IsValidGpuTemperature(temperature))
                        hottest = Math.Max(hottest, temperature);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"NVIDIA temperature unavailable: {ex.Message}");
            }

            return hottest;
        }

        private AmdAdlService GetAmdGpuService(DxgiAdapters.Adapter gpu)
        {
            if (!_amdGpuServices.TryGetValue(gpu, out var service))
            {
                service = new AmdAdlService(gpu.Name);
                _amdGpuServices.Add(gpu, service);
            }
            return service;
        }

        private void DisposeAmdGpuServices()
        {
            foreach (var service in _amdGpuServices.Values) service.Dispose();
            _amdGpuServices.Clear();
            _adlService = null;
        }

        private static float ReadAdapterTemperature(DxgiAdapters.Adapter gpu)
        {
            var adapter = new D3DKMT_OPENADAPTERFROMLUID
            {
                AdapterLuid = new LUID { LowPart = gpu.LuidLow, HighPart = gpu.LuidHigh }
            };
            if (D3DKMTOpenAdapterFromLuid(ref adapter) != 0) return -1;

            IntPtr buffer = IntPtr.Zero;
            try
            {
                int size = Marshal.SizeOf<D3DKMT_ADAPTER_PERFDATA>();
                buffer = Marshal.AllocHGlobal(size);
                Marshal.StructureToPtr(new D3DKMT_ADAPTER_PERFDATA(), buffer, false);
                var query = new D3DKMT_QUERYADAPTERINFO
                {
                    hAdapter = adapter.hAdapter,
                    Type = KMTQUERYADAPTERINFOTYPE.KMTQAITYPE_ADAPTERPERFDATA,
                    pPrivateDriverData = buffer,
                    PrivateDriverDataSize = (uint)size
                };

                if (D3DKMTQueryAdapterInfo(ref query) != 0) return -1;
                uint temperature = Marshal.PtrToStructure<D3DKMT_ADAPTER_PERFDATA>(buffer).Temperature;
                return temperature == uint.MaxValue ? -1 : temperature / 10f;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
                var close = new D3DKMT_CLOSEADAPTER { hAdapter = adapter.hAdapter };
                D3DKMTCloseAdapter(ref close);
            }
        }

        // --- D3DKMT P/Invokes for Temperature ---
        [StructLayout(LayoutKind.Sequential)]
        private struct LUID
        {
            public uint LowPart;
            public int HighPart;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct D3DKMT_OPENADAPTERFROMLUID
        {
            public LUID AdapterLuid;
            public uint hAdapter;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct D3DKMT_CLOSEADAPTER
        {
            public uint hAdapter;
        }

        private enum KMTQUERYADAPTERINFOTYPE
        {
            KMTQAITYPE_GETSEGMENTSIZE = 3,
            KMTQAITYPE_ADAPTERPERFDATA = 62
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct D3DKMT_SEGMENTSIZEINFO
        {
            public ulong DedicatedVideoMemorySize;
            public ulong DedicatedSystemMemorySize;
            public ulong SharedSystemMemorySize;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct D3DKMT_QUERYADAPTERINFO
        {
            public uint hAdapter;
            public KMTQUERYADAPTERINFOTYPE Type;
            public IntPtr pPrivateDriverData;
            public uint PrivateDriverDataSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct D3DKMT_ADAPTER_PERFDATA
        {
            public uint PhysicalAdapterIndex;
            public ulong MemoryFrequency;
            public ulong MaxMemoryFrequency;
            public ulong MaxMemoryFrequencyOC;
            public ulong MemoryBandwidth;
            public ulong PcieBandwidth;
            public uint FanRpm;
            public uint Power;
            public uint Temperature;
            public byte PowerStateOverride;
        }

        [DllImport("gdi32.dll")]
        private static extern int D3DKMTOpenAdapterFromLuid(ref D3DKMT_OPENADAPTERFROMLUID pData);

        [DllImport("gdi32.dll")]
        private static extern int D3DKMTQueryAdapterInfo(ref D3DKMT_QUERYADAPTERINFO pData);

        [DllImport("gdi32.dll")]
        private static extern int D3DKMTCloseAdapter(ref D3DKMT_CLOSEADAPTER pData);

        public void Dispose()
        {
            if (System.Threading.Interlocked.Exchange(ref _disposeRequested, 1) != 0) return;
            _config.Config.PropertyChanged -= Config_PropertyChanged;
            StopSmiReader();

            if (System.Threading.Monitor.TryEnter(_samplingLock))
            {
                try { DisposeTelemetry(); }
                finally { System.Threading.Monitor.Exit(_samplingLock); }
            }
            else
            {
                _ = System.Threading.Tasks.Task.Run(() =>
                {
                    lock (_samplingLock) DisposeTelemetry();
                });
            }
        }

        private void DisposeTelemetry()
        {
            lock (_cpuSensorLock)
            {
                _cpuSensorsDisposed = true;
                CloseCpuSensors();
            }

            try
            {
                _timer?.Stop();
                _timer?.Dispose();
                StopSmiReader();
                _cpuCounter.Dispose();
                foreach (var set in _diskCounters.Values) set.Dispose();
                foreach (var c in _gpuCounters.Values) c.Dispose();
                DisposeAmdGpuServices();
            }
            catch { }
        }
    }
}
