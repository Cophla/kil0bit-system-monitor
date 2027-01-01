using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Linq;
using System.IO;
using MeterBar.ViewModels;
using MeterBar.Services;
using MeterBar.Helpers;
using ModernWpf.Controls;
using ComboBox = System.Windows.Controls.ComboBox;

namespace MeterBar
{
    public class DiskSelectionItem : System.ComponentModel.INotifyPropertyChanged
    {
        private string _name = "";
        private bool _isSelected;

        public string Name { get => _name; set { _name = value; OnPropertyChanged(); } }
        public string PhysicalDisk { get; init; } = "";
        public bool IsSelected { get => _isSelected; set { _isSelected = value; OnPropertyChanged(); } }

        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([System.Runtime.CompilerServices.CallerMemberName] string? name = null)
        {
            PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(name));
        }
    }

    public partial class SettingsWindow : Window
    {
        private MainViewModel _viewModel = null!;
        private ConfigService _config = null!;

        public System.Collections.ObjectModel.ObservableCollection<DiskSelectionItem> DiskItems { get; } = new();
        private System.Collections.Generic.List<string> _diskSelectionOrder = new();
        private bool _isNavigating = false;
        private bool _loadingAdapterChoices = true;
        private bool _resettingDiskSelections;
        private bool _startingCpuSensorHelper;
        private string? _cpuSensorHelperError;

        public SettingsWindow(MainViewModel viewModel, ConfigService config)
        {
            _viewModel = viewModel;
            _config = config;
            try 
            {
                var resources = System.Windows.Application.Current.Resources.MergedDictionaries;
                if (!resources.OfType<XamlControlsResources>().Any())
                    resources.Add(new XamlControlsResources());
                this.InitializeComponent();
                this.DataContext = _viewModel;
                UpdateCpuSensorStatus();
                _viewModel.PropertyChanged += ViewModel_PropertyChanged;
                
                // Load heavy hardware lists in background to keep UI snappy
                LoadHardwareDataAsync();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"SettingsWindow Init Error: {ex.Message}");
            }
        }

        private async void LoadHardwareDataAsync()
        {
            try
            {
                // Defer heavy WMI/PerfCounter calls to background thread
                var gpus = await System.Threading.Tasks.Task.Run(() => TelemetryService.GetAvailableGpus());
                var disks = await System.Threading.Tasks.Task.Run(() => TelemetryService.GetAvailableDisks());
                var adapters = await System.Threading.Tasks.Task.Run(() => TelemetryService.GetAvailableNetworkAdapters());

                PopulateGpuList(gpus);
                PopulateDiskList(disks);
                PopulateNetworkList(adapters);
                EnsureValidSelections();
            }
            catch { }
            finally { _loadingAdapterChoices = false; }
        }

        private void AdapterSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_loadingAdapterChoices && sender is ComboBox combo && combo.SelectedValue is string)
                combo.GetBindingExpression(ComboBox.SelectedValueProperty)?.UpdateSource();
        }

        private void PopulateNetworkList(System.Collections.Generic.List<string> adapters)
        {
            try
            {
                NetAdapterCombo.Items.Clear();
                NetAdapterCombo.Items.Add(new ComboBoxItem { Content = "Default" });
                foreach (var adapter in adapters)
                {
                    NetAdapterCombo.Items.Add(new ComboBoxItem { Content = adapter });
                }
            }
            catch { }
        }

        private void PopulateGpuList(System.Collections.Generic.List<string> gpus)
        {
            try
            {
                GpuAdapterCombo.Items.Clear();
                GpuAdapterCombo.Items.Add(new ComboBoxItem { Content = "Default" });
                foreach (var gpu in gpus)
                {
                    GpuAdapterCombo.Items.Add(new ComboBoxItem { Content = gpu });
                }
            }
            catch { }
        }

        private void PopulateDiskList(System.Collections.Generic.List<string> disks)
        {
            try
            {
                DiskItems.Clear();
                string selection = _config.Config.SelectedDisks ?? "Default";
                var selected = selection.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                _diskSelectionOrder.Clear();

                foreach (var disk in disks)
                {
                    var letters = TelemetryService.GetDiskDriveLetters(disk);
                    bool selectWholeDisk = selection == "All" || (selection == "Default" && disk == disks[0]) ||
                        selected.Contains(disk, StringComparer.OrdinalIgnoreCase);
                    foreach (var key in letters.Length == 0 ? new[] { disk } : letters)
                    {
                        var item = new DiskSelectionItem
                        {
                            Name = key,
                            PhysicalDisk = $"Physical disk {disk}",
                            IsSelected = selectWholeDisk || selected.Contains(key, StringComparer.OrdinalIgnoreCase)
                        };
                        if (item.IsSelected) _diskSelectionOrder.Add(key);
                        item.PropertyChanged += (s, e) =>
                        {
                            if (!_resettingDiskSelections && e.PropertyName == nameof(DiskSelectionItem.IsSelected))
                                UpdateSelectedDisks(item);
                        };
                        DiskItems.Add(item);
                    }
                }

                if (selection is not ("All" or "Default" or "None"))
                    _diskSelectionOrder.AddRange(selected.Where(key =>
                        !disks.Contains(key, StringComparer.OrdinalIgnoreCase) &&
                        !DiskItems.Any(item => string.Equals(item.Name, key, StringComparison.OrdinalIgnoreCase))));
            }
            catch { }
        }

        private void UpdateSelectedDisks(DiskSelectionItem item)
        {
            if (item.IsSelected)
            {
                if (!_diskSelectionOrder.Contains(item.Name)) _diskSelectionOrder.Add(item.Name);
            }
            else
            {
                _diskSelectionOrder.Remove(item.Name);
            }

            if (_diskSelectionOrder.Count == 0) _config.Config.SelectedDisks = "None";
            else _config.Config.SelectedDisks = string.Join(";", _diskSelectionOrder);
        }

        private void EnsureValidSelections()
        {
            try
            {
                if (_config.Config.NetworkAdapter == "All") _config.Config.NetworkAdapter = "Default";
                if (_config.Config.GpuAdapter == "All") _config.Config.GpuAdapter = "Default";

                RestoreAdapterSelection(NetAdapterCombo, _config.Config.NetworkAdapter);
                RestoreAdapterSelection(GpuAdapterCombo, _config.Config.GpuAdapter);

            }
            catch { }
        }

        private static void RestoreAdapterSelection(ComboBox combo, string selectedAdapter)
        {
            if (!combo.Items.OfType<ComboBoxItem>().Any(item => Equals(item.Content, selectedAdapter)))
                combo.Items.Add(new ComboBoxItem { Content = selectedAdapter });
            combo.SetCurrentValue(ComboBox.SelectedValueProperty, selectedAdapter);
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            if (SystemParameters.HighContrast) return;

            var hWnd = new WindowInteropHelper(this).Handle;
            int darkMode = 1;
            int captionColor = 0x00202020;
            int textColor = 0x00F4F4F4;
            Win32Helper.DwmSetWindowAttribute(hWnd, Win32Helper.DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkMode, sizeof(int));
            Win32Helper.DwmSetWindowAttribute(hWnd, Win32Helper.DWMWA_CAPTION_COLOR, ref captionColor, sizeof(int));
            Win32Helper.DwmSetWindowAttribute(hWnd, Win32Helper.DWMWA_TEXT_COLOR, ref textColor, sizeof(int));
        }



        private void ThemeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (e.AddedItems.Count == 0) return;
            var item = e.AddedItems[0] as ComboBoxItem;
            if (item == null) return;

            string themeName = item.Content?.ToString() ?? "Default";
            
            switch (themeName)
            {
                case "Cyberpunk":
                    _config.Config.AccentColorHex = "#FF00FF";
                    _config.Config.LabelColorHex = "#FFFF00";
                    _config.Config.BackgroundColorHex = "#B4200020";
                    _config.Config.IsTextBold = true;
                    break;
                case "Matrix":
                    _config.Config.AccentColorHex = "#32CD32";
                    _config.Config.LabelColorHex = "#00FF00";
                    _config.Config.BackgroundColorHex = "#B4001000";
                    _config.Config.FontFamily = "Consolas";
                    _config.Config.IsTextBold = true;
                    break;
                case "Stealth":
                    _config.Config.AccentColorHex = "#AAAAAA";
                    _config.Config.LabelColorHex = "#444444";
                    _config.Config.BackgroundColorHex = "#64101010";
                    _config.Config.IsTextBold = false;
                    break;
                case "Synthwave":
                    _config.Config.AccentColorHex = "#BD00FF";
                    _config.Config.LabelColorHex = "#00E0FF";
                    _config.Config.BackgroundColorHex = "#B4100520";
                    _config.Config.IsTextBold = true;
                    break;
                case "Midnight Gold":
                    _config.Config.AccentColorHex = "#D4AF37";
                    _config.Config.LabelColorHex = "#F5F5F5";
                    _config.Config.BackgroundColorHex = "#B4050505";
                    _config.Config.IsTextBold = true;
                    break;
                case "Frost":
                    _config.Config.AccentColorHex = "#E0FFFF";
                    _config.Config.LabelColorHex = "#00BFFF";
                    _config.Config.BackgroundColorHex = "#B41A2533";
                    _config.Config.IsTextBold = true;
                    break;
                case "Inferno":
                    _config.Config.AccentColorHex = "#FF4500";
                    _config.Config.LabelColorHex = "#990000";
                    _config.Config.BackgroundColorHex = "#B4100505";
                    _config.Config.IsTextBold = true;
                    break;
                case "Toxic":
                    _config.Config.AccentColorHex = "#9400D3";
                    _config.Config.LabelColorHex = "#00FF00";
                    _config.Config.BackgroundColorHex = "#B4051000";
                    _config.Config.IsTextBold = true;
                    break;
                case "Nordic":
                    _config.Config.AccentColorHex = "#4682B4";
                    _config.Config.LabelColorHex = "#FFFAFA";
                    _config.Config.BackgroundColorHex = "#B4101A25";
                    _config.Config.IsTextBold = false;
                    _config.Config.FontFamily = "Inter";
                    break;
                case "Default":
                    _config.Config.AccentColorHex = "#FFFFFF";
                    _config.Config.LabelColorHex = "#00CCFF";
                    _config.Config.BackgroundColorHex = "#B4141414";
                    _config.Config.FontFamily = "Segoe UI";
                    _config.Config.IsTextBold = true;
                    break;
            }
        }



        private void ResetToDefaults_Click(object sender, RoutedEventArgs e)
        {
            var c = _config.Config;
            c.DisplayStyle = "Text";
            c.FontFamily = "Segoe UI";
            c.AccentColorHex = "#FFFFFF";
            c.LabelColorHex = "#00CCFF";
            c.BackgroundColorHex = "#B4141414";
            c.PodColorHex = "#0FFFFFFF";
            c.ScaleFactor = 1.0;
            c.ColumnSpacing = 6;
            c.IsTextBold = true;
            c.ShowPods = true;
            c.ShowBackground = false;
            c.NetLabelColorHex = null; c.CpuRamLabelColorHex = null; c.GpuLabelColorHex = null; c.DiskLabelColorHex = null;
            c.NetAccentColorHex = null; c.CpuRamAccentColorHex = null; c.GpuAccentColorHex = null; c.DiskAccentColorHex = null;
            _config.SaveConfig();
        }

        private async void ResetApp_Click(object sender, RoutedEventArgs e)
        {
            ContentDialog resetDialog = new ContentDialog
            {
                Title = "Factory Reset",
                Content = "Are you sure you want to reset all settings to factory defaults?\n\nThis will revert all monitoring, general, and appearance preferences to their original states. This action cannot be undone.",
                PrimaryButtonText = "Reset All",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close
            };

            // Set the dialog theme to dark to match the app
            ModernWpf.ThemeManager.SetRequestedTheme(resetDialog, ModernWpf.ElementTheme.Dark);

            ContentDialogResult result = await resetDialog.ShowAsync();

            if (result != ContentDialogResult.Primary) return;

            var c = _config.Config;
            c.ShowOverlay = true;
            c.LockPosition = false;
            c.LaunchOnStartup = false;
            c.HideOnFullscreen = true;
            c.StickToTaskbar = true;
            c.AlwaysOnTop = true;
            c.UpdateInterval = AppConfig.DefaultUpdateInterval;
            c.NotifyAboutUpdates = true;
            
            c.ShowCpu = true;
            c.ShowRam = true;
            c.ShowGpuMemory = true;
            c.ShowRamInGb = false;
            c.ShowCpuCoreTemperature = false;
            c.ShowGpu = true;
            c.ShowTemp = true;
            c.ShowDisk = true;
            c.ShowDiskSpeed = true;
            c.ShowNetUp = true;
            c.ShowNetDown = true;
            
            c.NetworkAdapter = "Default";
            c.GpuAdapter = "Default";
            ResetDiskSelections();
            
            c.DisplayStyle = "Text";
            c.FontFamily = "Segoe UI";
            c.AccentColorHex = "#FFFFFF";
            c.LabelColorHex = "#00CCFF";
            c.BackgroundColorHex = "#B4141414";
            c.PodColorHex = "#0FFFFFFF";
            c.ScaleFactor = 1.0;
            c.ColumnSpacing = 6;
            c.IsTextBold = true;
            c.ShowPods = true;
            c.ShowBackground = false;
            c.NetLabelColorHex = null; c.CpuRamLabelColorHex = null; c.GpuLabelColorHex = null; c.DiskLabelColorHex = null;
            c.NetAccentColorHex = null; c.CpuRamAccentColorHex = null; c.GpuAccentColorHex = null; c.DiskAccentColorHex = null;
            
            StartupService.SetStartup(false);
            _config.SaveConfig();
        }

        private void ResetDiskSelections()
        {
            _config.Config.SelectedDisks = "All";
            _resettingDiskSelections = true;
            try
            {
                _diskSelectionOrder.Clear();
                foreach (var disk in DiskItems)
                {
                    disk.IsSelected = true;
                    _diskSelectionOrder.Add(disk.Name);
                }
            }
            finally
            {
                _resettingDiskSelections = false;
            }
        }

        private void ColorButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is System.Windows.Controls.Button btn && btn.Tag is string tag)
            {
                using (var dialog = new System.Windows.Forms.ColorDialog())
                {
                    dialog.FullOpen = true;
                    string currentHex = tag switch {
                        "Accent"       => _config.Config.AccentColorHex,
                        "Label"        => _config.Config.LabelColorHex,
                        "Background"   => _config.Config.BackgroundColorHex,
                        "Pod"          => _config.Config.PodColorHex,
                        "NetLabel"     => _config.Config.NetLabelColorHex    ?? _config.Config.LabelColorHex,
                        "CpuRamLabel"  => _config.Config.CpuRamLabelColorHex ?? _config.Config.LabelColorHex,
                        "GpuLabel"     => _config.Config.GpuLabelColorHex    ?? _config.Config.LabelColorHex,
                        "DiskLabel"    => _config.Config.DiskLabelColorHex   ?? _config.Config.LabelColorHex,
                        "NetAccent"    => _config.Config.NetAccentColorHex    ?? _config.Config.AccentColorHex,
                        "CpuRamAccent" => _config.Config.CpuRamAccentColorHex ?? _config.Config.AccentColorHex,
                        "GpuAccent"    => _config.Config.GpuAccentColorHex    ?? _config.Config.AccentColorHex,
                        "DiskAccent"   => _config.Config.DiskAccentColorHex   ?? _config.Config.AccentColorHex,
                        _              => "#FFFFFF"
                    };
                    try { var c = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(currentHex); dialog.Color = System.Drawing.Color.FromArgb(c.R, c.G, c.B); } catch { }
                    if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                    {
                        string alpha = "FF";
                        if (currentHex.Length == 9) alpha = currentHex.Substring(1, 2);
                        else if (tag == "Background") alpha = "B4";
                        string hex = $"#{alpha}{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}";
                        switch (tag)
                        {
                            case "Accent":       _config.Config.AccentColorHex = hex; break;
                            case "Label":        _config.Config.LabelColorHex = hex; break;
                            case "Background":   _config.Config.BackgroundColorHex = hex; break;
                            case "Pod":          _config.Config.PodColorHex = hex; break;
                            case "NetLabel":     _config.Config.NetLabelColorHex = hex; break;
                            case "CpuRamLabel":  _config.Config.CpuRamLabelColorHex = hex; break;
                            case "GpuLabel":     _config.Config.GpuLabelColorHex = hex; break;
                            case "DiskLabel":    _config.Config.DiskLabelColorHex = hex; break;
                            case "NetAccent":    _config.Config.NetAccentColorHex = hex; break;
                            case "CpuRamAccent": _config.Config.CpuRamAccentColorHex = hex; break;
                            case "GpuAccent":    _config.Config.GpuAccentColorHex = hex; break;
                            case "DiskAccent":   _config.Config.DiskAccentColorHex = hex; break;
                        }
                    }
                }
            }
        }

        private void ClearSectionColor_Click(object sender, RoutedEventArgs e)
        {
            if (sender is System.Windows.Controls.Button btn && btn.Tag is string tag)
            {
                switch (tag)
                {
                    case "NetLabel":     _config.Config.NetLabelColorHex = null; break;
                    case "CpuRamLabel": _config.Config.CpuRamLabelColorHex = null; break;
                    case "GpuLabel":    _config.Config.GpuLabelColorHex = null; break;
                    case "DiskLabel":   _config.Config.DiskLabelColorHex = null; break;
                    case "NetAccent":    _config.Config.NetAccentColorHex = null; break;
                    case "CpuRamAccent": _config.Config.CpuRamAccentColorHex = null; break;
                    case "GpuAccent":    _config.Config.GpuAccentColorHex = null; break;
                    case "DiskAccent":   _config.Config.DiskAccentColorHex = null; break;
                }
            }
        }

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            StartupService.SetStartup(_config.Config.LaunchOnStartup);
            _config.SaveConfig();
            this.Close();
        }

        private void HomeCard_Click(object sender, RoutedEventArgs e)
        {
            if (sender is System.Windows.Controls.Button btn && btn.Tag is string tag)
            {
                SelectSection(tag);
            }
        }

        private void SettingsNav_SelectionChanged(object sender, ModernWpf.Controls.NavigationViewSelectionChangedEventArgs args)
        {
            if (args.SelectedItem is ModernWpf.Controls.NavigationViewItem item)
            {
                SelectSection(item.Tag?.ToString() ?? string.Empty);
            }
        }

        public void SelectSection(string sectionName)
        {
            if (string.IsNullOrEmpty(sectionName) || _isNavigating) return;

            _isNavigating = true;
            try
            {
                HomeSection.Visibility = Visibility.Collapsed;
                GeneralSection.Visibility = Visibility.Collapsed;
                MonitoringSection.Visibility = Visibility.Collapsed;
                AppearanceSection.Visibility = Visibility.Collapsed;
                AboutSection.Visibility = Visibility.Collapsed;

                switch (sectionName)
                {
                    case "Home": HomeSection.Visibility = Visibility.Visible; break;
                    case "General": GeneralSection.Visibility = Visibility.Visible; break;
                    case "Monitoring": MonitoringSection.Visibility = Visibility.Visible; break;
                    case "Appearance": AppearanceSection.Visibility = Visibility.Visible; break;
                    case "About": AboutSection.Visibility = Visibility.Visible; break;
                }

                // Sync Nav selection safely
                foreach (var item in SettingsNav.MenuItems.OfType<ModernWpf.Controls.NavigationViewItem>())
                {
                    if (item.Tag?.ToString() == sectionName)
                    {
                        if (SettingsNav.SelectedItem != item)
                            SettingsNav.SelectedItem = item;
                        break;
                    }
                }
            }
            finally
            {
                _isNavigating = false;
            }
        }

        private void QuitButton_Click(object sender, RoutedEventArgs e)
        {
            App.Quit();
        }

        protected override void OnClosed(EventArgs e)
        {
            _viewModel.PropertyChanged -= ViewModel_PropertyChanged;
            base.OnClosed(e);
        }

        private void ViewModel_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(MainViewModel.Metrics))
                UpdateCpuSensorStatus();
        }

        private void UpdateCpuSensorStatus()
        {
            bool isReading = App.CpuSensorHelper.Read() is { Core: not null } or { Package: not null } ||
                (_config.Config.ShowCpuCoreTemperature &&
                    (_viewModel.Metrics.CpuCoreTemperature.HasValue || _viewModel.Metrics.CpuPackageTemperature.HasValue));
            bool isRunning = App.CpuSensorHelper.IsRunning;
            bool canEnable = !isReading && !isRunning && !_startingCpuSensorHelper;
            CpuSensorHelperButton.Visibility = canEnable ? Visibility.Visible : Visibility.Collapsed;
            CpuSensorRequirement.Visibility = canEnable ? Visibility.Visible : Visibility.Collapsed;
            CpuSensorHelperStatus.Text = isReading ? "✓ CPU temperature access enabled"
                : _startingCpuSensorHelper ? "Approve the Windows administrator prompt to enable access for this session."
                : isRunning ? "CPU temperature reader is running. No reading is available yet."
                : _cpuSensorHelperError ?? "";
            CpuSensorHelperStatus.Visibility = CpuSensorHelperStatus.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (isReading)
                CpuSensorHelperStatus.SetResourceReference(TextBlock.ForegroundProperty, "SettingsAccentBrush");
            else
                CpuSensorHelperStatus.ClearValue(TextBlock.ForegroundProperty);
        }

        private async void EnableCpuSensorHelper_Click(object sender, RoutedEventArgs e)
        {
            _config.Config.ShowCpuCoreTemperature = true;
            _startingCpuSensorHelper = true;
            _cpuSensorHelperError = null;
            UpdateCpuSensorStatus();
            try
            {
                await App.CpuSensorHelper.StartAsync(new Progress<bool>(_ =>
                {
                    _startingCpuSensorHelper = false;
                    UpdateCpuSensorStatus();
                }));
                _cpuSensorHelperError = "The CPU temperature reader stopped. You can enable it again.";
            }
            catch (Exception ex)
            {
                _cpuSensorHelperError = ex is System.ComponentModel.Win32Exception { NativeErrorCode: 1223 }
                    ? "Administrator approval was canceled."
                    : ex.Message;
            }
            finally
            {
                _startingCpuSensorHelper = false;
                UpdateCpuSensorStatus();
            }
        }
    }
}
