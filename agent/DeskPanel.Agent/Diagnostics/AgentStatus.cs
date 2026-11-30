using DeskPanel.Agent.Platform;
using DeskPanel.Agent.Server;

namespace DeskPanel.Agent.Diagnostics;

/// <summary>What the agent currently thinks about the phone.</summary>
public enum PhoneState
{
    /// <summary>adb has not reported anything yet.</summary>
    Unknown,

    /// <summary>adb is not installed, so no phone can ever be found.</summary>
    NoAdb,

    /// <summary>adb is running and sees no device.</summary>
    NoDevice,

    /// <summary>A phone is plugged in but has not accepted this computer.</summary>
    Unauthorized,

    /// <summary>Tunnel is up and the app was launched.</summary>
    Ready,

    /// <summary>Tunnel is up but the app did not start, most likely not installed.</summary>
    AppMissing,
}

/// <summary>
/// The one-line answer to "is this thing working", which is the only question the tray menu
/// exists to answer.
///
/// Written from the sampler's and the watcher's threads and read from the UI thread, so the
/// fields are volatile reference or value types written atomically rather than guarded by a
/// lock: a status display that blocked the agent would be worse than one that is a tick out
/// of date.
/// </summary>
public sealed class AgentStatus
{
    private volatile object _phone = PhoneState.Unknown;

    public PhoneState Phone
    {
        get => (PhoneState)_phone;
        set => _phone = value;
    }

    /// <summary>The serial of the phone currently being served, if there is one.</summary>
    public volatile string? Serial;

    /// <summary>
    /// A short description of everything worth knowing, for the tray menu.
    /// </summary>
    /// <remarks>
    /// Reads from <paramref name="hub"/> rather than keeping its own copies: the hub already
    /// holds the last snapshot and the subscriber count, and a second copy of a number is a
    /// second thing that can be wrong.
    /// </remarks>
    public IReadOnlyList<string> Describe(SnapshotHub hub)
    {
        List<string> lines = [];

        lines.Add(PhoneLine());

        int clients = hub.SubscriberCount;
        lines.Add(clients switch
        {
            0 => "No app connected",
            1 => "1 app connected",
            _ => $"{clients} apps connected",
        });

        Protocol.Snap? latest = hub.Latest;
        if (latest is null)
        {
            lines.Add("No readings yet");
        }
        else
        {
            // The sensors that need elevation and the driver are the ones that go missing,
            // so they are the ones worth reporting on.
            lines.Add(latest.Cpu.TempC is null
                ? "CPU temperature unavailable"
                : $"CPU {latest.Cpu.TempC:0}°C, GPU {Describe(latest.Gpu)}");
        }

        if (!Elevation.IsElevated)
        {
            lines.Add("Not running as administrator");
        }

        if (!KernelDriver.IsPawnIoInstalled)
        {
            lines.Add("PawnIO not installed");
        }

        return lines;
    }

    private static string Describe(Protocol.GpuSnap gpu) => gpu.State == "asleep"
        ? "asleep"
        : gpu.TempC is null ? "unavailable" : $"{gpu.TempC:0}°C";

    private string PhoneLine() => Phone switch
    {
        PhoneState.NoAdb => "adb not found — install platform-tools",
        PhoneState.NoDevice => "No phone connected",
        PhoneState.Unauthorized => $"{Serial ?? "Phone"} has not authorised this computer",
        PhoneState.Ready => $"Phone ready ({Serial})",
        PhoneState.AppMissing => $"Phone connected ({Serial}) — app not installed",
        _ => "Looking for a phone",
    };
}
