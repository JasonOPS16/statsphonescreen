using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Threading.Channels;
using DeskPanel.Agent.Adb;
using DeskPanel.Agent.Diagnostics;
using DeskPanel.Agent.Protocol;
using DeskPanel.Agent.Sensors;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DeskPanel.Agent.Server;

/// <summary>
/// The only listener the agent runs: <c>ws://127.0.0.1:8765/ws</c>.
///
/// Bound to loopback only, with no second listener and no proxy. Everything it serves is
/// read-only; there is no route that runs a command, starts a process or changes any system
/// state, and the client sends nothing.
/// </summary>
public static class WsServer
{
    public const int Port = 8765;

    /// <summary>The activity adb launches. Must match the Android app's manifest.</summary>
    public const string AppComponent = "dev.deskpanel.app/.MainActivity";

    public static WebApplication Build(string token, FileLog? log = null, AgentStatus? status = null)
    {
        var builder = WebApplication.CreateSlimBuilder();

        builder.Logging.AddSimpleConsole(o => o.SingleLine = true);

        // The agent normally runs from the tray with no console attached, so the file is the
        // only record of what it did. Console logging stays for when it is run by hand.
        if (log is not null)
        {
            builder.Logging.AddProvider(new FileLogProvider(log));
        }

        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            // Loopback only. adb reverse is what lets the phone reach this.
            kestrel.Listen(IPAddress.Loopback, Port);
            kestrel.AddServerHeader = false;
        });

        builder.Services.AddSingleton<SnapshotHub>();
        builder.Services.AddSingleton(status ?? new AgentStatus());
        builder.Services.AddHostedService<SensorSampler>();

        builder.Services.AddSingleton<AdbLocator>();
        builder.Services.AddHostedService(services => new AdbWatcher(
            services.GetRequiredService<AdbLocator>(),
            AppComponent,
            token,
            services.GetRequiredService<AgentStatus>(),
            services.GetRequiredService<ILogger<AdbWatcher>>()));

        WebApplication app = builder.Build();
        app.UseWebSockets();

        app.Map("/ws", async (HttpContext context, SnapshotHub hub, ILoggerFactory loggers) =>
        {
            ILogger logger = loggers.CreateLogger("DeskPanel.Ws");

            GuardVerdict verdict = ConnectionGuard.Check(
                context.Request.Headers.Authorization,
                context.Request.Headers.Host,
                context.Request.Headers.Origin,
                token);

            if (verdict != GuardVerdict.Allow)
            {
                // Never log the presented token, only the decision.
                logger.LogWarning("Rejected connection from {Peer}: {Verdict}",
                    context.Connection.RemoteIpAddress, verdict);

                context.Response.StatusCode = verdict == GuardVerdict.Unauthorized
                    ? StatusCodes.Status401Unauthorized
                    : StatusCodes.Status403Forbidden;
                return;
            }

            if (!context.WebSockets.IsWebSocketRequest)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            using WebSocket socket = await context.WebSockets.AcceptWebSocketAsync();
            logger.LogInformation("Client connected");

            try
            {
                await StreamAsync(socket, hub, context.RequestAborted);
            }
            catch (OperationCanceledException)
            {
                // Client went away, or the agent is shutting down.
            }
            catch (WebSocketException ex)
            {
                logger.LogInformation("Client disconnected: {Reason}", ex.WebSocketErrorCode);
            }
            finally
            {
                logger.LogInformation("Client gone");
            }
        });

        return app;
    }

    private static async Task StreamAsync(WebSocket socket, SnapshotHub hub, CancellationToken cancel)
    {
        // The client sends nothing in v1, but it still sends a close frame when it goes away.
        // Nothing would notice it if we only ever wrote, so the connection would sit here
        // until the socket broke: drain in parallel and stop the send loop on close.
        using var connection = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        Task drain = DrainAsync(socket, connection);

        try
        {
            await SendStreamAsync(socket, hub, connection.Token);
        }
        finally
        {
            await connection.CancelAsync();
            await drain;
        }
    }

    private static async Task SendStreamAsync(WebSocket socket, SnapshotHub hub, CancellationToken cancel)
    {
        // Wait for the machine description rather than skipping it. A client that connects
        // during the first sensor refresh would otherwise never receive a hello at all, and
        // would sit showing "Connecting" while snapshots it could not interpret went past.
        Hello hello = await hub.HelloAsync(cancel);
        await SendAsync(socket, ProtocolJson.Serialize(hello), cancel);

        using SnapshotHub.Subscription subscription = hub.Subscribe();

        // A client connecting between ticks gets the most recent snapshot straight away
        // rather than an empty panel for up to a second.
        Snap? latest = hub.Latest;
        if (latest is not null)
        {
            await SendAsync(socket, ProtocolJson.Serialize(latest), cancel);
        }

        ChannelReader<Snap> reader = subscription.Reader;
        while (await reader.WaitToReadAsync(cancel))
        {
            while (reader.TryRead(out Snap? snap))
            {
                if (socket.State != WebSocketState.Open)
                {
                    return;
                }

                await SendAsync(socket, ProtocolJson.Serialize(snap), cancel);
            }
        }
    }

    /// <summary>
    /// Reads and discards anything the client sends, so a close frame is answered rather than
    /// ignored. v1 has no client-to-agent messages, and nothing read here is ever acted on.
    /// </summary>
    private static async Task DrainAsync(WebSocket socket, CancellationTokenSource connection)
    {
        var buffer = new byte[1024];
        try
        {
            while (socket.State == WebSocketState.Open)
            {
                WebSocketReceiveResult result =
                    await socket.ReceiveAsync(buffer, connection.Token);

                if (result.MessageType == WebSocketMessageType.Close)
                {
                    await socket.CloseOutputAsync(
                        WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
                    break;
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException)
        {
            // The send loop finished first, or the socket broke. Either way there is nothing
            // left to drain.
        }
        finally
        {
            await connection.CancelAsync();
        }
    }

    private static Task SendAsync(WebSocket socket, string json, CancellationToken cancel) =>
        socket.SendAsync(
            Encoding.UTF8.GetBytes(json),
            WebSocketMessageType.Text,
            endOfMessage: true,
            cancel);
}
