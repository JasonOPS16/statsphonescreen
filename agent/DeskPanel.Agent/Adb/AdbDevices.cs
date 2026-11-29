using System.Globalization;

namespace DeskPanel.Agent.Adb;

/// <summary>
/// Device states adb reports. Only <see cref="Ready"/> can accept a reverse tunnel or an
/// intent, but the others are worth telling apart: <see cref="Unauthorized"/> in particular
/// means the phone is waiting for the user to accept the "Allow USB debugging" prompt, which
/// is a thing to surface rather than a failure to retry silently.
/// </summary>
public enum AdbDeviceState
{
    Ready,
    Offline,
    Unauthorized,
    Authorizing,
    Other,
}

public sealed record AdbDevice(string Serial, AdbDeviceState State)
{
    public bool IsUsable => State == AdbDeviceState.Ready;
}

/// <summary>
/// Parsing for the adb host protocol and the adb CLI output the watcher depends on.
///
/// Kept free of sockets and processes so the formats can be tested directly; getting these
/// wrong means the agent silently never sees the phone.
/// </summary>
public static class AdbDevices
{
    /// <summary>
    /// Parses a <c>host:track-devices</c> payload: one <c>serial\tstate</c> line per device.
    /// An empty payload means no devices, which is the normal state with nothing plugged in.
    /// </summary>
    public static IReadOnlyList<AdbDevice> ParseTrackPayload(string payload)
    {
        var devices = new List<AdbDevice>();
        foreach (string line in payload.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string trimmed = line.Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            // Tab-separated in the host protocol, but whitespace-separated in some adb
            // versions, so split on either.
            string[] parts = trimmed.Split(['\t', ' '], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
            {
                continue;
            }

            devices.Add(new AdbDevice(parts[0], ParseState(parts[1])));
        }

        return devices;
    }

    public static AdbDeviceState ParseState(string state) => state.ToLowerInvariant() switch
    {
        "device" => AdbDeviceState.Ready,
        "offline" => AdbDeviceState.Offline,
        "unauthorized" => AdbDeviceState.Unauthorized,
        "authorizing" => AdbDeviceState.Authorizing,
        _ => AdbDeviceState.Other,
    };

    /// <summary>
    /// Whether <c>adb reverse --list</c> output already contains a tunnel for this port.
    ///
    /// Output looks like <c>host-14 tcp:8765 tcp:8765</c> or <c>(reverse) tcp:8765 tcp:8765</c>
    /// depending on the adb version, so the check looks for the remote/local pair rather than
    /// matching a whole line.
    /// </summary>
    public static bool ReverseListHasPort(string output, int port)
    {
        string needle = string.Create(CultureInfo.InvariantCulture, $"tcp:{port}");

        foreach (string line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] fields = line.Trim()
                .Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);

            // A tunnel is listed as "<owner> <remote> <local>"; both ends must be our port,
            // so a tunnel from some other tool on a different port is not mistaken for ours.
            if (fields.Length >= 3 &&
                fields[^2].Equals(needle, StringComparison.OrdinalIgnoreCase) &&
                fields[^1].Equals(needle, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
