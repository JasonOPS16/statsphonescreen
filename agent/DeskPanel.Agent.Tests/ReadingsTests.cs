using DeskPanel.Agent.Sensors;

namespace DeskPanel.Agent.Tests;

public class ReadingsTests
{
    [Fact]
    public void PlausiblePowerDropsAReadingAboveTheHardwareMaximum()
    {
        // The real case: LibreHardwareMonitor intermittently reported 590 W for a card whose
        // own driver puts its maximum at 115 W.
        Assert.Null(Readings.PlausiblePower(590.0059814453125, 115));
    }

    [Fact]
    public void PlausiblePowerKeepsAReadingAtTheLimit()
    {
        // A card pinned at its ceiling is the most interesting reading there is, so the
        // bound is inclusive.
        Assert.Equal(115, Readings.PlausiblePower(115, 115));
    }

    [Fact]
    public void PlausiblePowerKeepsEverythingWhenNoMaximumIsKnown()
    {
        // Without a reported maximum there is no way to tell an impossible reading from an
        // unfamiliar one, so nothing is discarded rather than risk dropping a real
        // measurement from a card this code has never seen.
        Assert.Equal(590, Readings.PlausiblePower(590, null));
    }

    [Fact]
    public void PlausiblePowerPassesNullThrough()
    {
        Assert.Null(Readings.PlausiblePower(null, 115));
    }

    [Fact]
    public void PowerOrNullTurnsAnUnreadableZeroIntoNull()
    {
        Assert.Null(Readings.PowerOrNull(0));
        Assert.Equal(37.2, Readings.PowerOrNull(37.2));
    }

    [Fact]
    public void MaxClockTakesTheHighestCoreAndIgnoresGaps()
    {
        Assert.Equal(4931, Readings.MaxClock([1408, null, 4931, 3622]));
        Assert.Null(Readings.MaxClock([null, null]));
    }

    [Fact]
    public void PercentClampsToTheRangeTheSchemaAllows()
    {
        Assert.Equal(100, Readings.Percent(100.4));
        Assert.Equal(0, Readings.Percent(-0.2));
        Assert.Null(Readings.Percent(null));
    }
}
