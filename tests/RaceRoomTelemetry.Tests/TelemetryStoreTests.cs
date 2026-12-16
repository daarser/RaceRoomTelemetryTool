using RaceRoomTelemetry.Cli.Storage;

namespace RaceRoomTelemetry.Tests;

public sealed class TelemetryStoreTests
{
    [Fact]
    public async Task StorePersistsSessionsAndOrderedSamples()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"race-room-{Guid.NewGuid():N}.sqlite");
        var session = new TelemetrySession(
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            "Test Track",
            12,
            "Grand Prix",
            3);

        try
        {
            await using var store = await TelemetryStore.OpenAsync(databasePath);
            await store.CreateSessionAsync(session);
            await store.AppendSampleAsync(session.Id, CreateSample(1, 0.02));
            await store.AppendSampleAsync(session.Id, CreateSample(0, 0));
            await store.FinishSessionAsync(session.Id, session.StartedUtc.AddSeconds(1));

            var sessions = await store.ListSessionsAsync();
            var samples = await store.ReadSamplesAsync(session.Id);

            var savedSession = Assert.Single(sessions);
            Assert.Equal(session.Id, savedSession.Id);
            Assert.Equal("Test Track", savedSession.TrackName);
            Assert.Equal("Grand Prix", savedSession.LayoutName);
            Assert.Equal(2, savedSession.SampleCount);
            Assert.NotNull(savedSession.EndedUtc);
            Assert.Equal(new long[] { 0, 1 }, samples.Select(sample => sample.Sequence));
            Assert.Equal(72.5, samples[1].SpeedMetersPerSecond);
            Assert.Equal(4, samples[1].Gear);
            Assert.Equal(0.75, samples[1].Throttle);
        }
        finally
        {
            DeleteIfPresent(databasePath);
            DeleteIfPresent($"{databasePath}-wal");
            DeleteIfPresent($"{databasePath}-shm");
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

    private static void DeleteIfPresent(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }
}
