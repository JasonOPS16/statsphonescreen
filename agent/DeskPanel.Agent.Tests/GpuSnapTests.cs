using DeskPanel.Agent.Protocol;

namespace DeskPanel.Agent.Tests;

public class GpuSnapTests
{
    [Fact]
    public void AsleepReportsNoLimits()
    {
        GpuSnap snap = GpuSnap.Asleep();

        // A parked card is not being asked anything, so its ceilings are as unknown as its
        // temperature. Reporting the last known limit here would be a figure with no
        // measurement behind it at the moment it was sent.
        Assert.Null(snap.PowerLimitW);
        Assert.Null(snap.TempLimitC);
    }

    [Fact]
    public void ActiveCarriesLimitsWhenTheDriverReportsThem()
    {
        GpuSnap snap = GpuSnap.Active(
            load: 41, tempC: 58, vramUsedMB: 2100, powerW: 45, clockMHz: 1800,
            powerLimitW: 95, tempLimitC: 97);

        Assert.Equal(95, snap.PowerLimitW);
        Assert.Equal(97, snap.TempLimitC);
    }

    [Fact]
    public void ActiveWithoutLimitsReportsNullRatherThanAGuess()
    {
        // The AMD/Intel case, and NVIDIA drivers too old to export the entry point. A client
        // scaling a gauge must be able to tell "no ceiling reported" from a real one.
        GpuSnap snap = GpuSnap.Active(
            load: 41, tempC: 58, vramUsedMB: 2100, powerW: 45, clockMHz: 1800);

        Assert.Null(snap.PowerLimitW);
        Assert.Null(snap.TempLimitC);
    }
}
