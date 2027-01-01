using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Threading;
using System.Threading.Tasks;
using LibreHardwareMonitor.Hardware;

namespace MeterBar.Services
{
    internal sealed class CpuTemperatureHelper : IDisposable
    {
        internal const string Argument = "--cpu-temperature-helper";
        private const int MaxSampleLength = 64;
        private static readonly TimeSpan SampleTimeout = TimeSpan.FromSeconds(10);
        private volatile NamedPipeServerStream? _pipe;
        private volatile Sample? _sample;
        private sealed record Sample(NamedPipeServerStream Pipe, float? Core, float? Package, long Timestamp);

        internal bool IsRunning => _pipe != null;

        internal (float? Core, float? Package) Read()
        {
            var sample = _sample;
            return sample != null && ReferenceEquals(sample.Pipe, _pipe) && Stopwatch.GetElapsedTime(sample.Timestamp) < SampleTimeout
                ? (sample.Core, sample.Package) : default;
        }

        internal async Task StartAsync(IProgress<bool> readingStatus)
        {
            Dispose();
            string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string legacyProgramFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            string appDirectory = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
            string executable = Path.Combine(programFiles, "MeterBar CPU Sensor Helper", "MeterBar.exe");
            if (string.Equals(appDirectory, Path.Combine(programFiles, "MeterBar"), StringComparison.OrdinalIgnoreCase))
            {
                executable = Path.Combine(appDirectory, "MeterBar.exe");
            }
            else if (!File.Exists(executable))
            {
                executable = Path.Combine(programFiles, "Kil0bit CPU Sensor Helper", "Kil0bitSystemMonitor.exe");
                if (!File.Exists(executable))
                    executable = Path.Combine(legacyProgramFiles, "Kil0bit CPU Sensor Helper", "Kil0bitSystemMonitor.exe");
            }
            if (!File.Exists(executable)) throw new FileNotFoundException("Install the optional CPU temperature helper using Setup.");

            string token = Guid.NewGuid().ToString("N");
            string name = (Path.GetFileName(executable) == "MeterBar.exe" ? "MeterBarCpu-" : "Kil0bitCpu-") + token;
            using var pipe = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            _pipe = pipe;
            try
            {
                using var process = Process.Start(new ProcessStartInfo(executable, $"{Argument} {token}")
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    WorkingDirectory = Path.GetDirectoryName(executable)!
                });
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                await pipe.WaitForConnectionAsync(timeout.Token).ConfigureAwait(false);
                using var reader = new StreamReader(pipe);
                var buffer = new char[MaxSampleLength + 1];
                bool? wasReading = null;
                while (await ReadSampleAsync(reader, buffer).ConfigureAwait(false) is { } line)
                {
                    var parts = line.Split(',');
                    if (parts.Length != 2) throw new InvalidDataException("The CPU temperature reader returned an invalid sample.");
                    if (!ReferenceEquals(_pipe, pipe)) break;

                    var sample = new Sample(pipe, Parse(parts[0]), Parse(parts[1]), Stopwatch.GetTimestamp());
                    _sample = sample;
                    bool isReading = sample.Core.HasValue || sample.Package.HasValue;
                    if (wasReading != isReading) readingStatus.Report(isReading);
                    wasReading = isReading;
                }
            }
            finally
            {
                Interlocked.CompareExchange(ref _pipe, null, pipe);
            }
        }

        private static async Task<string?> ReadSampleAsync(StreamReader reader, char[] buffer)
        {
            using var timeout = new CancellationTokenSource(SampleTimeout);
            try
            {
                for (int length = 0; length < buffer.Length; length++)
                {
                    int count = await reader.ReadAsync(buffer.AsMemory(length, 1), timeout.Token)
                        .AsTask().WaitAsync(timeout.Token).ConfigureAwait(false);
                    if (count == 0)
                        return null;
                    if (buffer[length] == '\n')
                        return new string(buffer, 0, length).TrimEnd('\r');
                }
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested)
            {
                throw new TimeoutException("The CPU temperature reader stopped sending readings.");
            }
            throw new InvalidDataException("The CPU temperature reader sent an oversized sample.");
        }

        private static float? Parse(string value) =>
            float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float temperature) &&
            float.IsFinite(temperature) && temperature > 0 ? temperature : null;

        internal static async Task RunAsync(string token)
        {
            if (!Guid.TryParseExact(token, "N", out var id)) return;
            using var pipe = new NamedPipeClientStream(".", "MeterBarCpu-" + id.ToString("N"), PipeDirection.Out,
                PipeOptions.Asynchronous, System.Security.Principal.TokenImpersonationLevel.Anonymous);
            await pipe.ConnectAsync(5000).ConfigureAwait(false);
            using var writer = new StreamWriter(pipe) { AutoFlush = true };
            var sensors = new Computer { IsCpuEnabled = true };
            try
            {
                sensors.Open();
                while (true)
                {
                    var (core, package) = CpuTemperatureReader.Read(sensors);
                    await writer.WriteLineAsync(FormattableString.Invariant($"{core},{package}")).ConfigureAwait(false);
                    await Task.Delay(2000).ConfigureAwait(false);
                }
            }
            finally { sensors.Close(); }
        }

        public void Dispose()
        {
            _sample = null;
            Interlocked.Exchange(ref _pipe, null)?.Dispose();
        }
    }
}
