using LibreHardwareMonitor.Hardware;

namespace DeskPanel.Agent.Sensors;

/// <summary>
/// Picks a sensor for a protocol field.
///
/// Sensor names differ between laptops, so nothing here keys off a single fixed name.
/// A field is narrowed by hardware type and sensor type first; where that still leaves
/// several candidates — a GPU exposes core, hot-spot and memory-junction temperatures —
/// an ordered list of role hints breaks the tie, and the first sensor of the right type is
/// used when no hint matches. An unfamiliar machine then yields a plausible reading instead
/// of nothing.
/// </summary>
internal static class SensorMap
{
    public static ISensor? Pick(
        IEnumerable<IHardware> hardware,
        HardwareType hardwareType,
        SensorType sensorType,
        params string[] roleHints) =>
        Pick(hardware, hardwareType, [], sensorType, roleHints);

    /// <param name="hardwareHints">
    /// Ordered preference between several devices of the same type. LHM reports both
    /// "Total Memory" (physical RAM) and "Virtual Memory" (the page file included) as
    /// <see cref="HardwareType.Memory"/>, and the protocol means the physical one, so the
    /// right device has to be chosen before the right sensor on it.
    /// </param>
    public static ISensor? Pick(
        IEnumerable<IHardware> hardware,
        HardwareType hardwareType,
        string[] hardwareHints,
        SensorType sensorType,
        params string[] roleHints)
    {
        List<IHardware> devices = hardware.Where(h => h.HardwareType == hardwareType).ToList();
        if (devices.Count == 0)
        {
            return null;
        }

        foreach (string hint in hardwareHints)
        {
            List<IHardware> preferred = devices
                .Where(h => h.Name.Contains(hint, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (preferred.Count > 0)
            {
                devices = preferred;
                break;
            }
        }

        List<ISensor> candidates = devices
            .SelectMany(h => h.Sensors)
            .Where(s => s.SensorType == sensorType)
            .ToList();

        if (candidates.Count == 0)
        {
            return null;
        }

        foreach (string hint in roleHints)
        {
            ISensor? match = candidates.FirstOrDefault(
                s => s.Name.Contains(hint, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return match;
            }
        }

        return candidates[0];
    }

    /// <summary>
    /// Whether the discrete GPU is answering at all.
    ///
    /// The plan assumed a parked GPU's power state could be read from the PnP property store
    /// and the poll skipped. That property is not populated for display adapters here, so the
    /// state is inferred from the readings instead: an adapter reporting no load, no
    /// temperature and no power is published as "asleep" rather than as a row of zeroes,
    /// which would be indistinguishable from a genuinely idle GPU.
    /// </summary>
    public static bool LooksAsleep(IEnumerable<IHardware> hardware)
    {
        List<IHardware> gpus = hardware
            .Where(h => h.HardwareType == HardwareType.GpuNvidia)
            .ToList();

        if (gpus.Count == 0)
        {
            return false;
        }

        ISensor? load = Pick(gpus, HardwareType.GpuNvidia, SensorType.Load, "GPU Core", "Core");
        ISensor? temp = Pick(gpus, HardwareType.GpuNvidia, SensorType.Temperature, "GPU Core", "Core");
        ISensor? power = Pick(gpus, HardwareType.GpuNvidia, SensorType.Power, "Package", "GPU");

        return load?.Value is null && temp?.Value is null && power?.Value is null;
    }
}
