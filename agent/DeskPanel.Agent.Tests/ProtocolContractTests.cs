using System.Text.Json;
using DeskPanel.Agent.Protocol;
using DeskPanel.Agent.Sensors;
using Json.Schema;

namespace DeskPanel.Agent.Tests;

/// <summary>
/// Validates what the agent actually puts on the wire against
/// <c>shared/snapshot.schema.json</c>, the file both sides are written to. A serializer change
/// that renames or drops a field fails here rather than on the phone.
/// </summary>
public class ProtocolContractTests
{
    private static readonly JsonSchema Schema = JsonSchema.FromFile(
        Path.Combine(AppContext.BaseDirectory, "shared", "snapshot.schema.json"));

    private static readonly EvaluationOptions Options = new()
    {
        OutputFormat = OutputFormat.List,
        RequireFormatValidation = true,
    };

    private static EvaluationResults Evaluate(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return Schema.Evaluate(document.RootElement, Options);
    }

    private static void AssertValid(string json)
    {
        EvaluationResults results = Evaluate(json);
        if (results.IsValid)
        {
            return;
        }

        string detail = string.Join(
            Environment.NewLine,
            results.Details
                .Where(d => d.Errors is { Count: > 0 })
                .SelectMany(d => d.Errors!.Select(e => $"  {d.InstanceLocation}: {e.Value}")));

        Assert.Fail(
            $"Message does not satisfy the shared schema:{Environment.NewLine}{detail}{Environment.NewLine}{json}");
    }

    private static void AssertInvalid(string json) =>
        Assert.False(Evaluate(json).IsValid, $"Schema accepted a message it should reject: {json}");

    private static Snap SampleSnap(GpuSnap gpu, CpuSnap? cpu = null) =>
        new(
            T: 1764380000,
            Cpu: cpu ?? new CpuSnap(
                15.22,
                [26.47, 0, 25],
                [new CoreSnap("P-Core #1", 62.5, 3723.775, 88), new CoreSnap("E-Core #1", 11.0, 2800, 81)],
                88,
                3723.775,
                37.213),
            Gpu: gpu,
            Ram: new RamSnap(13812),
            Disks: [new DiskSnap("C:", 0, 120000, 71)],
            Net: new NetSnap(840000, 52000));

    [Fact]
    public void Hello_matches_the_schema()
    {
        var hello = new Hello(
            "JASONS-LAPTOP",
            new CpuInfo("13th Gen Intel Core i7-13800H", 14, 20),
            new GpuInfo("NVIDIA GeForce RTX 4070 Laptop GPU", 8188),
            15641,
            ["C:", "D:"]);

        AssertValid(ProtocolJson.Serialize(hello));
    }

    [Fact]
    public void Hello_carries_the_protocol_version()
    {
        var hello = new Hello("HOST", new CpuInfo(null, null, null), new GpuInfo(null, null), null, []);

        using JsonDocument doc = JsonDocument.Parse(ProtocolJson.Serialize(hello));

        Assert.Equal("hello", doc.RootElement.GetProperty("type").GetString());
        Assert.Equal(ProtocolVersion.Current, doc.RootElement.GetProperty("v").GetInt32());
    }

    [Fact]
    public void Snap_with_an_active_gpu_matches_the_schema()
    {
        AssertValid(ProtocolJson.Serialize(
            SampleSnap(GpuSnap.Active(41, 58, 2100, 45, 1800))));
    }

    [Fact]
    public void Snap_with_a_parked_gpu_matches_the_schema()
    {
        AssertValid(ProtocolJson.Serialize(SampleSnap(GpuSnap.Asleep())));
    }

    [Fact]
    public void A_parked_gpu_reports_nulls_and_never_zeroes()
    {
        // Zeroes would be indistinguishable from a GPU that is awake and idle.
        using JsonDocument doc = JsonDocument.Parse(
            ProtocolJson.Serialize(SampleSnap(GpuSnap.Asleep())));

        JsonElement gpu = doc.RootElement.GetProperty("gpu");
        Assert.Equal("asleep", gpu.GetProperty("state").GetString());
        foreach (string field in new[] { "load", "tempC", "vramUsedMB", "powerW", "clockMHz" })
        {
            Assert.Equal(JsonValueKind.Null, gpu.GetProperty(field).ValueKind);
        }
    }

    [Fact]
    public void A_fully_degraded_host_still_produces_a_valid_snap()
    {
        // No MSR driver, no disks, first network sample: everything optional is null.
        var snap = new Snap(
            T: 1764380180,
            Cpu: new CpuSnap(15.22, [], [], null, null, null),
            Gpu: GpuSnap.Asleep(),
            Ram: new RamSnap(null),
            Disks: [],
            Net: new NetSnap(null, null));

        AssertValid(ProtocolJson.Serialize(snap));
    }

    [Fact]
    public void Zero_cpu_package_power_is_rejected_by_the_contract()
    {
        // This is the milestone 1 trap: without the driver the sensor reads a plausible 0 W.
        // Readings.PowerOrNull exists to stop it reaching the wire, and the schema is the
        // backstop that makes a regression loud.
        var snap = SampleSnap(
            GpuSnap.Active(41, 58, 2100, 45, 1800),
            new CpuSnap(15.22, [], [], 88, 3723.775, 0));

        AssertInvalid(ProtocolJson.Serialize(snap));
    }

    [Fact]
    public void The_sampler_turns_an_unreadable_zero_watt_reading_into_null()
    {
        Assert.Null(Readings.PowerOrNull(0));
        Assert.Null(Readings.PowerOrNull(null));
        Assert.Equal(37.213, Readings.PowerOrNull(37.213));
    }

    [Theory]
    [InlineData(-5, 0)]
    [InlineData(0, 0)]
    [InlineData(42.5, 42.5)]
    [InlineData(100, 100)]
    [InlineData(100.4, 100)]
    public void Loads_are_clamped_into_the_range_the_contract_allows(double raw, double expected)
    {
        Assert.Equal(expected, Readings.Percent(raw));
    }

    [Fact]
    public void Per_core_detail_matches_the_schema()
    {
        string json = ProtocolJson.Serialize(SampleSnap(GpuSnap.Active(41, 58, 2100, 45, 1800)));

        AssertValid(json);

        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement cores = doc.RootElement.GetProperty("cpu").GetProperty("cores");
        Assert.Equal(2, cores.GetArrayLength());
        Assert.Equal("P-Core #1", cores[0].GetProperty("name").GetString());

        // No per-core power: the package figure is the only measured one, and splitting it
        // would publish a number nothing reported.
        Assert.False(cores[0].TryGetProperty("powerW", out _));
    }

    [Fact]
    public void A_machine_without_the_msr_driver_reports_no_cores_rather_than_fabricated_ones()
    {
        var snap = SampleSnap(
            GpuSnap.Active(41, 58, 2100, 45, 1800),
            new CpuSnap(15.22, [], [], null, null, null));

        AssertValid(ProtocolJson.Serialize(snap));
    }

    [Fact]
    public void Package_clock_is_the_fastest_core_not_an_arbitrary_one()
    {
        // Sampling one core reported 1.4 GHz on an idle tick and 4.9 GHz on the next, because
        // the scheduler had moved work off it. The highest core is the stable, honest answer.
        Assert.Equal(4931.0, Readings.MaxClock([1408.0, 4931.0, 900.0]));
    }

    [Fact]
    public void Package_clock_ignores_cores_that_report_nothing()
    {
        Assert.Equal(3200.0, Readings.MaxClock([null, 3200.0, null]));
        Assert.Null(Readings.MaxClock([null, null]));
        Assert.Null(Readings.MaxClock([]));
    }

    [Fact]
    public void Every_committed_sample_message_still_matches_the_schema()
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "shared", "sample-snapshots");
        string[] samples = Directory.GetFiles(directory, "*.json");

        Assert.NotEmpty(samples);
        foreach (string sample in samples)
        {
            AssertValid(File.ReadAllText(sample));
        }
    }
}
