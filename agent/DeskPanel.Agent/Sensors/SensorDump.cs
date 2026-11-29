using System.Globalization;
using DeskPanel.Agent.Platform;
using LibreHardwareMonitor.Hardware;

namespace DeskPanel.Agent.Sensors;

/// <summary>
/// Milestone 1: list every sensor LibreHardwareMonitor can see on this machine, so that the
/// mapping in later milestones is based on what this laptop actually reports rather than on
/// sensor names copied from another one.
/// </summary>
internal static class SensorDump
{
    /// <summary>Suffix per sensor type, keyed by name so a new LHM enum member cannot break the build.</summary>
    private static readonly Dictionary<string, string> Units = new(StringComparer.Ordinal)
    {
        ["Voltage"] = "V",
        ["Current"] = "A",
        ["Power"] = "W",
        ["Clock"] = "MHz",
        ["Temperature"] = "°C",
        ["Load"] = "%",
        ["Frequency"] = "Hz",
        ["Fan"] = "RPM",
        ["Flow"] = "L/h",
        ["Control"] = "%",
        ["Level"] = "%",
        ["Factor"] = "",
        ["Data"] = "GB",
        ["SmallData"] = "MB",
        ["Throughput"] = "B/s",
        ["TimeSpan"] = "s",
        ["Energy"] = "mWh",
        ["Noise"] = "dBA",
        ["Conductivity"] = "µS/cm",
        ["Humidity"] = "%",
    };

    public static int Run()
    {
        Console.WriteLine($"DeskPanel sensor dump — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        Console.WriteLine($"Host: {Environment.MachineName}    OS: {Environment.OSVersion.VersionString}");
        Console.WriteLine();

        Console.WriteLine($"Elevation: {(Elevation.IsElevated ? "administrator" : "NOT administrator — physical disks will not appear")}");
        Console.WriteLine($"PawnIO:    {(KernelDriver.IsPawnIoInstalled ? "installed" : "NOT installed")}");

        string? problem = KernelDriver.DiagnoseMissingCpuSensors();
        if (problem is not null)
        {
            Console.WriteLine();
            foreach (string line in Wrap(problem, 78))
            {
                Console.WriteLine($"  {line}");
            }
        }

        var computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMemoryEnabled = true,
            IsMotherboardEnabled = true,
            IsStorageEnabled = true,
            IsNetworkEnabled = true,
            IsBatteryEnabled = true,
        };

        try
        {
            computer.Open();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Could not open LibreHardwareMonitor: {ex.Message}");
            return 1;
        }

        try
        {
            Console.WriteLine();
            Console.WriteLine("=== Hardware and sensors ===");
            foreach (IHardware hardware in computer.Hardware)
            {
                PrintHardware(hardware, indent: 0);
            }

            Console.WriteLine();
            PrintMilestoneChecks(computer.Hardware);
        }
        finally
        {
            computer.Close();
        }

        return 0;
    }

    /// <summary>
    /// Spells out the readings milestone 1 is gated on, so the check does not depend on
    /// reading several hundred lines of sensor list by eye.
    /// </summary>
    private static void PrintMilestoneChecks(IList<IHardware> hardware)
    {
        Console.WriteLine("=== Milestone 1 checks ===");

        Check("cpu.load", SensorMap.Pick(
            hardware, HardwareType.Cpu, SensorType.Load, "CPU Total", "Total"));
        Check("cpu.tempC", SensorMap.Pick(
            hardware, HardwareType.Cpu, SensorType.Temperature,
            "CPU Package", "Package", "Core Average", "Core Max"));
        Check("cpu.clockMHz", SensorMap.Pick(
            hardware, HardwareType.Cpu, SensorType.Clock, "P-Core", "Core"));
        Check("cpu.powerW", SensorMap.Pick(
            hardware, HardwareType.Cpu, SensorType.Power, "CPU Package", "Package"));
        Check("gpu.load", SensorMap.Pick(
            hardware, HardwareType.GpuNvidia, SensorType.Load, "GPU Core", "Core"));
        Check("gpu.tempC", SensorMap.Pick(
            hardware, HardwareType.GpuNvidia, SensorType.Temperature, "GPU Core", "Core"));
        Check("gpu.vramUsedMB", SensorMap.Pick(
            hardware, HardwareType.GpuNvidia, SensorType.SmallData, "GPU Memory Used", "Memory Used"));
        Check("gpu.vramTotalMB", SensorMap.Pick(
            hardware, HardwareType.GpuNvidia, SensorType.SmallData, "GPU Memory Total", "Memory Total"));
        Check("gpu.powerW", SensorMap.Pick(
            hardware, HardwareType.GpuNvidia, SensorType.Power, "GPU Package", "Package"));
        Check("gpu.clockMHz", SensorMap.Pick(
            hardware, HardwareType.GpuNvidia, SensorType.Clock, "GPU Core", "Core"));
        Check("ram.usedMB", SensorMap.Pick(
            hardware, HardwareType.Memory, ["Total Memory"], SensorType.Data, "Memory Used"));
        Check("ram.availableMB", SensorMap.Pick(
            hardware, HardwareType.Memory, ["Total Memory"], SensorType.Data, "Memory Available"));

        int disks = hardware.Count(h => h.HardwareType == HardwareType.Storage);
        string diskStatus = disks > 0 ? "OK" : "MISSING";
        Console.WriteLine($"  {Pad("disks")} {Pad(diskStatus, 8)} {disks} storage device(s) detected");

        string gpuState = SensorMap.LooksAsleep(hardware) ? "asleep" : "active";
        Console.WriteLine($"  {Pad("gpu.state")} {Pad("-", 8)} {gpuState}");

        int nics = hardware.Count(h => h.HardwareType == HardwareType.Network);
        Console.WriteLine($"  {Pad("net")} {Pad("-", 8)} {nics} LHM network interface(s), most of them filter-driver");
        Console.WriteLine($"  {Pad("")} {Pad("", 8)} pseudo-interfaces; the sampler reads NetworkInterface");
        Console.WriteLine($"  {Pad("")} {Pad("", 8)} byte counters instead and filters them out");
    }

    private static void Check(string field, ISensor? sensor)
    {
        if (sensor is null)
        {
            Console.WriteLine(
                $"  {Pad(field)} {Pad("MISSING", 8)} no sensor of the right type on this machine");
            return;
        }

        string status = sensor.Value is null ? "NULL" : "OK";
        Console.WriteLine(
            $"  {Pad(field)} {Pad(status, 8)} {Format(sensor.Value)} {Unit(sensor)} " +
            $"from {sensor.Name} on {sensor.Hardware.Name}");
    }

    private static string Pad(string text, int width = 16) => text.PadRight(width);

    private static IEnumerable<string> Wrap(string text, int width)
    {
        var line = new List<string>();
        int length = 0;
        foreach (string word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.Count > 0 && length + 1 + word.Length > width)
            {
                yield return string.Join(' ', line);
                line.Clear();
                length = 0;
            }

            line.Add(word);
            length += (length == 0 ? 0 : 1) + word.Length;
        }

        if (line.Count > 0)
        {
            yield return string.Join(' ', line);
        }
    }

    private static void PrintHardware(IHardware hardware, int indent)
    {
        string pad = new(' ', indent * 2);

        Console.WriteLine();
        Console.WriteLine($"{pad}[{hardware.HardwareType}] {hardware.Name}");

        try
        {
            hardware.Update();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"{pad}  update failed: {ex.GetType().Name}: {ex.Message}");
            return;
        }

        IOrderedEnumerable<ISensor> sensors = hardware.Sensors
            .OrderBy(s => s.SensorType.ToString(), StringComparer.Ordinal)
            .ThenBy(s => s.Index);

        foreach (ISensor sensor in sensors)
        {
            Console.WriteLine(
                $"{pad}  {sensor.SensorType,-12} {sensor.Name,-32} {Format(sensor.Value),12}" +
                $" {Unit(sensor),-6}  {sensor.Identifier}");
        }

        if (!hardware.Sensors.Any())
        {
            Console.WriteLine($"{pad}  (no sensors)");
        }

        foreach (IHardware sub in hardware.SubHardware)
        {
            PrintHardware(sub, indent + 1);
        }
    }

    private static string Unit(ISensor sensor) =>
        Units.TryGetValue(sensor.SensorType.ToString(), out string? unit) ? unit : "";

    private static string Format(float? value) =>
        value is null || float.IsNaN(value.Value)
            ? "—"
            : value.Value.ToString("0.###", CultureInfo.InvariantCulture);
}
