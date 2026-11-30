using DeskPanel.Agent.Diagnostics;
using Microsoft.Extensions.Logging;

namespace DeskPanel.Agent.Tests;

public class FileLogTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), "deskpanel-log-tests", Guid.NewGuid().ToString("n"));

    [Fact]
    public void WritesALineNamingTheDayItDescribes()
    {
        FakeClock clock = new(new DateTime(2026, 11, 29, 14, 3, 7, DateTimeKind.Local));
        using FileLog log = new(_directory, clock);

        log.Write(LogLevel.Information, "DeskPanel.Agent.Adb.AdbWatcher", "Phone connected", null);

        string line = ReadWhileOpen(Path.Combine(_directory, "agent-2026-11-29.log")).Trim();

        Assert.Contains("2026-11-29 14:03:07", line);
        Assert.Contains("INFO", line);
        // The namespace is dropped: the file is narrow and the class name is the useful part.
        Assert.Contains("AdbWatcher", line);
        Assert.DoesNotContain("DeskPanel.Agent.Adb", line);
        Assert.Contains("Phone connected", line);
    }

    [Fact]
    public void RollsOverToANewFileWhenTheDayChanges()
    {
        FakeClock clock = new(new DateTime(2026, 11, 29, 23, 59, 0, DateTimeKind.Local));
        using FileLog log = new(_directory, clock);

        log.Write(LogLevel.Information, "A", "before midnight", null);
        clock.Now = new DateTime(2026, 11, 30, 0, 0, 30, DateTimeKind.Local);
        log.Write(LogLevel.Information, "A", "after midnight", null);

        Assert.Contains("before midnight", ReadWhileOpen(Path.Combine(_directory, "agent-2026-11-29.log")));
        Assert.Contains("after midnight", ReadWhileOpen(Path.Combine(_directory, "agent-2026-11-30.log")));
    }

    [Fact]
    public void AppendsRatherThanTruncatingWhenReopened()
    {
        FakeClock clock = new(new DateTime(2026, 11, 29, 9, 0, 0, DateTimeKind.Local));

        using (FileLog first = new(_directory, clock))
        {
            first.Write(LogLevel.Information, "A", "first run", null);
        }

        using (FileLog second = new(_directory, clock))
        {
            second.Write(LogLevel.Information, "A", "second run", null);
        }

        // Restarting the agent must not throw away what the last run recorded, which is
        // usually the interesting part when something has gone wrong.
        string text = File.ReadAllText(Path.Combine(_directory, "agent-2026-11-29.log"));
        Assert.Contains("first run", text);
        Assert.Contains("second run", text);
    }

    [Fact]
    public void DeletesLogsOlderThanTheRetentionWindowAndKeepsTheRest()
    {
        Directory.CreateDirectory(_directory);
        DateTime today = new(2026, 11, 29, 10, 0, 0, DateTimeKind.Local);

        string stale = Path.Combine(_directory, "agent-2026-11-01.log");
        string recent = Path.Combine(_directory, "agent-2026-11-28.log");
        string unrelated = Path.Combine(_directory, "notes.txt");
        File.WriteAllText(stale, "old");
        File.WriteAllText(recent, "recent");
        File.WriteAllText(unrelated, "not mine");

        using FileLog log = new(_directory, new FakeClock(today));
        log.Write(LogLevel.Information, "A", "today", null);

        Assert.False(File.Exists(stale));
        Assert.True(File.Exists(recent));
        // Only files this class wrote are candidates: the directory is not swept blindly.
        Assert.True(File.Exists(unrelated));
    }

    [Fact]
    public void AnUnwritableDirectoryIsRecordedRatherThanThrown()
    {
        // A log that throws would take the agent down over the one thing that is not worth
        // taking it down for.
        using FileLog log = new(
            Path.Combine(_directory, "a-file-not-a-directory", "logs"),
            new FakeClock(new DateTime(2026, 11, 29, 0, 0, 0, DateTimeKind.Local)));

        Directory.CreateDirectory(_directory);
        File.WriteAllText(Path.Combine(_directory, "a-file-not-a-directory"), "blocked");

        log.Write(LogLevel.Error, "A", "should not throw", null);

        Assert.NotNull(log.Failure);
    }

    /// <summary>
    /// Reads a file the agent still has open for writing, which is the only way a log is
    /// ever read in practice: the whole point is to look at it while the agent is running.
    /// </summary>
    private static string ReadWhileOpen(string path)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using StreamReader reader = new(stream);
        return reader.ReadToEnd();
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
        }
        catch (IOException)
        {
        }

        GC.SuppressFinalize(this);
    }

    private sealed class FakeClock(DateTime now) : TimeProvider
    {
        public DateTime Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => new(Now.ToUniversalTime());

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Local;
    }
}
