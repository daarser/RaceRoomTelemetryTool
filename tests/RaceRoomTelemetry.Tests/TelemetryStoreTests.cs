using RaceRoomTelemetry.Cli.Storage;
using Microsoft.Data.Sqlite;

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
            3,
            "Test Driver",
            "Test Track",
            "Practice",
            0,
            1,
            0,
            "Model 12",
            12);
        var stint = new TelemetryStint(
            Guid.NewGuid(),
            session.Id,
            1,
            session.StartedUtc,
            50);

        try
        {
            await using var store = await TelemetryStore.OpenAsync(databasePath);
            await store.CreateSessionAsync(session);
            await store.CreateStintAsync(stint);
            await store.AppendSampleAsync(
                stint.Id,
                CreateSample(1, 0.02) with
                {
                    Channels = new Dictionary<string, double?>
                    {
                        ["CompletedLaps"] = 6,
                        ["Player.TireSubtypeFront"] = 2,
                        ["Player.TireSubtypeRear"] = 4,
                        ["Player.TestChannel"] = 10
                    }
                });
            await store.AppendSampleAsync(
                stint.Id,
                CreateSample(0, 0) with
                {
                    FuelLiters = 42.5,
                    Channels = new Dictionary<string, double?>
                    {
                        ["CompletedLaps"] = 4,
                        ["Player.TireSubtypeFront"] = 2,
                        ["Player.TireSubtypeRear"] = 4,
                        ["Player.TestChannel"] = 10
                    }
                });
            await store.FinishStintAsync(stint.Id, session.StartedUtc.AddSeconds(1));
            await store.FinishSessionAsync(session.Id, session.StartedUtc.AddSeconds(1));

            var sessions = await store.ListSessionsAsync();
            var stints = await store.ListStintsAsync(session.Id);
            var samples = await store.ReadSamplesAsync(stint.Id);

            var savedSession = Assert.Single(sessions);
            Assert.Equal(session.Id, savedSession.Id);
            Assert.Equal("Test Track", savedSession.TrackName);
            Assert.Equal("Grand Prix", savedSession.LayoutName);
            Assert.Equal("Test Driver", savedSession.DriverName);
            Assert.Equal("Practice", savedSession.SessionType);
            Assert.Equal("Model 12", savedSession.CarName);
            Assert.Equal(2, savedSession.SampleCount);
            Assert.Equal(1, savedSession.StintCount);
            Assert.NotNull(savedSession.EndedUtc);
            var savedStint = Assert.Single(stints);
            Assert.Equal(stint.Id, savedStint.Id);
            Assert.Equal(2, savedStint.LapsDriven);
            Assert.Equal(2, savedStint.TireSubtypeFront);
            Assert.Equal(4, savedStint.TireSubtypeRear);
            Assert.Equal(42.5, savedStint.StartingFuelLiters);
            Assert.Equal(new long[] { 0, 1 }, samples.Select(sample => sample.Sequence));
            Assert.Equal(72.5, samples[1].SpeedMetersPerSecond);
            Assert.Equal(4, samples[1].Gear);
            Assert.Equal(0.75, samples[1].Throttle);
            Assert.Equal(10, samples[1].Channels!["Player.TestChannel"]);
        }
        finally
        {
            DeleteIfPresent(databasePath);
            DeleteIfPresent($"{databasePath}-wal");
            DeleteIfPresent($"{databasePath}-shm");
        }
    }

    [Fact]
    public async Task StoreMigratesLegacySessionsIntoOneStintWithoutLosingSamples()
    {
        SQLitePCL.Batteries_V2.Init();
        var databasePath = Path.Combine(Path.GetTempPath(), $"race-room-legacy-{Guid.NewGuid():N}.sqlite");
        var sessionId = Guid.NewGuid();
        var started = DateTimeOffset.UtcNow;

        try
        {
            await using (var connection = new SqliteConnection($"Data Source={databasePath}"))
            {
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText =
                    """
                    CREATE TABLE sessions (
                        id TEXT PRIMARY KEY NOT NULL,
                        started_utc TEXT NOT NULL,
                        ended_utc TEXT,
                        track_name TEXT NOT NULL,
                        track_id INTEGER,
                        layout_name TEXT NOT NULL,
                        layout_id INTEGER
                    );
                    CREATE TABLE samples (
                        session_id TEXT NOT NULL REFERENCES sessions(id) ON DELETE CASCADE,
                        sequence INTEGER NOT NULL,
                        elapsed_seconds REAL NOT NULL,
                        simulation_time_seconds REAL,
                        speed_mps REAL,
                        engine_rpm REAL,
                        gear INTEGER,
                        throttle REAL,
                        brake REAL,
                        clutch REAL,
                        steering REAL,
                        longitudinal_accel_mps2 REAL,
                        lateral_accel_mps2 REAL,
                        vertical_accel_mps2 REAL,
                        fuel_l REAL,
                        position_x REAL,
                        position_y REAL,
                        position_z REAL,
                        PRIMARY KEY (session_id, sequence)
                    );
                    INSERT INTO sessions VALUES (
                        $id, $started, $ended, 'Old Track', 2, 'Old Layout', 4);
                    INSERT INTO samples (
                        session_id, sequence, elapsed_seconds, speed_mps, engine_rpm, gear)
                    VALUES ($id, 0, 0, 55.0, 4200.0, 3);
                    """;
                command.Parameters.AddWithValue("$id", sessionId.ToString("D"));
                command.Parameters.AddWithValue("$started", started.ToString("O"));
                command.Parameters.AddWithValue("$ended", started.AddSeconds(1).ToString("O"));
                await command.ExecuteNonQueryAsync();
            }

            await using var store = await TelemetryStore.OpenAsync(databasePath);
            var savedSession = Assert.Single(await store.ListSessionsAsync());
            var stint = Assert.Single(await store.ListStintsAsync(sessionId));
            var samples = await store.ReadSamplesAsync(stint.Id);

            Assert.Equal(sessionId, savedSession.Id);
            Assert.Equal("Old Track", savedSession.SessionName);
            Assert.Equal(1, savedSession.StintCount);
            Assert.Equal(1, savedSession.SampleCount);
            Assert.Equal(55.0, Assert.Single(samples).SpeedMetersPerSecond);
            Assert.Empty(samples[0].Channels!);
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
            30,
            new Dictionary<string, double?> { ["Player.TestChannel"] = 10 });
    }

    private static void DeleteIfPresent(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }
}
