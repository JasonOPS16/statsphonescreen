using DeskPanel.Agent.Sensors;

namespace DeskPanel.Agent;

internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Contains("--dump"))
        {
            return SensorDump.Run();
        }

        // The sampler, WebSocket server and tray arrive in later milestones.
        Console.WriteLine("DeskPanel agent");
        Console.WriteLine();
        Console.WriteLine("  --dump      List every sensor this machine exposes, then check the readings");
        Console.WriteLine("              milestone 1 requires. Run from an elevated terminal: CPU");
        Console.WriteLine("              temperature, CPU package power and physical disks need it.");
        Console.WriteLine("  --help      Show this message.");
        return args.Contains("--help") || args.Contains("-h") ? 0 : 1;
    }
}
