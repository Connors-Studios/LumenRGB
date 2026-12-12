using LumenRGB.Core.Discovery;

var command = args.Length > 0 ? args[0].ToLowerInvariant() : string.Empty;

switch (command)
{
    case "discover":
        return Discover();

    case "help":
    case "--help":
    case "-h":
        PrintUsage();
        return 0;

    default:
        if (args.Length == 0)
        {
            PrintUsage();
            return 1;
        }
        Console.Error.WriteLine($"Unknown command: {args[0]}");
        Console.Error.WriteLine();
        PrintUsage();
        return 1;
}

static int Discover()
{
    Console.WriteLine("Scanning for LumenRGB devices...");
    var found = MdnsDiscovery.DiscoverLumenRgb();

    if (found.Count == 0)
    {
        Console.WriteLine("No LumenRGB devices found.");
        return 1;
    }

    Console.WriteLine($"Found {found.Count} device(s):");
    Console.WriteLine();
    foreach (var d in found)
    {
        Console.WriteLine($"  Serial: {d.Serial ?? "unknown"}");
        Console.WriteLine($"  IP:     {d.Ip}");
        Console.WriteLine();
    }
    return 0;
}

static void PrintUsage()
{
    Console.WriteLine("LumenRGB CLI");
    Console.WriteLine();
    Console.WriteLine("Usage: LumenRGB.CLI <command>");
    Console.WriteLine();
    Console.WriteLine("Commands:");
    Console.WriteLine("  discover    Discover LumenRGB devices on the network (mDNS)");
    Console.WriteLine("  help        Show this help");
}
