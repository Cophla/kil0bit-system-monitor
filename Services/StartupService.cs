using Microsoft.Win32;
using System;
using System.IO;

namespace Kil0bitSystemMonitor.Services
{
    public static class StartupService
    {
        private const string AppName = "Kil0bitSystemMonitor";
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public static void SetStartup(bool enable)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey, true)!)
                {
                    if (enable)
                    {
                        string appPath = ProcessPath ?? Environment.ProcessPath ?? "";
                        if (!string.IsNullOrEmpty(appPath))
                        {
                            var scheduledPath = Registry.GetValue(
                                @"HKEY_CURRENT_USER\Software\Kil0bit\SystemMonitor", "ScheduledExecutable", null) as string;
                            string command = string.Equals(appPath, scheduledPath, StringComparison.OrdinalIgnoreCase)
                                ? $"\"{Path.Combine(Environment.SystemDirectory, "schtasks.exe")}\" /Run /TN \"Kil0bit System Monitor Startup\""
                                : $"\"{appPath}\" --startup";
                            key.SetValue(AppName, command);
                        }
                    }
                    else
                    {
                        key.DeleteValue(AppName, false);
                    }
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
