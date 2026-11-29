using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DeskPanel.Agent.Sensors;

/// <summary>What the driver says this card will hold itself to. Any field may be null.</summary>
/// <param name="PowerLimitW">The enforced power ceiling, in watts.</param>
/// <param name="TempLimitC">The temperature at which the card begins to throttle.</param>
/// <param name="MaxPowerW">
/// The highest ceiling the card can be configured to, which is a bound on what it can
/// physically draw. Not published: it exists so an impossible sensor reading can be rejected.
/// </param>
public readonly record struct GpuLimits(double? PowerLimitW, double? TempLimitC, double? MaxPowerW)
{
    public static readonly GpuLimits None = new(null, null, null);

    public bool Any => PowerLimitW is not null || TempLimitC is not null;
}

/// <summary>
/// Reads the NVIDIA driver's own power and thermal ceilings through NVML.
///
/// LibreHardwareMonitor reports 34 sensors on an RTX 4070 Laptop and not one of them is a
/// limit, so a gauge drawn from LHM alone has nothing real to scale against. NVML has them,
/// and <c>nvml.dll</c> ships with the driver, so no extra dependency is involved.
///
/// Deliberately a library call rather than shelling out to <c>nvidia-smi</c>: this agent does
/// not launch processes, and the CLI's output is text that NVIDIA has already begun
/// deprecating fields in.
///
/// Everything here fails soft. A machine with an AMD or Intel card has no nvml.dll, an older
/// driver may not export a given entry point, and laptop GPUs return NOT_SUPPORTED for calls
/// that work on desktop cards — all of which produce nulls rather than an exception, because
/// "this driver does not report a limit" is an ordinary answer, not an error.
/// </summary>
internal sealed class NvidiaLimits : IDisposable
{
    /// <summary>NVML_SUCCESS. Every other code means "no value", including NOT_SUPPORTED (3).</summary>
    private const int Success = 0;

    /// <summary>NVML_TEMPERATURE_THRESHOLD_SLOWDOWN: where the driver starts throttling.</summary>
    /// <remarks>
    /// Chosen over SHUTDOWN (100 °C) and GPU_MAX (105 °C) because those are protection trips,
    /// not an operating ceiling: a gauge scaled to them would read two thirds full on a card
    /// that is already throttling. Note this is still not the temperature the cooling system
    /// aims for — a 4070 Laptop targets 84 °C but does not slow down until 97 °C.
    /// </remarks>
    private const int ThresholdSlowdown = 1;

    /// <summary>
    /// How long a reading is trusted before being taken again.
    ///
    /// The enforced limit is live state, not a constant: this laptop reported 95 W on mains
    /// and the figure moves as the firmware shifts budget between the CPU and the GPU. It is
    /// not re-read every second either, because each call touches the driver and the point of
    /// the sampler is to stay cheap.
    /// </summary>
    private static readonly TimeSpan RefreshAfter = TimeSpan.FromSeconds(30);

    private readonly bool _available;
    private readonly IntPtr _device;
    private readonly Stopwatch _age = new();

    private GpuLimits _cached = GpuLimits.None;
    private bool _read;
    private bool _disposed;

    private NvidiaLimits(bool available, IntPtr device)
    {
        _available = available;
        _device = device;
    }

    /// <summary>
    /// Opens NVML, or returns an instance that reports nothing if it is unavailable.
    /// </summary>
    /// <remarks>
    /// Only call this once the GPU is known to be awake. Initialising NVML touches the
    /// adapter, and the point of the sleep detection elsewhere in this agent is to leave a
    /// parked GPU alone.
    /// </remarks>
    public static NvidiaLimits Open()
    {
        try
        {
            if (Init() != Success)
            {
                return new NvidiaLimits(false, IntPtr.Zero);
            }
        }
        catch (DllNotFoundException)
        {
            // No NVIDIA driver on this machine. Expected, not a problem.
            return new NvidiaLimits(false, IntPtr.Zero);
        }
        catch (EntryPointNotFoundException)
        {
            return new NvidiaLimits(false, IntPtr.Zero);
        }

        // Index 0: this agent reports a single GPU, and the discrete card is the one NVML
        // enumerates. A machine with two NVIDIA cards would need matching by name, which is
        // not a configuration this hardware can produce.
        if (GetHandleByIndex(0, out IntPtr device) != Success)
        {
            Shutdown();
            return new NvidiaLimits(false, IntPtr.Zero);
        }

        return new NvidiaLimits(true, device);
    }

    /// <summary>
    /// The current limits, re-read at most every <see cref="RefreshAfter"/>.
    /// </summary>
    public GpuLimits Read()
    {
        if (!_available || _disposed)
        {
            return GpuLimits.None;
        }

        if (_read && _age.Elapsed < RefreshAfter)
        {
            return _cached;
        }

        _cached = new GpuLimits(ReadPowerLimitW(), ReadTempLimitC(), ReadMaxPowerW());
        _read = true;
        _age.Restart();
        return _cached;
    }

    private double? ReadPowerLimitW()
    {
        try
        {
            // The enforced limit, which is what the card actually holds itself to. The plain
            // management limit returns NOT_SUPPORTED on this laptop GPU, and the default
            // limit (80 W here) is lower than the enforced one (95 W), so a gauge scaled to
            // the default would peg itself while the card was still within its budget.
            if (GetEnforcedPowerLimit(_device, out uint milliwatts) == Success && milliwatts > 0)
            {
                return milliwatts / 1000.0;
            }
        }
        catch (EntryPointNotFoundException)
        {
            // An older driver without this export. Nothing to report, which is the honest answer.
        }

        return null;
    }

    /// <summary>
    /// The upper end of the configurable power range: 115 W on this card. Used only to throw
    /// out readings the hardware could not have produced, never shown.
    /// </summary>
    private double? ReadMaxPowerW()
    {
        try
        {
            if (GetPowerLimitConstraints(_device, out uint _, out uint maxMilliwatts) == Success &&
                maxMilliwatts > 0)
            {
                return maxMilliwatts / 1000.0;
            }
        }
        catch (EntryPointNotFoundException)
        {
        }

        return null;
    }

    private double? ReadTempLimitC()
    {
        try
        {
            if (GetTemperatureThreshold(_device, ThresholdSlowdown, out uint degrees) == Success && degrees > 0)
            {
                return degrees;
            }
        }
        catch (EntryPointNotFoundException)
        {
        }

        return null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (!_available)
        {
            return;
        }

        try
        {
            Shutdown();
        }
        catch (DllNotFoundException)
        {
        }
        catch (EntryPointNotFoundException)
        {
        }
    }

    [DllImport("nvml.dll", EntryPoint = "nvmlInit_v2")]
    private static extern int Init();

    [DllImport("nvml.dll", EntryPoint = "nvmlShutdown")]
    private static extern int Shutdown();

    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetHandleByIndex_v2")]
    private static extern int GetHandleByIndex(uint index, out IntPtr device);

    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetEnforcedPowerLimit")]
    private static extern int GetEnforcedPowerLimit(IntPtr device, out uint milliwatts);

    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetPowerManagementLimitConstraints")]
    private static extern int GetPowerLimitConstraints(IntPtr device, out uint minMilliwatts, out uint maxMilliwatts);

    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetTemperatureThreshold")]
    private static extern int GetTemperatureThreshold(IntPtr device, int threshold, out uint degrees);
}
