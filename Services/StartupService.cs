using Microsoft.Win32;
using System;
using System.IO;

namespace MeterBar.Services
{
    public static class StartupService
    {
        private const string AppName = "MeterBar";
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        internal static bool IsPersonalInstallation => string.Equals(
            Path.Combine(AppContext.BaseDirectory, "MeterBar.exe"),
            Registry.GetValue(@"HKEY_CURRENT_USER\Software\MeterBar", "PersonalExecutable", null) as string,
            StringComparison.OrdinalIgnoreCase);

        internal static bool HasAdministratorLaunch =>
            IsScheduledExecutable(Path.Combine(AppContext.BaseDirectory, AppName + ".exe"));

        private static bool IsScheduledExecutable(string path) => string.Equals(path,
            Registry.GetValue(@"HKEY_CURRENT_USER\Software\MeterBar", "ScheduledExecutable", null) as string,
            StringComparison.OrdinalIgnoreCase);

        public static void SetStartup(bool enable)
        {
            try
            {
                bool personal = IsPersonalInstallation;
                string entryName = personal ? AppName + "Personal" : AppName;
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey, true)!)
                {
                    if (enable)
                    {
                        string appPath = ProcessPath ?? Environment.ProcessPath ?? "";
                        if (!string.IsNullOrEmpty(appPath))
                        {
                            string command = IsScheduledExecutable(appPath)
                                ? $"\"{Path.Combine(Environment.SystemDirectory, "schtasks.exe")}\" /Run /TN \"MeterBar Startup\""
                                : $"\"{appPath}\" --startup";
                            key.SetValue(entryName, command);
                        }
                    }
                    else
                    {
                        key.DeleteValue(entryName, false);
                    }
                    key.DeleteValue(personal ? "Kil0bitSystemMonitorPersonal" : "Kil0bitSystemMonitor", false);
                }
            }
            catch (Exception)
            {
                // Silently fail
            }
        }

        private static string? ProcessPath => System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName;
    }
}
