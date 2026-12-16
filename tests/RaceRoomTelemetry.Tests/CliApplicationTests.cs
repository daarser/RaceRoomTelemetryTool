using RaceRoomTelemetry.Cli;
using RaceRoomTelemetry.Cli.Storage;

namespace RaceRoomTelemetry.Tests;

public sealed class CliApplicationTests
{
    private static readonly Guid SessionId =
        Guid.Parse("8dc0facb-5101-4f8d-8bbf-6b7ab450e1b5");

    [Fact]
    public async Task ExportCommandWritesMoTeCFileForSession()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"race-room-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var databasePath = Path.Combine(directory, "telemetry.db");
        var outputPath = Path.Combine(directory, "session.ld");
        var startedUtc = DateTimeOffset.UtcNow;
        var session = new TelemetrySession(
            SessionId,
            startedUtc,
            "Nürburgring",
            12,
            "Grand Prix",
            3);

        try
        {
            await using (var store = await TelemetryStore.OpenAsync(databasePath))
            {
                await store.CreateSessionAsync(session);
                await store.AppendSampleAsync(SessionId, CreateSample(0, 0));
                await store.AppendSampleAsync(SessionId, CreateSample(1, 0.02));
                await store.FinishSessionAsync(SessionId, startedUtc.AddSeconds(1));
            }

            var exitCode = await CliApplication.RunAsync(
            [
                "export",
                "--database", databasePath,
                "--session", SessionId.ToString(),
                "--output", outputPath
            ]);

            Assert.Equal(0, exitCode);
            Assert.True(File.Exists(outputPath));
            Assert.True(new FileInfo(outputPath).Length > 0);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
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
