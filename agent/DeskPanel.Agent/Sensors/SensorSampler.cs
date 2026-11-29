using System.Globalization;
using System.Text.RegularExpressions;
using DeskPanel.Agent.Platform;
using DeskPanel.Agent.Protocol;
using DeskPanel.Agent.Server;
using LibreHardwareMonitor.Hardware;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DeskPanel.Agent.Sensors;

/// <summary>
/// Reads the sensors once a second and publishes a snapshot.
///
/// Sampling is kept away from both the transport and the UI: this class knows nothing about
/// WebSockets or adb, and hands finished snapshots to <see cref="SnapshotHub"/>. That is what
/// lets a Wi-Fi listener be added later without touching any of this.
/// </summary>
public sealed partial class SensorSampler(SnapshotHub hub, ILogger<SensorSampler> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    private readonly Computer _computer = new()
    {
        IsCpuEnabled = true,
        IsGpuEnabled = true,
        IsMemoryEnabled = true,
        IsStorageEnabled = true,
        IsMotherboardEnabled = false,
        IsNetworkEnabled = false, // NetworkRates reads the real interfaces instead.
        IsBatteryEnabled = false,
    };

    private readonly NetworkRates _network = new();
    private readonly DiskSampler _disks = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _computer.Open();

        string? problem = KernelDriver.DiagnoseMissingCpuSensors();
        if (problem is not null)
        {
            logger.LogWarning("On-die CPU sensors unavailable: {Problem}", problem);
        }

        Refresh();
        hub.Hello = BuildHello();

        using var timer = new PeriodicTimer(Interval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    Refresh();
                    hub.Publish(BuildSnap());
                }
                catch (Exception ex)
                {
                    // One bad read must not end the sampler; the next tick usually succeeds.
                    logger.LogError(ex, "Sampling tick failed");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
        finally
        {
            _computer.Close();
        }
    }

    private void Refresh()
    {
        foreach (IHardware hardware in _computer.Hardware)
        {
            hardware.Update();
            foreach (IHardware sub in hardware.SubHardware)
            {
                sub.Update();
            }
        }
    }

    private Hello BuildHello()
    {
        IList<IHardware> hardware = _computer.Hardware;

        IHardware? cpu = hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu);
        IHardware? gpu = hardware.FirstOrDefault(h => h.HardwareType == HardwareType.GpuNvidia)
                      ?? hardware.FirstOrDefault(h => h.HardwareType == HardwareType.GpuAmd)
                      ?? hardware.FirstOrDefault(h => h.HardwareType == HardwareType.GpuIntel);

        double? vramTotal = SensorMap.Pick(
            hardware, HardwareType.GpuNvidia, SensorType.SmallData, "GPU Memory Total", "Memory Total")?.Value;

        return new Hello(
            Environment.MachineName,
            new CpuInfo(cpu?.Name, CountPhysicalCores(cpu), Environment.ProcessorCount),
            new GpuInfo(gpu?.Name, vramTotal),
            TotalRamMB(hardware),
            _disks.Names());
    }

    /// <summary>
    /// LHM exposes one Clock sensor per physical core — six P-cores and eight E-cores on the
    /// development host — so counting them avoids a WMI round trip. Null when the MSR driver
    /// is missing and no clock sensors exist, rather than a guess.
    /// </summary>
    private static int? CountPhysicalCores(IHardware? cpu)
    {
        if (cpu is null)
        {
            return null;
        }

        int clocks = cpu.Sensors.Count(
            s => s.SensorType == SensorType.Clock &&
                 s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase));

        return clocks > 0 ? clocks : null;
    }

    private static double? TotalRamMB(IEnumerable<IHardware> hardware)
    {
        // "Total Memory" is physical RAM; "Virtual Memory" includes the page file and would
        // report more than the machine has.
        double? usedGB = SensorMap.Pick(
            hardware, HardwareType.Memory, ["Total Memory"], SensorType.Data, "Memory Used")?.Value;
        double? freeGB = SensorMap.Pick(
            hardware, HardwareType.Memory, ["Total Memory"], SensorType.Data, "Memory Available")?.Value;

        return usedGB is null || freeGB is null ? null : Math.Round((usedGB.Value + freeGB.Value) * 1024);
    }

    private Snap BuildSnap()
    {
        IList<IHardware> hardware = _computer.Hardware;
        (double? downBps, double? upBps) = _network.Sample();

        return new Snap(
            DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            BuildCpu(hardware),
            BuildGpu(hardware),
            new RamSnap(UsedRamMB(hardware)),
            _disks.Sample(hardware),
            new NetSnap(downBps, upBps));
    }

    private static CpuSnap BuildCpu(IList<IHardware> hardware)
    {
        IHardware? cpu = hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu);

        List<double?> perCore = cpu is null
            ? []
            : cpu.Sensors
                .Where(s => s.SensorType == SensorType.Load &&
                            s.Name.StartsWith("CPU Core #", StringComparison.OrdinalIgnoreCase))
                .OrderBy(s => s.Index)
                .Select(s => Readings.Percent(s.Value))
                .ToList();

        return new CpuSnap(
            Readings.Percent(SensorMap.Pick(
                hardware, HardwareType.Cpu, SensorType.Load, "CPU Total", "Total")?.Value),
            perCore,
            BuildCores(cpu),
            SensorMap.Pick(
                hardware, HardwareType.Cpu, SensorType.Temperature,
                "CPU Package", "Package", "Core Average", "Core Max")?.Value,
            Readings.MaxClock(CoreClocks(cpu)),
            Readings.PowerOrNull(PackagePowerSensor(hardware)));
    }

    /// <summary>
    /// Every per-core clock, excluding the bus-speed sensor that also reports as a Clock.
    /// </summary>
    private static IEnumerable<double?> CoreClocks(IHardware? cpu) =>
        cpu is null
            ? []
            : cpu.Sensors
                .Where(s => s.SensorType == SensorType.Clock &&
                            s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase))
                .Select(s => (double?)s.Value);

    /// <summary>
    /// One entry per physical core, pairing each core's clock with the temperature sensor of
    /// the same name.
    ///
    /// Matching on the exact name matters: alongside "P-Core #1" the CPU also reports
    /// "P-Core #1 Distance to TjMax", which a prefix match would pick up and publish as the
    /// core's temperature.
    /// </summary>
    private static IReadOnlyList<CoreSnap> BuildCores(IHardware? cpu)
    {
        if (cpu is null)
        {
            return [];
        }

        Dictionary<string, ISensor> temperatures = cpu.Sensors
            .Where(s => s.SensorType == SensorType.Temperature)
            .GroupBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        Dictionary<int, double> loads = CoreLoads(cpu);

        List<ISensor> clocks = cpu.Sensors
            .Where(s => s.SensorType == SensorType.Clock &&
                        s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase))
            .OrderBy(s => s.Index)
            .ToList();

        // Clock sensors are named by core type ("P-Core #1", "E-Core #1") while load sensors
        // are numbered straight through ("CPU Core #1" ... "CPU Core #14"), so the two cannot
        // be matched by name. They are reported in the same order, so position is the link:
        // the nth clock belongs to CPU Core #n.
        return clocks
            .Select((clock, index) => new CoreSnap(
                clock.Name,
                loads.TryGetValue(index + 1, out double load) ? Readings.Percent(load) : null,
                clock.Value,
                temperatures.TryGetValue(clock.Name, out ISensor? temp) ? temp.Value : null))
            .ToList();
    }

    /// <summary>
    /// Load per physical core, as the mean of that core's threads.
    ///
    /// A hyper-threaded core reports two logical processors. Averaging them keeps the per-core
    /// figures summing to the package load the way <c>cpu.load</c> does; taking the higher
    /// thread instead would make a half-busy core read as a fully loaded one.
    /// </summary>
    private static Dictionary<int, double> CoreLoads(IHardware cpu)
    {
        var threads = new Dictionary<int, List<double>>();

        foreach (ISensor sensor in cpu.Sensors.Where(s => s.SensorType == SensorType.Load))
        {
            Match match = CoreLoadName().Match(sensor.Name);
            if (!match.Success || sensor.Value is not float value)
            {
                continue;
            }

            int core = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            if (!threads.TryGetValue(core, out List<double>? list))
            {
                list = [];
                threads[core] = list;
            }

            list.Add(value);
        }

        return threads.ToDictionary(pair => pair.Key, pair => pair.Value.Average());
    }

    /// <summary>
    /// Matches "CPU Core #3" and "CPU Core #3 Thread #2", but not "CPU Core Max" or
    /// "CPU Total", which are summaries rather than cores.
    /// </summary>
    [GeneratedRegex(@"^CPU Core #(\d+)(?: Thread #\d+)?$", RegexOptions.IgnoreCase)]
    private static partial Regex CoreLoadName();

    private static double? PackagePowerSensor(IEnumerable<IHardware> hardware) =>
        SensorMap.Pick(hardware, HardwareType.Cpu, SensorType.Power, "CPU Package", "Package")?.Value;

    /// <summary>
    /// Opened the first time the GPU is seen awake, never before.
    ///
    /// Initialising NVML touches the adapter, and waking a parked dGPU to ask what its power
    /// limit is would undo the whole reason this agent checks for sleep in the first place.
    /// </summary>
    private NvidiaLimits? _gpuLimits;

    private GpuSnap BuildGpu(IList<IHardware> hardware)
    {
        if (!hardware.Any(h => h.HardwareType == HardwareType.GpuNvidia) ||
            SensorMap.LooksAsleep(hardware))
        {
            return GpuSnap.Asleep();
        }

        _gpuLimits ??= NvidiaLimits.Open();
        GpuLimits limits = _gpuLimits.Read();

        return GpuSnap.Active(
            Readings.Percent(SensorMap.Pick(
                hardware, HardwareType.GpuNvidia, SensorType.Load, "GPU Core", "Core")?.Value),
            SensorMap.Pick(
                hardware, HardwareType.GpuNvidia, SensorType.Temperature, "GPU Core", "Core")?.Value,
            SensorMap.Pick(
                hardware, HardwareType.GpuNvidia, SensorType.SmallData, "GPU Memory Used", "Memory Used")?.Value,
            Readings.PlausiblePower(
                SensorMap.Pick(
                    hardware, HardwareType.GpuNvidia, SensorType.Power, "GPU Package", "Package")?.Value,
                limits.MaxPowerW),
            SensorMap.Pick(
                hardware, HardwareType.GpuNvidia, SensorType.Clock, "GPU Core", "Core")?.Value,
            limits.PowerLimitW,
            limits.TempLimitC,
            SensorMap.Pick(
                hardware, HardwareType.GpuNvidia, SensorType.Temperature, "GPU Hot Spot", "Hot Spot")?.Value,
            SensorMap.Pick(
                hardware, HardwareType.GpuNvidia, SensorType.Temperature,
                "GPU Memory Junction", "Memory Junction")?.Value,
            GpuEngines.Build(hardware));
    }

    /// <summary>Closes NVML if it was ever opened.</summary>
    public override void Dispose()
    {
        _gpuLimits?.Dispose();
        _gpuLimits = null;
        base.Dispose();
    }

    private static double? UsedRamMB(IEnumerable<IHardware> hardware)
    {
        double? usedGB = SensorMap.Pick(
            hardware, HardwareType.Memory, ["Total Memory"], SensorType.Data, "Memory Used")?.Value;

        return usedGB is null ? null : Math.Round(usedGB.Value * 1024);
    }
}
