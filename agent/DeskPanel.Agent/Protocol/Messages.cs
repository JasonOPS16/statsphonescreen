using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeskPanel.Agent.Protocol;

/// <summary>
/// The wire format, as defined by <c>shared/protocol.md</c> and
/// <c>shared/snapshot.schema.json</c>. Those two files are the contract; change them first.
///
/// Every measurement is nullable. A null means the sensor does not exist on this machine, the
/// driver needed to read it is unavailable, or a rate has nothing to difference against yet.
/// It never means zero.
/// </summary>
public static class ProtocolVersion
{
    public const int Current = 1;
}

public sealed record CpuInfo(
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("cores")] int? Cores,
    [property: JsonPropertyName("threads")] int? Threads);

public sealed record GpuInfo(
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("vramTotalMB")] double? VramTotalMB);

public sealed record Hello(
    [property: JsonPropertyName("host")] string Host,
    [property: JsonPropertyName("cpu")] CpuInfo Cpu,
    [property: JsonPropertyName("gpu")] GpuInfo Gpu,
    [property: JsonPropertyName("ramTotalMB")] double? RamTotalMB,
    [property: JsonPropertyName("disks")] IReadOnlyList<string> Disks)
{
    [JsonPropertyName("type")]
    public string Type => "hello";

    [JsonPropertyName("v")]
    public int V => ProtocolVersion.Current;
}

/// <summary>
/// One physical core.
///
/// There is no power here on purpose: this hardware reports power for the whole package only,
/// and a package figure divided by core count would look measured without being so.
/// </summary>
public sealed record CoreSnap(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("load")] double? Load,
    [property: JsonPropertyName("clockMHz")] double? ClockMHz,
    [property: JsonPropertyName("tempC")] double? TempC);

public sealed record CpuSnap(
    [property: JsonPropertyName("load")] double? Load,
    [property: JsonPropertyName("perCore")] IReadOnlyList<double?> PerCore,
    [property: JsonPropertyName("cores")] IReadOnlyList<CoreSnap> Cores,
    [property: JsonPropertyName("tempC")] double? TempC,
    [property: JsonPropertyName("clockMHz")] double? ClockMHz,
    [property: JsonPropertyName("powerW")] double? PowerW);

/// <summary>
/// One GPU engine's utilisation: what the card is busy doing, rather than how busy it is.
/// </summary>
/// <param name="Name">Display name, numbered when the card reports several of a kind.</param>
/// <param name="Group">Shared by every instance of one kind, so a client can collapse them.</param>
public sealed record GpuEngineSnap(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("group")] string Group,
    [property: JsonPropertyName("load")] double? Load);

/// <summary>
/// A GPU that has parked reports <see cref="GpuState.Asleep"/> and null for everything else.
/// Zeroes would be indistinguishable from a GPU that is awake and idle, so
/// <see cref="GpuSnap.Asleep"/> is the only way to build one.
/// </summary>
public sealed record GpuSnap
{
    private GpuSnap(
        string state,
        double? load,
        double? tempC,
        double? vramUsedMB,
        double? powerW,
        double? clockMHz,
        double? powerLimitW,
        double? tempLimitC,
        double? hotSpotTempC,
        double? memoryJunctionTempC,
        IReadOnlyList<GpuEngineSnap> engines)
    {
        State = state;
        Load = load;
        TempC = tempC;
        VramUsedMB = vramUsedMB;
        PowerW = powerW;
        ClockMHz = clockMHz;
        PowerLimitW = powerLimitW;
        TempLimitC = tempLimitC;
        HotSpotTempC = hotSpotTempC;
        MemoryJunctionTempC = memoryJunctionTempC;
        Engines = engines;
    }

    [JsonPropertyName("state")] public string State { get; }

    [JsonPropertyName("load")] public double? Load { get; }

    [JsonPropertyName("tempC")] public double? TempC { get; }

    [JsonPropertyName("vramUsedMB")] public double? VramUsedMB { get; }

    [JsonPropertyName("powerW")] public double? PowerW { get; }

    [JsonPropertyName("clockMHz")] public double? ClockMHz { get; }

    /// <summary>
    /// The ceiling the driver is enforcing right now, or null if it does not report one.
    /// A limit rather than a measurement, and never guessed: a client scales a gauge against
    /// this, and a plausible figure for the card would look identical on screen to a real one.
    /// </summary>
    [JsonPropertyName("powerLimitW")] public double? PowerLimitW { get; }

    /// <summary>The temperature at which the driver says this card throttles, or null.</summary>
    [JsonPropertyName("tempLimitC")] public double? TempLimitC { get; }

    /// <summary>Hottest point on the die, which reads above <see cref="TempC"/>.</summary>
    [JsonPropertyName("hotSpotTempC")] public double? HotSpotTempC { get; }

    /// <summary>VRAM junction temperature, usually the hottest sensor on a laptop card.</summary>
    [JsonPropertyName("memoryJunctionTempC")] public double? MemoryJunctionTempC { get; }

    /// <summary>
    /// Every engine the card reports, unfiltered and in its own order. A GPU exposes nothing
    /// per core, so this is the closest equivalent to <c>cpu.cores</c> that the hardware has.
    /// </summary>
    [JsonPropertyName("engines")] public IReadOnlyList<GpuEngineSnap> Engines { get; }

    public static GpuSnap Active(
        double? load,
        double? tempC,
        double? vramUsedMB,
        double? powerW,
        double? clockMHz,
        double? powerLimitW = null,
        double? tempLimitC = null,
        double? hotSpotTempC = null,
        double? memoryJunctionTempC = null,
        IReadOnlyList<GpuEngineSnap>? engines = null) =>
        new("active", load, tempC, vramUsedMB, powerW, clockMHz, powerLimitW, tempLimitC,
            hotSpotTempC, memoryJunctionTempC, engines ?? []);

    /// <summary>
    /// A parked card reports no engines rather than a list of zeroes, which would be
    /// indistinguishable from a card that is awake with nothing to do.
    /// </summary>
    public static GpuSnap Asleep() =>
        new("asleep", null, null, null, null, null, null, null, null, null, []);
}

public sealed record DiskSnap(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("readBps")] double? ReadBps,
    [property: JsonPropertyName("writeBps")] double? WriteBps,
    [property: JsonPropertyName("usedPct")] double? UsedPct);

public sealed record RamSnap(
    [property: JsonPropertyName("usedMB")] double? UsedMB);

public sealed record NetSnap(
    [property: JsonPropertyName("downBps")] double? DownBps,
    [property: JsonPropertyName("upBps")] double? UpBps);

public sealed record Snap(
    [property: JsonPropertyName("t")] long T,
    [property: JsonPropertyName("cpu")] CpuSnap Cpu,
    [property: JsonPropertyName("gpu")] GpuSnap Gpu,
    [property: JsonPropertyName("ram")] RamSnap Ram,
    [property: JsonPropertyName("disks")] IReadOnlyList<DiskSnap> Disks,
    [property: JsonPropertyName("net")] NetSnap Net)
{
    [JsonPropertyName("type")]
    public string Type => "snap";
}

/// <summary>
/// Source-generated serialization: no reflection at runtime, and the shape is fixed at build
/// time so a trimmed single-file publish cannot silently drop a property.
/// </summary>
[JsonSourceGenerationOptions(
    DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    NumberHandling = JsonNumberHandling.Strict)]
[JsonSerializable(typeof(Hello))]
[JsonSerializable(typeof(Snap))]
public sealed partial class ProtocolJson : JsonSerializerContext
{
    public static string Serialize(Hello hello) =>
        JsonSerializer.Serialize(hello, Default.Hello);

    public static string Serialize(Snap snap) =>
        JsonSerializer.Serialize(snap, Default.Snap);
}
