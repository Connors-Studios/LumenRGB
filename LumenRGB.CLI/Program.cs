using LumenRGB.Core.Discovery;

// One-shot mode: a command was given on the command line — run it and exit.
if (args.Length > 0)
{
    return RunCommand(args[0], args.Skip(1).ToArray());
}

// Interactive mode: prompt for commands until 'exit' is typed (or EOF).
Console.WriteLine("LumenRGB CLI — type 'help' for commands, 'exit' to quit.");
while (true)
{
    Console.Write("lumenrgb> ");
    var line = Console.ReadLine();
    if (line is null) break; // EOF (Ctrl+Z / piped input)

    var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    if (parts.Length == 0) continue;

    if (parts[0].ToLowerInvariant() is "exit" or "quit")
        break;

    RunCommand(parts[0], parts.Skip(1).ToArray());
}

return 0;

static int RunCommand(string command, string[] _args)
{
    switch (command.ToLowerInvariant())
    {
        case "discover":
            return Discover();

        case "help":
        case "--help":
        case "-h":
            PrintUsage();
            return 0;

        default:
            Console.Error.WriteLine($"Unknown command: {command}");
            Console.Error.WriteLine();
            PrintUsage();
            return 1;
    }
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
    Console.WriteLine("Usage: LumenRGB.CLI [command]");
    Console.WriteLine();
    Console.WriteLine("Run with no command for an interactive prompt (type 'exit' to quit).");
    Console.WriteLine();
    Console.WriteLine("Commands:");
    Console.WriteLine("  discover    Discover LumenRGB devices on the network (mDNS)");
    Console.WriteLine("  help        Show this help");
    Console.WriteLine("  exit        Exit the interactive prompt");
}
