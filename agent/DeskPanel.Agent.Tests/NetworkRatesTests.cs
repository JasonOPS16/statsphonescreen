using DeskPanel.Agent.Sensors;

namespace DeskPanel.Agent.Tests;

public class NetworkRatesTests
{
    [Fact]
    public void The_first_sample_reports_null_because_there_is_nothing_to_difference_against()
    {
        var rates = new NetworkRates();

        (double? down, double? up) = rates.Sample();

        Assert.Null(down);
        Assert.Null(up);
    }

    [Fact]
    public void Later_samples_report_a_non_negative_rate()
    {
        var rates = new NetworkRates();
        rates.Sample();

        (double? down, double? up) = rates.Sample();

        // Either a real rate or null, never negative and never absurd.
        Assert.True(down is null or >= 0);
        Assert.True(up is null or >= 0);
    }
}
