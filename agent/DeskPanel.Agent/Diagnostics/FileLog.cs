using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;

namespace DeskPanel.Agent.Diagnostics;

/// <summary>
/// Appends log lines to a file that rolls over at midnight, keeping a few days of history.
///
/// The agent spends its life in the system tray with no console attached, so without this
/// there is no way to find out what it did. "Open log" in the tray menu opens what this
/// writes.
///
/// Deliberately small rather than a logging framework: one file, one line per entry, and no
/// configuration to get wrong. Nothing here ever sees the token — the code that holds it
/// logs decisions, never the value.
/// </summary>
public sealed class FileLog : IDisposable
{
    /// <summary>
    /// Long enough to cover a weekend of unattended running, short enough that a panel left
    /// on for a year does not quietly fill a disk.
    /// </summary>
    public const int KeepDays = 7;

    private readonly string _directory;
    private readonly TimeProvider _clock;
    private readonly Lock _gate = new();

    private StreamWriter? _writer;
    private DateTime _openFor = DateTime.MinValue;
    private bool _disposed;

    /// <summary>Set once if the log cannot be written, so the failure is visible but quiet.</summary>
    public string? Failure { get; private set; }

    public FileLog(string? directory = null, TimeProvider? clock = null)
    {
        _directory = directory ?? AppPaths.Logs;
        _clock = clock ?? TimeProvider.System;
    }

    /// <summary>The file being written now, whether or not it exists yet.</summary>
    public string CurrentFile =>
        Path.Combine(_directory, $"agent-{_clock.GetLocalNow().Date:yyyy-MM-dd}.log");

    public void Write(LogLevel level, string category, string message, Exception? error)
    {
        if (_disposed)
        {
            return;
        }

        // Category names are namespace-qualified and mostly noise in a file this narrow.
        string shortCategory = category[(category.LastIndexOf('.') + 1)..];

        StringBuilder line = new();
        line.Append(_clock.GetLocalNow().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
        line.Append("  ");
        line.Append(Pad(level));
        line.Append("  ");
        line.Append(shortCategory);
        line.Append("  ");
        line.Append(message);

        if (error is not null)
        {
            line.Append("  ").Append(error.GetType().Name).Append(": ").Append(error.Message);
        }

        lock (_gate)
        {
            StreamWriter? writer = Open();
            if (writer is null)
            {
                return;
            }

            try
            {
                writer.WriteLine(line.ToString());
            }
            catch (IOException ex)
            {
                // A log that throws would take the agent down over nothing worth taking it
                // down for. Record why and carry on without it.
                Fail(ex);
            }
        }
    }

    /// <summary>Opens today's file, rolling over and pruning when the date has changed.</summary>
    private StreamWriter? Open()
    {
        DateTime today = _clock.GetLocalNow().Date;

        if (_writer is not null && _openFor == today)
        {
            return _writer;
        }

        try
        {
            _writer?.Dispose();
            _writer = null;

            Directory.CreateDirectory(_directory);

            _writer = new StreamWriter(
                new FileStream(CurrentFile, FileMode.Append, FileAccess.Write, FileShare.ReadWrite),
                Encoding.UTF8)
            {
                AutoFlush = true,
            };

            _openFor = today;
            Prune(today);
            return _writer;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Fail(ex);
            return null;
        }
    }

    /// <summary>Deletes logs older than <see cref="KeepDays"/>, by the date in the name.</summary>
    private void Prune(DateTime today)
    {
        DateTime oldest = today.AddDays(-KeepDays);

        try
        {
            foreach (string path in Directory.EnumerateFiles(_directory, "agent-*.log"))
            {
                string stamp = Path.GetFileNameWithoutExtension(path)["agent-".Length..];

                // Parsed from the name rather than the file's timestamp: a file copied or
                // restored keeps the day it describes, which is what matters here.
                if (DateTime.TryParseExact(
                        stamp, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out DateTime day) &&
                    day < oldest)
                {
                    File.Delete(path);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Housekeeping failing is not worth reporting: the log itself still works.
        }
    }

    private void Fail(Exception ex) => Failure ??= $"{ex.GetType().Name}: {ex.Message}";

    private static string Pad(LogLevel level) => level switch
    {
        LogLevel.Trace => "TRACE",
        LogLevel.Debug => "DEBUG",
        LogLevel.Information => "INFO ",
        LogLevel.Warning => "WARN ",
        LogLevel.Error => "ERROR",
        LogLevel.Critical => "CRIT ",
        _ => "     ",
    };

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _writer?.Dispose();
            _writer = null;
        }
    }
}

/// <summary>Plumbs <see cref="FileLog"/> into the host's logging.</summary>
public sealed class FileLogProvider(FileLog log, LogLevel minimum = LogLevel.Information) : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new Writer(log, categoryName, minimum);

    public void Dispose()
    {
    }

    private sealed class Writer(FileLog log, string category, LogLevel minimum) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= minimum && logLevel != LogLevel.None;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
            {
                log.Write(logLevel, category, formatter(state, exception), exception);
            }
        }
    }
}
