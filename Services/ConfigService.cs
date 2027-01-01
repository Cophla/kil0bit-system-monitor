using System;
using System.IO;
using System.Text.Json;
using MeterBar.Models;

namespace MeterBar.Services
{
    public class ConfigService
    {
        private readonly string _configPath;
        public AppConfig Config { get; private set; }

        public ConfigService()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            bool personal = StartupService.IsPersonalInstallation;
            string configDir = Path.Combine(appData, personal ? "meterbar-personal" : "meterbar");
            Directory.CreateDirectory(configDir);
            _configPath = Path.Combine(configDir, "config.json");

            string legacyPath = Path.Combine(appData,
                personal ? "kil0bit-system-monitor-personal" : "kil0bit-system-monitor", "config.json");
            string settingsPath = !File.Exists(_configPath) && File.Exists(legacyPath) ? legacyPath : _configPath;
            Config = File.Exists(settingsPath) ? LoadConfig(settingsPath) : CreateFreshConfig(StartupService.HasAdministratorLaunch);
            if (!File.Exists(_configPath)) SaveConfig();

            // Ensure Windows Registry matches the loaded config unconditionally
            StartupService.SetStartup(Config.LaunchOnStartup);

            // Auto-save and sync any future changes made from UI directly
            Config.PropertyChanged += (s, e) =>
            {
                SaveConfig();
                if (e.PropertyName == nameof(AppConfig.LaunchOnStartup))
                {
                    StartupService.SetStartup(Config.LaunchOnStartup);
                }
            };
        }

        internal static AppConfig CreateFreshConfig(bool administratorLaunch) => new()
        {
            ShowRamInGb = true,
            ShowDisk = false,
            ShowDiskSpeed = false,
            ShowCpuCoreTemperature = administratorLaunch
        };

        private static AppConfig LoadConfig(string path)
        {
            try
            {
                string json = File.ReadAllText(path);
                return JsonSerializer.Deserialize<AppConfig>(json) ?? new AppConfig();
            }
            catch { return new AppConfig(); }
        }

        public event Action? SettingsChanged;
        
        public void SaveConfig()
        {
            try
            {
                string json = JsonSerializer.Serialize(Config, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(_configPath, json);
                SettingsChanged?.Invoke();
            }
            catch { }
        }
    }
}
