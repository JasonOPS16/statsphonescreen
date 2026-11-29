using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging;

namespace DeskPanel.Agent.Adb;

public sealed record AdbResult(int ExitCode, string Output, string Error)
{
    public bool Succeeded => ExitCode == 0;
}

/// <summary>
/// Runs adb commands and reads the adb server's device stream.
///
/// Device tracking goes straight to the adb server socket (<c>host:track-devices</c> on
/// 127.0.0.1:5037) rather than through a long-running child process. The reason is recovery:
/// when another tool restarts the adb server — Android Studio and scrcpy both do — the socket
/// simply drops, which is a clear signal to reconnect and reapply the reverse tunnel. Noticing
/// the same event through a child process's stdout is far less direct.
/// </summary>
public sealed class AdbClient(string adbPath, ILogger logger)
{
    private const int ServerPort = 5037;
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(10);

    public string AdbPath => adbPath;

    public async Task<AdbResult> RunAsync(CancellationToken cancel, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo(adbPath)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };

        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(CommandTimeout);

        try
        {
            using Process? process = Process.Start(startInfo);
            if (process is null)
            {
                return new AdbResult(-1, "", "could not start adb");
            }

            Task<string> output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            Task<string> error = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);

            return new AdbResult(process.ExitCode, await output, await error);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            logger.LogWarning("adb {Arguments} timed out", string.Join(' ', arguments));
            return new AdbResult(-1, "", "timed out");
        }
    }

    /// <summary>Starts the adb server if it is not already running. Safe to call repeatedly.</summary>
    public Task<AdbResult> StartServerAsync(CancellationToken cancel) =>
        RunAsync(cancel, "start-server");

    /// <summary>
    /// Points the phone's <c>localhost:port</c> at the agent's loopback listener. This is the
    /// whole transport: the app always dials 127.0.0.1 and never learns the PC's address.
    /// </summary>
    public async Task<bool> ApplyReverseAsync(string serial, int port, CancellationToken cancel)
    {
        string spec = string.Create(CultureInfo.InvariantCulture, $"tcp:{port}");
        AdbResult result = await RunAsync(cancel, "-s", serial, "reverse", spec, spec);

        if (!result.Succeeded)
        {
            logger.LogWarning("Could not apply reverse tunnel on {Serial}: {Error}",
                serial, Describe(result));
        }

        return result.Succeeded;
    }

    public async Task<bool> HasReverseAsync(string serial, int port, CancellationToken cancel)
    {
        AdbResult result = await RunAsync(cancel, "-s", serial, "reverse", "--list");
        return result.Succeeded && AdbDevices.ReverseListHasPort(result.Output, port);
    }

    /// <summary>
    /// Launches the app and hands it the token as an intent extra, so the user never types it.
    ///
    /// This is the one place the agent passes the token outside its own process. It goes on an
    /// adb command line, which is why the token is base64url: no quoting, no shell escaping.
    /// The command is never logged.
    /// </summary>
    public async Task<bool> LaunchAppAsync(
        string serial, string component, string token, CancellationToken cancel)
    {
        AdbResult result = await RunAsync(
            cancel,
            "-s", serial, "shell", "am", "start",
            "-n", component,
            "--es", "token", token);

        // "am start" exits 0 even when it failed to resolve the component, so the output has
        // to be inspected.
        bool failed = !result.Succeeded ||
                      result.Output.Contains("Error", StringComparison.OrdinalIgnoreCase) ||
                      result.Error.Contains("Error", StringComparison.OrdinalIgnoreCase);

        if (failed)
        {
            logger.LogWarning("Could not launch {Component} on {Serial}: {Error}",
                component, serial, Describe(result));
            return false;
        }

        return true;
    }

    /// <summary>
    /// Whether Android has finished booting.
    ///
    /// adb reports a device as "device" as soon as adbd is up, which is before the activity
    /// manager exists. Launching then fails with "Can't find service: activity", so the launch
    /// has to wait for this rather than treating that failure as final.
    /// </summary>
    public async Task<bool> IsBootCompletedAsync(string serial, CancellationToken cancel)
    {
        AdbResult result = await RunAsync(cancel, "-s", serial, "shell", "getprop", "sys.boot_completed");
        return result.Succeeded && result.Output.Trim() == "1";
    }

    /// <summary>
    /// Opens the adb server's device stream. Each frame is a four-hex-digit length followed by
    /// the full device list, re-sent whenever anything changes.
    /// </summary>
    public static async Task<NetworkStream> OpenTrackDevicesAsync(CancellationToken cancel)
    {
        var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", ServerPort, cancel);
        NetworkStream stream = client.GetStream();

        await WriteRequestAsync(stream, "host:track-devices", cancel);
        await ReadStatusAsync(stream, cancel);
        return stream;
    }

    private static async Task WriteRequestAsync(
        Stream stream, string request, CancellationToken cancel)
    {
        byte[] payload = Encoding.ASCII.GetBytes(request);
        byte[] prefixed = Encoding.ASCII
            .GetBytes(payload.Length.ToString("x4", CultureInfo.InvariantCulture))
            .Concat(payload)
            .ToArray();

        await stream.WriteAsync(prefixed, cancel);
        await stream.FlushAsync(cancel);
    }

    private static async Task ReadStatusAsync(Stream stream, CancellationToken cancel)
    {
        byte[] status = new byte[4];
        await stream.ReadExactlyAsync(status, cancel);
        string text = Encoding.ASCII.GetString(status);

        if (text != "OKAY")
        {
            throw new IOException($"adb server refused track-devices: {text}");
        }
    }

    /// <summary>Reads one device-list frame, or null when the server closes the stream.</summary>
    public static async Task<string?> ReadFrameAsync(Stream stream, CancellationToken cancel)
    {
        byte[] header = new byte[4];
        try
        {
            await stream.ReadExactlyAsync(header, cancel);
        }
        catch (EndOfStreamException)
        {
            return null; // The adb server was restarted or stopped.
        }

        if (!int.TryParse(
                Encoding.ASCII.GetString(header),
                NumberStyles.HexNumber,
                CultureInfo.InvariantCulture,
                out int length))
        {
            throw new IOException("adb sent a malformed frame length");
        }

        if (length == 0)
        {
            return string.Empty;
        }

        byte[] payload = new byte[length];
        await stream.ReadExactlyAsync(payload, cancel);
        return Encoding.UTF8.GetString(payload);
    }

    private static string Describe(AdbResult result)
    {
        string message = string.IsNullOrWhiteSpace(result.Error) ? result.Output : result.Error;
        return message.Trim().Replace('\n', ' ');
    }
}
