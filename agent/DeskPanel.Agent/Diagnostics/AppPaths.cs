namespace DeskPanel.Agent.Diagnostics;

/// <summary>
/// Where the agent keeps its files.
///
/// Everything lives under <c>%LOCALAPPDATA%\DeskPanel</c>: per-user, not roaming, and not
/// under Program Files, so nothing here needs elevation to read even though the agent itself
/// runs elevated. That matters for the log in particular — the point of it is to be readable
/// when something has gone wrong.
/// </summary>
public static class AppPaths
{
    public static string Root { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DeskPanel");

    public static string Logs { get; } = Path.Combine(Root, "logs");

    /// <summary>Today's log file. One per day, so the name says what is in it.</summary>
    public static string LogFileFor(DateTime day) =>
        Path.Combine(Logs, $"agent-{day:yyyy-MM-dd}.log");
}
