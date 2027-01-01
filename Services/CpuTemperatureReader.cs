using System;
using LibreHardwareMonitor.Hardware;

namespace MeterBar.Services
{
    internal static class CpuTemperatureReader
    {
        // Libre Hardware Monitor uses these names for individual Intel and AMD cores.
        private static readonly System.Text.RegularExpressions.Regex CpuCoreSensorName =
            new(@"\A(?:CPU )?(?:(?:P|E)-)?Core(?: #[0-9]+)?\z", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

        internal static (float? Core, float? Package) Read(Computer computer)
        {
        float? hottest = null;
        float? package = null;
        foreach (var cpu in computer.Hardware)
        {
            if (cpu.HardwareType != HardwareType.Cpu) continue;

            cpu.Update();
            foreach (var sensor in cpu.Sensors)
            {
                if (sensor.SensorType != SensorType.Temperature ||
                    sensor.Value is not float temperature || !float.IsFinite(temperature) ||
                    temperature <= 0)
                {
                    continue;
                }

                if (CpuCoreSensorName.IsMatch(sensor.Name))
                    hottest = Math.Max(hottest ?? temperature, temperature);
                else if (sensor.Name is "CPU Package" or "Core (Tdie)" or "Core (Tctl/Tdie)")
                    package = Math.Max(package ?? temperature, temperature);
            }
        }

        return (hottest, package);
        }
    }
}
