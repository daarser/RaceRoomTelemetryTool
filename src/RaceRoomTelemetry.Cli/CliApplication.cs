using RaceRoomTelemetry.Cli.Storage;
using RaceRoomTelemetry.Cli.Telemetry;

namespace RaceRoomTelemetry.Cli;

internal static class CliApplication
{
    private const string DefaultDatabasePath = "telemetry.db";

    public static async Task<int> RunAsync(string[] args)
    {
        if (args.Length == 0 || args[0] is "--help" or "-h" or "help")
        {
            PrintUsage();
            return 0;
        }

        var command = args[0].ToLowerInvariant();
        var allowedOptions = command switch
        {
            "record" or "sessions" => new[] { "--database" },
            "export" => new[] { "--database", "--session", "--output" },
            _ => Array.Empty<string>()
        };
        Dictionary<string, string> options;
        try
        {
            options = ParseOptions(args.Skip(1).ToArray(), allowedOptions);
        }
        catch (ArgumentException exception)
        {
            Console.Error.WriteLine(exception.Message);
            PrintUsage();
            return 2;
        }

        var databasePath = GetOption(options, "--database", DefaultDatabasePath);

        switch (command)
        {
            case "record":
                return await RecordAsync(databasePath);
            case "sessions":
                return await ListSessionsAsync(databasePath);
            case "export":
                Console.Error.WriteLine(
                    "Native MoTeC .ld export is not available yet: no supported writer or public format specification has been verified.");
                return 5;
            default:
                Console.Error.WriteLine($"Unknown command: {args[0]}");
                PrintUsage();
                return 2;
        }
    }

    private static async Task<int> RecordAsync(string databasePath)
    {
        if (!OperatingSystem.IsWindows())
        {
            Console.Error.WriteLine("RaceRoom recording must run on Windows alongside the game.");
            return 3;
        }

        RaceRoomSharedMemorySource source;
        try
        {
            source = RaceRoomSharedMemorySource.Open();
        }
        catch (RaceRoomNotRunningException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 3;
        }

        using (source)
        {
            return await RecordFromSourceAsync(source, databasePath);
        }
    }

    private static async Task<int> RecordFromSourceAsync(
        RaceRoomSharedMemorySource source,
        string databasePath)
    {
        await using var store = await TelemetryStore.OpenAsync(databasePath);
        using var cancellationSource = new CancellationTokenSource();
        ConsoleCancelEventHandler handler = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellationSource.Cancel();
        };
        Console.CancelKeyPress += handler;

        try
        {
            await TelemetryRecorder.RecordAsync(source, store, cancellationSource.Token);
            return 0;
        }
        catch (NotSupportedException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 4;
        }
        catch (OperationCanceledException) when (cancellationSource.IsCancellationRequested)
        {
            Console.WriteLine("Recording stopped.");
            return 0;
        }
        finally
        {
            Console.CancelKeyPress -= handler;
        }
    }

    private static async Task<int> ListSessionsAsync(string databasePath)
    {
        if (!File.Exists(databasePath))
        {
            Console.Error.WriteLine($"Database not found: {databasePath}");
            return 4;
        }

        await using var store = await TelemetryStore.OpenAsync(databasePath);
        var sessions = await store.ListSessionsAsync();
        if (sessions.Count == 0)
        {
            Console.WriteLine("No recorded sessions.");
            return 0;
        }

        foreach (var session in sessions)
        {
            Console.WriteLine(
                $"{session.Id}  {session.StartedUtc:O}  {session.TrackName} / {session.LayoutName}  {session.SampleCount} samples");
        }

        return 0;
    }

    private static Dictionary<string, string> ParseOptions(string[] args, IReadOnlyCollection<string> allowedOptions)
    {
        var options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < args.Length; index++)
        {
            var name = args[index];
            if (!allowedOptions.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                throw new ArgumentException($"Unknown option: {name}");
            }

            if (index + 1 >= args.Length || args[index + 1].StartsWith("--", StringComparison.Ordinal))
            {
                throw new ArgumentException($"Expected an option name and value near '{name}'.");
            }

            var value = args[++index];
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentException($"Option '{name}' requires a non-empty value.");
            }

            if (!options.TryAdd(name, value))
            {
                throw new ArgumentException($"Option '{name}' was specified more than once.");
            }
        }

        return options;
    }

    private static string GetOption(
        IReadOnlyDictionary<string, string> options,
        string name,
        string defaultValue)
    {
        return options.TryGetValue(name, out var value) ? value : defaultValue;
    }

    private static void PrintUsage()
    {
        Console.WriteLine(
            """
            RaceRoom Telemetry CLI

            Commands:
              record [--database <path>]  Record RaceRoom telemetry at a 50 Hz target.
              sessions [--database <path>]  List recorded sessions.
              export [--database <path>] --session <id> --output <file.ld>

            Press Ctrl+C to stop recording. The default database is telemetry.db.
            """);
    }
}
