using System;
using System.Windows;
using System.Runtime.InteropServices;

namespace MeterBar
{
    /// <summary>
    /// Provides application-specific behavior to supplement the default Application class.
    /// </summary>
    public partial class App : System.Windows.Application
    {
        internal static readonly MeterBar.Services.CpuTemperatureHelper CpuSensorHelper = new();
        public App()
        {
            this.InitializeComponent();
            
            // Set a unique identity for the taskbar icon to bypass caching
            MeterBar.Helpers.Win32Helper.SetCurrentProcessExplicitAppUserModelID("MeterBar.Main");
        }

        private OverlayWindow? m_overlay;
        private MeterBar.Services.TelemetryService? m_telemetry;
        private static System.Threading.Mutex? s_mutex;
        public static SettingsWindow? SettingsWindow { get; private set; }

        [DllImport("user32.dll", SetLastError = true)]
        static extern IntPtr FindWindow(string lpClassName, string? lpWindowName);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        private const uint WM_SHOW_SETTINGS = 0x0501; // Must match OverlayWindow.WM_SHOW_SETTINGS

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            if (e.Args.Length == 2 && e.Args[0] == MeterBar.Services.CpuTemperatureHelper.Argument)
            {
                RunCpuSensorHelper(e.Args[1]);
                return;
            }

            // Robust single-instance check using Mutex
            bool createdNew;
            s_mutex = new System.Threading.Mutex(true, "Local\\MeterBar_SingleInstance_Mutex", out createdNew);
            
            if (!createdNew)
            {
                // Try to find the existing window to show settings before exiting
                IntPtr existingWnd = FindWindow("MeterBarOverlayWindow", null);
                if (existingWnd != IntPtr.Zero)
                {
                    SendMessage(existingWnd, WM_SHOW_SETTINGS, IntPtr.Zero, IntPtr.Zero);
                }
                s_mutex.Dispose();
                System.Environment.Exit(0);
                return;
            }

            if (m_overlay != null) return;
            
            var config = new MeterBar.Services.ConfigService();
            
            m_telemetry = new MeterBar.Services.TelemetryService(config);
            var viewModel = new MeterBar.ViewModels.MainViewModel();
            viewModel.Config = config.Config;

            m_overlay = new OverlayWindow(viewModel, config, m_telemetry);

            string[] args = System.Environment.GetCommandLineArgs();
            bool isStartup = System.Linq.Enumerable.Contains(args, "--startup");
            if (!isStartup)
            {
                OpenSettings(viewModel, config);
            }

            _ = MeterBar.Services.ReleaseNotification.CheckAsync(config);
        }

        public static void OpenSettings(MeterBar.ViewModels.MainViewModel viewModel, MeterBar.Services.ConfigService config)
        {
            if (SettingsWindow != null)
            {
                SettingsWindow.Activate();
                if (SettingsWindow.WindowState == WindowState.Minimized)
                    SettingsWindow.WindowState = WindowState.Normal;
                return;
            }

            SettingsWindow = new SettingsWindow(viewModel, config);
            SettingsWindow.Closed += (s, e) => { SettingsWindow = null; };
            SettingsWindow.Show();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            CpuSensorHelper.Dispose();
            try
            {
                m_overlay?.Dispose();
                m_telemetry?.Dispose();
                s_mutex?.ReleaseMutex();
                s_mutex?.Dispose();
            }
            catch { }
            base.OnExit(e);
        }

        private async void RunCpuSensorHelper(string token)
        {
            try { await MeterBar.Services.CpuTemperatureHelper.RunAsync(token); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex.Message); }
            finally { Shutdown(); }
        }

        public static void Quit()
        {
            Current.Shutdown();
        }
    }
}
