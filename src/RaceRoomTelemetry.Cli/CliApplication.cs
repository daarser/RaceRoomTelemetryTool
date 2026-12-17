using RaceRoomTelemetry.Cli.Export;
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
            "export" => new[] { "--database", "--session", "--stint", "--output" },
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
                return await ExportAsync(databasePath, options);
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
        using var cancellationSource = new CancellationTokenSource();
        ConsoleCancelEventHandler handler = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellationSource.Cancel();
        };
        Console.CancelKeyPress += handler;

        try
        {
            await TelemetryRecorder.RecordAsync(source, databasePath, 50, cancellationSource.Token);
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
                $"{session.Id}  {session.StartedUtc:O}  {session.DriverName}  {session.SessionType}  {session.TrackName} / {session.LayoutName}  {session.CarName}  {session.StintCount} stints  {session.SampleCount} samples");
        }

        return 0;
    }

    private static async Task<int> ExportAsync(
        string databasePath,
        IReadOnlyDictionary<string, string> options)
    {
        var exportStint = options.TryGetValue("--stint", out var stintValue);
        var exportSession = options.TryGetValue("--session", out var sessionValue);
        if (exportStint == exportSession)
        {
            Console.Error.WriteLine("Export requires exactly one of --session or --stint.");
            PrintUsage();
            return 2;
        }

        if (!options.TryGetValue("--output", out var outputPath) ||
            (exportStint &&
             !string.Equals(Path.GetExtension(outputPath), ".ld", StringComparison.OrdinalIgnoreCase)))
        {
            Console.Error.WriteLine(exportStint
                ? "Exporting one stint requires an --output path ending in .ld."
                : "Exporting a session requires an --output directory.");
            PrintUsage();
            return 2;
        }

        if (exportStint && !Guid.TryParse(stintValue, out _))
        {
            Console.Error.WriteLine("Export requires a valid --stint ID.");
            return 2;
        }

        if (exportSession && !Guid.TryParse(sessionValue, out _))
        {
            Console.Error.WriteLine("Export requires a valid --session ID.");
            return 2;
        }

        if (!File.Exists(databasePath))
        {
            Console.Error.WriteLine($"Database not found: {databasePath}");
            return 4;
        }

        await using var store = await TelemetryStore.OpenAsync(databasePath);

        if (exportStint)
        {
            var stint = await store.GetStintAsync(Guid.Parse(stintValue!));
            if (stint is null)
            {
                Console.Error.WriteLine($"Stint not found: {stintValue}");
                return 4;
            }

            var session = (await store.ListSessionsAsync())
                .FirstOrDefault(candidate => candidate.Id == stint.SessionId);
            if (session is null)
            {
                Console.Error.WriteLine($"Session not found for stint: {stintValue}");
                return 4;
            }

            return await ExportStintAsync(store, session, stint, outputPath);
        }

        var sessionId = Guid.Parse(sessionValue!);
        var selectedSession = (await store.ListSessionsAsync())
            .FirstOrDefault(candidate => candidate.Id == sessionId);
        if (selectedSession is null)
        {
            Console.Error.WriteLine($"Session not found: {sessionId}");
            return 4;
        }

        var stints = await store.ListStintsAsync(sessionId);
        if (stints.Count == 0)
        {
            Console.Error.WriteLine($"Session has no recorded stints: {sessionId}");
            return 4;
        }

        if (File.Exists(outputPath))
        {
            Console.Error.WriteLine("The session export output path must be a directory, not a file.");
            return 2;
        }

        Directory.CreateDirectory(outputPath);
        foreach (var stint in stints)
        {
            var outputFile = CreateUniqueExportPath(outputPath, selectedSession, stint);
            var exitCode = await ExportStintAsync(store, selectedSession, stint, outputFile);
            if (exitCode != 0)
            {
                return exitCode;
            }
        }

        return 0;
    }

    private static async Task<int> ExportStintAsync(
        TelemetryStore store,
        TelemetrySessionSummary session,
        TelemetryStintSummary stint,
        string outputPath)
    {
        var samples = await store.ReadSamplesAsync(stint.Id);
        try
        {
            MotecLdExporter.Write(outputPath, session, stint, samples);
        }
        catch (InvalidDataException exception)
        {
            Console.Error.WriteLine($"Could not export MoTeC log: {exception.Message}");
            return 5;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Console.Error.WriteLine($"Could not export MoTeC log: {exception.Message}");
            return 5;
        }

        Console.WriteLine($"Exported stint {stint.StintNumber} ({samples.Count} samples) to {Path.GetFullPath(outputPath)}.");
        return 0;
    }

    private static string CreateUniqueExportPath(
        string directory,
        TelemetrySessionSummary session,
        TelemetryStintSummary stint)
    {
        var baseName = string.Join(
            "_",
            new[]
            {
                session.StartedUtc.ToLocalTime().ToString("yyyyMMdd_HHmmss"),
                session.TrackName,
                session.CarName,
                $"Stint_{stint.StintNumber:D2}"
            }.Select(SanitizeFileName));
        var path = Path.Combine(directory, $"{baseName}.ld");
        var suffix = 1;
        while (File.Exists(path))
        {
            path = Path.Combine(directory, $"{baseName}_{suffix++}.ld");
        }

        return path;
    }

    private static string SanitizeFileName(string value)
    {
        var invalidCharacters = Path.GetInvalidFileNameChars().ToHashSet();
        var sanitized = string.Concat(value.Select(character =>
            invalidCharacters.Contains(character) ? '_' : character));
        return string.IsNullOrWhiteSpace(sanitized) ? "Unknown" : sanitized.Trim();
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
              export [--database <path>] --session <id> --output <directory>
              export [--database <path>] --stint <id> --output <file.ld>

            Press Ctrl+C to stop recording. The default database is telemetry.db.
            """);
    }
}
