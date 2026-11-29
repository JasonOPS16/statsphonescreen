namespace DeskPanel.Agent.Sensors;

/// <summary>
/// Rules for turning a raw sensor reading into a protocol value. Kept separate from the
/// sampler because these are the decisions that determine whether the phone shows a truth or
/// a confident lie.
/// </summary>
public static class Readings
{
    /// <summary>
    /// A running CPU package never draws zero watts. Without the MSR driver the sensor reports
    /// a plausible 0 W rather than failing, so that reading becomes null here instead of being
    /// passed on. The schema rejects a zero for this field, so letting one through would break
    /// the contract rather than merely mislead.
    /// </summary>
    public static double? PowerOrNull(double? watts) =>
        watts is null or <= 0 ? null : watts;

    /// <summary>
    /// The clock to publish for a package, given every core's clock.
    ///
    /// The highest, not the first and not the mean. Picking one core reports whatever that
    /// core happens to be doing, so the figure collapses to idle the moment the scheduler
    /// moves work elsewhere — on this machine it swung between 1.4 and 4.9 GHz on consecutive
    /// idle ticks. The mean is dragged down by parked E-cores and understates the chip. The
    /// maximum answers the question a desk panel is actually asking: how fast is this CPU
    /// running right now.
    /// </summary>
    public static double? MaxClock(IEnumerable<double?> coreClocks)
    {
        double? highest = null;
        foreach (double? clock in coreClocks)
        {
            if (clock is not null && (highest is null || clock > highest))
            {
                highest = clock;
            }
        }

        return highest;
    }

    /// <summary>
    /// Drops a power reading that exceeds what the hardware is physically capable of drawing.
    /// </summary>
    /// <remarks>
    /// Observed on this machine: LibreHardwareMonitor intermittently reported 590 W for an
    /// RTX 4070 Laptop whose own driver puts its hardware maximum at 115 W. The reading
    /// reached two separate clients before being noticed, and anything scaling a gauge
    /// against the highest value it has seen is poisoned permanently by one such sample.
    ///
    /// <paramref name="ceilingW"/> must come from the hardware itself. There is no default:
    /// without a reported maximum nothing here can distinguish an implausible reading from an
    /// unfamiliar one, and guessing a bound would discard real measurements on a card this
    /// code has never seen.
    /// </remarks>
    public static double? PlausiblePower(double? watts, double? ceilingW) =>
        watts is null || ceilingW is null || watts <= ceilingW ? watts : null;

    /// <summary>
    /// Loads are published as 0-100. A sensor that briefly reports slightly outside that range
    /// would otherwise fail the contract the app validates against.
    /// </summary>
    public static double? Percent(double? value) =>
        value is null ? null : Math.Clamp(value.Value, 0, 100);
}
