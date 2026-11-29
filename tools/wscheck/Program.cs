using System.Net;
using System.Net.WebSockets;
using System.Text;
using DeskPanel.Agent.Config;

namespace DeskPanel.Tools.WsCheck;

/// <summary>
/// Verifies a running agent end to end: that a legitimate client streams snapshots, and that
/// the three ways in get refused.
///
/// This exists instead of a websocat command line because the token would otherwise end up in
/// shell history and in the terminal scrollback. Here it is read from the same DPAPI-protected
/// config the agent uses and never printed.
/// </summary>
internal static class Program
{
    private const string Url = "ws://127.0.0.1:8765/ws";

    private static async Task<int> Main()
    {
        string token = new TokenStore().LoadOrCreate();

        Console.WriteLine($"Checking {Url}");
        Console.WriteLine();

        bool ok = true;
        ok &= await ExpectRejected("no token", null, origin: null, host: null);
        ok &= await ExpectRejected("wrong token", "Bearer not-the-real-token", null, null);
        ok &= await ExpectRejected("browser Origin", $"Bearer {token}", "https://evil.example", null);
        ok &= await ExpectRejected("non-loopback Host", $"Bearer {token}", null, "192.168.1.10:8765");
        ok &= await ExpectStream(token);

        Console.WriteLine();
        Console.WriteLine(ok ? "ALL CHECKS PASSED" : "SOME CHECKS FAILED");
        return ok ? 0 : 1;
    }

    private static async Task<bool> ExpectRejected(
        string label, string? authorization, string? origin, string? host)
    {
        using var client = new ClientWebSocket();
        client.Options.CollectHttpResponseDetails = true;
        if (authorization is not null)
        {
            client.Options.SetRequestHeader("Authorization", authorization);
        }

        if (origin is not null)
        {
            client.Options.SetRequestHeader("Origin", origin);
        }

        if (host is not null)
        {
            client.Options.SetRequestHeader("Host", host);
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            await client.ConnectAsync(new Uri(Url), timeout.Token);
            Console.WriteLine($"  FAIL  {label,-20} connection was ACCEPTED");
            return false;
        }
        catch (WebSocketException)
        {
            HttpStatusCode status = client.HttpStatusCode;
            bool refused = status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden;
            Console.WriteLine($"  {(refused ? "ok  " : "FAIL")}  {label,-20} {(int)status} {status}");
            return refused;
        }
    }

    private static async Task<bool> ExpectStream(string token)
    {
        using var client = new ClientWebSocket();
        client.Options.SetRequestHeader("Authorization", $"Bearer {token}");

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            await client.ConnectAsync(new Uri(Url), timeout.Token);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  FAIL  {"valid token",-20} could not connect: {ex.Message}");
            return false;
        }

        Console.WriteLine($"  ok    {"valid token",-20} connected");
        Console.WriteLine();

        var buffer = new byte[64 * 1024];
        for (int i = 0; i < 4; i++)
        {
            WebSocketReceiveResult result = await client.ReceiveAsync(buffer, timeout.Token);
            string message = Encoding.UTF8.GetString(buffer, 0, result.Count);
            Console.WriteLine($"  [{i}] {message}");
            Console.WriteLine();
        }

        await client.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None);
        return true;
    }
}
