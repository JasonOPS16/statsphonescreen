using DeskPanel.Agent.Protocol;
using DeskPanel.Agent.Sensors;

namespace DeskPanel.Agent.Tests;

public class GpuEnginesTests
{
    [Theory]
    [InlineData("D3D Video Encode", "Video Encode")]
    [InlineData("GPU Memory Controller", "Memory Controller")]
    [InlineData("D3D 3D", "3D")]
    [InlineData("Compute", "Compute")]
    public void StripRemovesTheSourcePrefixAndNotTheEngineName(string sensor, string expected) =>
        Assert.Equal(expected, GpuEngines.Strip(sensor));

    [Theory]
    [InlineData("Video Encode", "video-encode")]
    [InlineData("3D", "3d")]
    [InlineData("Security_1", "security-1")]
    [InlineData("Optical Flow Accelerator 0", "optical-flow-accelerator-0")]
    public void GroupIsAStableKeyPerKindOfEngine(string name, string expected) =>
        Assert.Equal(expected, GpuEngines.Group(name));

    [Fact]
    public void RepeatedEnginesAreNumberedInTheOrderTheCardListsThem()
    {
        // This card reports six sensors all named "D3D Copy". Nothing distinguishes them, so
        // position is the only thing available to tell them apart.
        IReadOnlyList<GpuEngineSnap> engines = GpuEngines.Number(
            [("Copy", 1.0), ("Copy", 2.0), ("Copy", 3.0)]);

        Assert.Equal(["Copy #1", "Copy #2", "Copy #3"], engines.Select(e => e.Name));
        Assert.Equal([1.0, 2.0, 3.0], engines.Select(e => e.Load));
    }

    [Fact]
    public void RepeatedEnginesShareOneGroupSoAClientCanCollapseThem()
    {
        IReadOnlyList<GpuEngineSnap> engines = GpuEngines.Number([("Copy", 0.0), ("Copy", 0.0)]);

        Assert.All(engines, e => Assert.Equal("copy", e.Group));
    }

    [Fact]
    public void ASingleEngineKeepsItsPlainName()
    {
        // "Video Encode #1" would imply a second one exists.
        IReadOnlyList<GpuEngineSnap> engines = GpuEngines.Number([("Video Encode", 12.0)]);

        Assert.Equal("Video Encode", engines.Single().Name);
    }

    [Fact]
    public void AnUnreadableEngineReportsNullRatherThanZero()
    {
        IReadOnlyList<GpuEngineSnap> engines = GpuEngines.Number([("Video Decode", null)]);

        Assert.Null(engines.Single().Load);
    }

    [Fact]
    public void LoadsAreClampedToTheRangeTheSchemaAllows()
    {
        IReadOnlyList<GpuEngineSnap> engines = GpuEngines.Number([("3D", 100.4)]);

        Assert.Equal(100, engines.Single().Load);
    }

    [Fact]
    public void AParkedCardReportsNoEngines()
    {
        // Not a list of zeroes, which would read as a card that is awake with nothing to do.
        Assert.Empty(GpuSnap.Asleep().Engines);
    }
}
