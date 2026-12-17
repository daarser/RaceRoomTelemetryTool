using RaceRoomTelemetry.Cli;
using RaceRoomTelemetry.Cli.Storage;

namespace RaceRoomTelemetry.Tests;

public sealed class CliApplicationTests
{
    private static readonly Guid SessionId =
        Guid.Parse("8dc0facb-5101-4f8d-8bbf-6b7ab450e1b5");

    [Fact]
    public async Task ExportCommandWritesMoTeCFileForStint()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"race-room-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var databasePath = Path.Combine(directory, "telemetry.db");
        var outputPath = Path.Combine(directory, "session.ld");
        var startedUtc = DateTimeOffset.UtcNow;
        var session = CreateSession(startedUtc);
        var stint = new TelemetryStint(Guid.NewGuid(), SessionId, 1, startedUtc, 50);

        try
        {
            await using (var store = await TelemetryStore.OpenAsync(databasePath))
            {
                await store.CreateSessionAsync(session);
                await store.CreateStintAsync(stint);
                await store.AppendSampleAsync(stint.Id, CreateSample(0, 0));
                await store.AppendSampleAsync(stint.Id, CreateSample(1, 0.02));
                await store.FinishStintAsync(stint.Id, startedUtc.AddSeconds(1));
                await store.FinishSessionAsync(SessionId, startedUtc.AddSeconds(1));
            }

            var exitCode = await CliApplication.RunAsync(
            [
                "export",
                "--database", databasePath,
                "--stint", stint.Id.ToString(),
                "--output", outputPath
            ]);

            Assert.Equal(0, exitCode);
            Assert.True(File.Exists(outputPath));
            Assert.True(new FileInfo(outputPath).Length > 0);
            Assert.True(File.Exists(Path.ChangeExtension(outputPath, ".ldx")));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ExportSessionWritesOneFilePerStintToSelectedDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"race-room-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var databasePath = Path.Combine(directory, "telemetry.db");
        var outputDirectory = Path.Combine(directory, "MoTeC");
        var startedUtc = DateTimeOffset.UtcNow;
        var session = CreateSession(startedUtc);
        var stints = new[]
        {
            new TelemetryStint(Guid.NewGuid(), SessionId, 1, startedUtc, 50),
            new TelemetryStint(Guid.NewGuid(), SessionId, 2, startedUtc.AddMinutes(10), 20)
        };

        try
        {
            await using (var store = await TelemetryStore.OpenAsync(databasePath))
            {
                await store.CreateSessionAsync(session);
                foreach (var stint in stints)
                {
                    await store.CreateStintAsync(stint);
                    await store.AppendSampleAsync(stint.Id, CreateSample(0, 0));
                    await store.AppendSampleAsync(stint.Id, CreateSample(1, 0.05));
                    await store.FinishStintAsync(stint.Id, stint.StartedUtc.AddSeconds(1));
                }

                await store.FinishSessionAsync(SessionId, startedUtc.AddMinutes(11));
            }

            var exitCode = await CliApplication.RunAsync(
            [
                "export",
                "--database", databasePath,
                "--session", SessionId.ToString(),
                "--output", outputDirectory
            ]);

            Assert.Equal(0, exitCode);
            Assert.Equal(2, Directory.GetFiles(outputDirectory, "*.ld").Length);
            Assert.Equal(2, Directory.GetFiles(outputDirectory, "*.ldx").Length);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static TelemetrySession CreateSession(DateTimeOffset startedUtc)
    {
        return new TelemetrySession(
            SessionId,
            startedUtc,
            "Nürburgring",
            12,
            "Grand Prix",
            3,
            "Test Driver",
            "Nürburgring",
            "Qualifying",
            1,
            1,
            0,
            "Model 12",
            12);
    }

    private static TelemetrySample CreateSample(long sequence, double elapsedSeconds)
    {
        return new TelemetrySample(
            sequence,
            elapsedSeconds,
            100 + elapsedSeconds,
            72.5,
            6400,
            4,
            0.75,
            0.2,
            0.1,
            -0.05,
            1.2,
            0.3,
            -0.1,
            45.5,
            10,
            20,
            30);
    }
}
