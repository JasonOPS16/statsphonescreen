using System.Net.Sockets;
using DeskPanel.Agent.Diagnostics;
using DeskPanel.Agent.Server;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DeskPanel.Agent.Adb;

/// <summary>
/// Watches for a phone, points its <c>localhost:8765</c> at the agent, and opens the app.
///
/// Three things have to keep working without the user doing anything:
/// unplug and replug, the phone taking a moment to authorise, and another tool restarting the
/// adb server underneath us. The last one is why the device stream is a socket: when Android
/// Studio or scrcpy restarts the server, the stream drops, and this reconnects and reapplies
/// every tunnel rather than sitting there believing it is still connected.
/// </summary>
public sealed class AdbWatcher(
    AdbLocator locator,
    string appComponent,
    string token,
    AgentStatus status,
    ILogger<AdbWatcher> logger) : BackgroundService
{
    private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan BootPollDelay = TimeSpan.FromSeconds(1);

    /// <summary>
    /// How long to wait for Android to finish booting before giving up on the launch. A
    /// replugged phone is already booted and passes on the first check; this budget only
    /// matters for one powering on, and the frame loop is paused while it runs, which is
    /// harmless because adb re-sends the whole device list on every change.
    /// </summary>
    private const int BootPollAttempts = 20;

    /// <summary>The activity manager can still be settling right after boot_completed flips.</summary>
    private const int LaunchAttempts = 3;

    /// <summary>Devices this watcher has already set up, so a replug is distinguishable from a no-op frame.</summary>
    private readonly HashSet<string> _prepared = [];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        string? adbPath = await locator.LocateAsync(stoppingToken);
        if (adbPath is null)
        {
            logger.LogError("No adb available; the phone cannot be reached. "
                          + "Install Android platform-tools and restart the agent.");
            status.Phone = PhoneState.NoAdb;
            return;
        }

        string? version = await AdbLocator.VersionAsync(adbPath, stoppingToken);
        logger.LogInformation("adb: {Version}", version ?? "unknown version");

        var client = new AdbClient(adbPath, logger);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await client.StartServerAsync(stoppingToken);
                await TrackAsync(client, stoppingToken);

                // TrackAsync only returns when the stream closed, which means the adb server
                // went away. Everything it set up is gone with it.
                logger.LogInformation("adb server went away; reconnecting");
                _prepared.Clear();
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (ex is SocketException or IOException)
            {
                logger.LogWarning("adb connection failed: {Message}", ex.Message);
                _prepared.Clear();
            }

            try
            {
                await Task.Delay(ReconnectDelay, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task TrackAsync(AdbClient client, CancellationToken cancel)
    {
        await using NetworkStream stream = await AdbClient.OpenTrackDevicesAsync(cancel);
        logger.LogInformation("Watching for devices");

        while (!cancel.IsCancellationRequested)
        {
            string? frame = await AdbClient.ReadFrameAsync(stream, cancel);
            if (frame is null)
            {
                return;
            }

            await HandleFrameAsync(client, AdbDevices.ParseTrackPayload(frame), cancel);
        }
    }

    private async Task HandleFrameAsync(
        AdbClient client, IReadOnlyList<AdbDevice> devices, CancellationToken cancel)
    {
        // A device that has gone away must be forgotten, or a replug would be treated as
        // already prepared and never get its tunnel back.
        _prepared.RemoveWhere(serial => !devices.Any(d => d.Serial == serial && d.IsUsable));

        if (devices.Count == 0)
        {
            status.Phone = PhoneState.NoDevice;
            status.Serial = null;
        }

        foreach (AdbDevice device in devices)
        {
            switch (device.State)
            {
                case AdbDeviceState.Unauthorized:
                    logger.LogWarning(
                        "{Serial} has not authorised this computer. Accept the "
                        + "\"Allow USB debugging\" prompt on the phone.", device.Serial);
                    status.Phone = PhoneState.Unauthorized;
                    status.Serial = device.Serial;
                    continue;

                case AdbDeviceState.Authorizing:
                case AdbDeviceState.Offline:
                    logger.LogInformation("{Serial} is {State}; waiting", device.Serial, device.State);
                    continue;

                case AdbDeviceState.Ready:
                    break;

                default:
                    continue;
            }

            if (!_prepared.Add(device.Serial))
            {
                continue; // Already set up; this frame was about some other device.
            }

            await PrepareAsync(client, device.Serial, cancel);
        }
    }

    private async Task<bool> WaitForBootAsync(
        AdbClient client, string serial, CancellationToken cancel)
    {
        for (int attempt = 0; attempt < BootPollAttempts; attempt++)
        {
            if (await client.IsBootCompletedAsync(serial, cancel))
            {
                return true;
            }

            if (attempt == 0)
            {
                logger.LogInformation("{Serial} is still booting; waiting", serial);
            }

            await Task.Delay(BootPollDelay, cancel);
        }

        return false;
    }

    private async Task PrepareAsync(AdbClient client, string serial, CancellationToken cancel)
    {
        logger.LogInformation("Preparing {Serial}", serial);

        if (!await client.ApplyReverseAsync(serial, WsServer.Port, cancel))
        {
            _prepared.Remove(serial); // Try again on the next frame.
            return;
        }

        if (!await WaitForBootAsync(client, serial, cancel))
        {
            logger.LogWarning("{Serial} did not finish booting in time; not launching the app", serial);
            return;
        }

        for (int attempt = 1; attempt <= LaunchAttempts; attempt++)
        {
            if (await client.LaunchAppAsync(serial, appComponent, token, cancel))
            {
                logger.LogInformation("{Serial} is ready", serial);
                status.Phone = PhoneState.Ready;
                status.Serial = serial;
                return;
            }

            if (attempt < LaunchAttempts)
            {
                await Task.Delay(BootPollDelay, cancel);
            }
        }

        // The tunnel is up even though the app did not start — most likely it is not installed
        // yet. Keep the tunnel and let the user launch it by hand.
        logger.LogInformation(
            "Reverse tunnel is up on {Serial}, but the app did not start. Is it installed?",
            serial);
        status.Phone = PhoneState.AppMissing;
        status.Serial = serial;
    }
}
