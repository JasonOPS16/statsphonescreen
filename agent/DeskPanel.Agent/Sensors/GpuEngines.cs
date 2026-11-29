using System.Text;
using DeskPanel.Agent.Protocol;
using LibreHardwareMonitor.Hardware;

namespace DeskPanel.Agent.Sensors;

/// <summary>
/// Turns a GPU's load sensors into the per-engine list the protocol carries.
///
/// A GPU has no per-core telemetry to report — one graphics clock and three temperature
/// sensors cover 4608 cores — so engines are the real division of the hardware and the
/// nearest thing to <c>cpu.cores</c> that exists. A card reports what each engine is doing:
/// 3D, copy, video decode and encode, and so on.
///
/// Every engine is passed through, including the ones that are permanently idle on a desktop
/// machine. Deciding which are worth a row is the app's job.
/// </summary>
public static class GpuEngines
{
    /// <summary>
    /// Already published as <c>gpu.load</c>, so it would be a duplicate row rather than an
    /// engine of its own.
    /// </summary>
    private const string OverallLoad = "GPU Core";

    /// <summary>
    /// Prefixes a card puts on its sensor names that say where the number came from rather
    /// than which engine it describes. "D3D Video Encode" is the video encode engine.
    /// </summary>
    private static readonly string[] SourcePrefixes = ["D3D ", "GPU "];

    public static IReadOnlyList<GpuEngineSnap> Build(IEnumerable<IHardware> hardware)
    {
        List<(string Name, double? Load)> raw = [];

        foreach (IHardware device in hardware.Where(h => h.HardwareType == HardwareType.GpuNvidia))
        {
            foreach (ISensor sensor in device.Sensors.Where(s => s.SensorType == SensorType.Load))
            {
                if (string.Equals(sensor.Name, OverallLoad, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                raw.Add((Strip(sensor.Name), sensor.Value));
            }
        }

        return Number(raw);
    }

    /// <summary>
    /// Numbers engines a card reports several of, and leaves the rest alone.
    /// </summary>
    /// <remarks>
    /// This hardware reports six sensors all named "D3D Copy" and two named "D3D Security",
    /// which would otherwise arrive as six identical rows. Numbering is by the order the card
    /// lists them, the same positional matching the CPU core clocks already rely on, because
    /// nothing in the sensor distinguishes one copy engine from another.
    /// </remarks>
    public static IReadOnlyList<GpuEngineSnap> Number(IReadOnlyList<(string Name, double? Load)> raw)
    {
        Dictionary<string, int> totals = new(StringComparer.OrdinalIgnoreCase);
        foreach ((string name, double? _) in raw)
        {
            totals[name] = totals.GetValueOrDefault(name) + 1;
        }

        Dictionary<string, int> seen = new(StringComparer.OrdinalIgnoreCase);
        List<GpuEngineSnap> engines = new(raw.Count);

        foreach ((string name, double? load) in raw)
        {
            int index = seen.GetValueOrDefault(name) + 1;
            seen[name] = index;

            // A single engine of its kind keeps its plain name: "Video Encode", not
            // "Video Encode #1", which would imply a second one exists.
            string display = totals[name] > 1 ? $"{name} #{index}" : name;

            engines.Add(new GpuEngineSnap(display, Group(name), Readings.Percent(load)));
        }

        return engines;
    }

    /// <summary>Drops the prefix naming the source rather than the engine.</summary>
    public static string Strip(string sensorName)
    {
        string name = sensorName.Trim();

        foreach (string prefix in SourcePrefixes)
        {
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return name[prefix.Length..].Trim();
            }
        }

        return name;
    }

    /// <summary>
    /// The stable key every instance of one kind of engine shares, so a client can collapse
    /// six copy engines into one row without parsing display names.
    /// </summary>
    public static string Group(string strippedName)
    {
        StringBuilder key = new(strippedName.Length);
        bool pendingSeparator = false;

        foreach (char c in strippedName)
        {
            if (char.IsLetterOrDigit(c))
            {
                if (pendingSeparator && key.Length > 0)
                {
                    key.Append('-');
                }

                key.Append(char.ToLowerInvariant(c));
                pendingSeparator = false;
            }
            else
            {
                pendingSeparator = true;
            }
        }

        return key.Length > 0 ? key.ToString() : "engine";
    }
}
