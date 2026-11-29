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
    /// Loads are published as 0-100. A sensor that briefly reports slightly outside that range
    /// would otherwise fail the contract the app validates against.
    /// </summary>
    public static double? Percent(double? value) =>
        value is null ? null : Math.Clamp(value.Value, 0, 100);
}
