using System;
using System.Diagnostics;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace MeterBar.Services
{
    internal static class ReleaseNotification
    {
        private const string ReleasesPage = "https://github.com/Cophla/MeterBar/releases/latest";
        private const string LatestReleaseApi = "https://api.github.com/repos/Cophla/MeterBar/releases/latest";

        internal static async Task CheckAsync(ConfigService config)
        {
            if (!config.Config.NotifyAboutUpdates) return;

            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
                http.DefaultRequestHeaders.UserAgent.ParseAdd("MeterBar");
                using var release = JsonDocument.Parse(await http.GetStringAsync(LatestReleaseApi));
                var current = typeof(ReleaseNotification).Assembly.GetName().Version;
                if (!release.RootElement.TryGetProperty("tag_name", out var tag) ||
                    !Version.TryParse(tag.GetString()?.TrimStart('v', 'V'), out var latest) ||
                    latest.Build < 0 || latest.Revision >= 0 ||
                    current == null || latest <= new Version(current.Major, current.Minor, current.Build) ||
                    !config.Config.NotifyAboutUpdates ||
                    config.Config.LastUpdateNotification == latest.ToString() ||
                    System.Windows.Application.Current.Dispatcher.HasShutdownStarted)
                    return;

                config.Config.LastUpdateNotification = latest.ToString();
                config.SaveConfig();
                if (System.Windows.MessageBox.Show($"Version {latest} is available. Open the GitHub release page?",
                    "MeterBar update", System.Windows.MessageBoxButton.YesNo,
                    System.Windows.MessageBoxImage.Information) == System.Windows.MessageBoxResult.Yes)
                {
                    Process.Start(new ProcessStartInfo(ReleasesPage) { UseShellExecute = true });
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Update check unavailable: {ex.Message}");
            }
        }
    }
}
