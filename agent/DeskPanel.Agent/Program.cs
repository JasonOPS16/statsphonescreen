using DeskPanel.Agent.Config;
using DeskPanel.Agent.Diagnostics;
using DeskPanel.Agent.Platform;
using DeskPanel.Agent.Sensors;
using DeskPanel.Agent.Server;
using DeskPanel.Agent.Tray;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace DeskPanel.Agent;

internal static class Program
{
    /// <summary>
    /// STA because the tray icon is a Windows Forms control, and Main is deliberately not
    /// async: an async Main can resume on a pool thread, and the message loop has to own the
    /// thread it was started on.
    /// </summary>
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Contains("--dump"))
        {
            return SensorDump.Run();
        }

        var store = new TokenStore();

        if (args.Contains("--reset-token"))
        {
            store.Reset();
            Console.WriteLine($"New token written to {store.Path}. Re-launch the app to hand it over.");
            return 0;
        }

        if (args.Contains("--help") || args.Contains("-h"))
        {
            PrintUsage();
            return 0;
        }

        bool headless = args.Contains("--no-tray");

        if (args.Any(a => a != "--no-tray"))
        {
            PrintUsage();
            return 1;
        }

        // The token is loaded, never printed: anything that can read it can read the machine.
        string token = store.LoadOrCreate();

        using FileLog log = new();
        var status = new AgentStatus();
        WebApplication app = WsServer.Build(token, log, status);

        if (headless)
        {
            app.Run();
            return 0;
        }

        return RunInTray(app, log, status, store);
    }

    /// <summary>
    /// Starts the host, then hands the thread to the message loop.
    /// </summary>
    /// <remarks>
    /// The host is started rather than run, so this thread is free for the tray. Quitting
    /// ends the message loop, which falls through to stopping the host — a tray icon whose
    /// Quit left the listener running would be worse than no Quit at all.
    /// </remarks>
    private static int RunInTray(WebApplication app, FileLog log, AgentStatus status, TokenStore store)
    {
        ApplicationConfiguration.Initialize();

        try
        {
            app.StartAsync().GetAwaiter().GetResult();
        }
        catch (IOException ex)
        {
            // Almost always port 8765 already taken by another copy of the agent.
            MessageBox.Show(
                $"The agent could not start.\n\n{ex.Message}\n\nIs it already running?",
                "DeskPanel",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return 1;
        }

        using TrayApp tray = new(
            app.Services.GetRequiredService<SnapshotHub>(),
            status,
            log,
            store,
            Application.ExitThread);

        Application.Run(tray);

        app.StopAsync().GetAwaiter().GetResult();
        return 0;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("DeskPanel agent");
        Console.WriteLine();
        Console.WriteLine("  (no arguments)   Serve ws://127.0.0.1:8765/ws from the system tray,");
        Console.WriteLine("                   sampling once a second.");
        Console.WriteLine("  --no-tray        Same, but with no tray icon. Stops with Ctrl+C.");
        Console.WriteLine("  --dump           List every sensor this machine exposes, then check the");
        Console.WriteLine("                   readings milestone 1 requires.");
        Console.WriteLine("  --reset-token    Mint a new token, invalidating every phone holding the old one.");
        Console.WriteLine("  --help           Show this message.");
        Console.WriteLine();
        Console.WriteLine("Run elevated, with PawnIO installed, or CPU temperature, clock and power");
        Console.WriteLine("will be null and no disk will appear.");
        Console.WriteLine();
        Console.WriteLine($"Logs:  {AppPaths.Logs}");
    }
}
