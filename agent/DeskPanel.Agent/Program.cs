using DeskPanel.Agent.Config;
using DeskPanel.Agent.Sensors;
using DeskPanel.Agent.Server;
using Microsoft.AspNetCore.Builder;

namespace DeskPanel.Agent;

internal static class Program
{
    private static async Task<int> Main(string[] args)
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

        if (args.Length > 0)
        {
            PrintUsage();
            return 1;
        }

        // The token is loaded, never printed: anything that can read it can read the machine.
        string token = store.LoadOrCreate();

        await WsServer.Build(token).RunAsync();
        return 0;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("DeskPanel agent");
        Console.WriteLine();
        Console.WriteLine("  (no arguments)   Serve ws://127.0.0.1:8765/ws and sample once a second.");
        Console.WriteLine("  --dump           List every sensor this machine exposes, then check the");
        Console.WriteLine("                   readings milestone 1 requires.");
        Console.WriteLine("  --reset-token    Mint a new token, invalidating every phone holding the old one.");
        Console.WriteLine("  --help           Show this message.");
        Console.WriteLine();
        Console.WriteLine("Run elevated, with PawnIO installed, or CPU temperature, clock and power");
        Console.WriteLine("will be null and no disk will appear.");
    }
}
