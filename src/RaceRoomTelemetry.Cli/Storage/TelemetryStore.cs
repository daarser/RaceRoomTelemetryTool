using System.Globalization;
using Microsoft.Data.Sqlite;

namespace RaceRoomTelemetry.Cli.Storage;

public sealed class TelemetryStore : IAsyncDisposable
{
    private static readonly Lazy<bool> SqliteProvider = new(() =>
    {
        SQLitePCL.Batteries_V2.Init();
        return true;
    });

    private readonly SqliteConnection _connection;

    private TelemetryStore(SqliteConnection connection)
    {
        _connection = connection;
    }

    public static async Task<TelemetryStore> OpenAsync(
        string databasePath,
        CancellationToken cancellationToken = default)
    {
        _ = SqliteProvider.Value;
        var fullPath = Path.GetFullPath(databasePath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = fullPath,
            Mode = SqliteOpenMode.ReadWriteCreate
        }.ToString());
        await connection.OpenAsync(cancellationToken);

        var store = new TelemetryStore(connection);
        await store.InitializeAsync(cancellationToken);
        return store;
    }

    public async Task CreateSessionAsync(
        TelemetrySession session,
        CancellationToken cancellationToken = default)
    {
        await using var command = _connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO sessions (id, started_utc, track_name, track_id, layout_name, layout_id)
            VALUES ($id, $started_utc, $track_name, $track_id, $layout_name, $layout_id);
            """;
        command.Parameters.AddWithValue("$id", session.Id.ToString("D"));
        command.Parameters.AddWithValue("$started_utc", FormatTimestamp(session.StartedUtc));
        command.Parameters.AddWithValue("$track_name", session.TrackName);
        command.Parameters.AddWithValue("$track_id", (object?)session.TrackId ?? DBNull.Value);
        command.Parameters.AddWithValue("$layout_name", session.LayoutName);
        command.Parameters.AddWithValue("$layout_id", (object?)session.LayoutId ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task AppendSampleAsync(
        Guid sessionId,
        TelemetrySample sample,
        CancellationToken cancellationToken = default)
    {
        await using var command = _connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO samples (
                session_id, sequence, elapsed_seconds, simulation_time_seconds,
                speed_mps, engine_rpm, gear, throttle, brake, clutch, steering,
                longitudinal_accel_mps2, lateral_accel_mps2, vertical_accel_mps2,
                fuel_l, position_x, position_y, position_z)
            VALUES (
                $session_id, $sequence, $elapsed_seconds, $simulation_time_seconds,
                $speed_mps, $engine_rpm, $gear, $throttle, $brake, $clutch, $steering,
                $longitudinal_accel_mps2, $lateral_accel_mps2, $vertical_accel_mps2,
                $fuel_l, $position_x, $position_y, $position_z);
            """;
        command.Parameters.AddWithValue("$session_id", sessionId.ToString("D"));
        command.Parameters.AddWithValue("$sequence", sample.Sequence);
        command.Parameters.AddWithValue("$elapsed_seconds", sample.ElapsedSeconds);
        AddNullable(command, "$simulation_time_seconds", sample.SimulationTimeSeconds);
        AddNullable(command, "$speed_mps", sample.SpeedMetersPerSecond);
        AddNullable(command, "$engine_rpm", sample.EngineRpm);
        AddNullable(command, "$gear", sample.Gear);
        AddNullable(command, "$throttle", sample.Throttle);
        AddNullable(command, "$brake", sample.Brake);
        AddNullable(command, "$clutch", sample.Clutch);
        AddNullable(command, "$steering", sample.Steering);
        AddNullable(command, "$longitudinal_accel_mps2", sample.LongitudinalAcceleration);
        AddNullable(command, "$lateral_accel_mps2", sample.LateralAcceleration);
        AddNullable(command, "$vertical_accel_mps2", sample.VerticalAcceleration);
        AddNullable(command, "$fuel_l", sample.FuelLiters);
        AddNullable(command, "$position_x", sample.PositionX);
        AddNullable(command, "$position_y", sample.PositionY);
        AddNullable(command, "$position_z", sample.PositionZ);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task FinishSessionAsync(
        Guid sessionId,
        DateTimeOffset endedUtc,
        CancellationToken cancellationToken = default)
    {
        await using var command = _connection.CreateCommand();
        command.CommandText = "UPDATE sessions SET ended_utc = $ended_utc WHERE id = $id;";
        command.Parameters.AddWithValue("$id", sessionId.ToString("D"));
        command.Parameters.AddWithValue("$ended_utc", FormatTimestamp(endedUtc));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<TelemetrySessionSummary>> ListSessionsAsync(
        CancellationToken cancellationToken = default)
    {
        await using var command = _connection.CreateCommand();
        command.CommandText =
            """
            SELECT s.id, s.started_utc, s.ended_utc, s.track_name, s.layout_name,
                   COUNT(t.sequence)
            FROM sessions AS s
            LEFT JOIN samples AS t ON t.session_id = s.id
            GROUP BY s.id
            ORDER BY s.started_utc DESC;
            """;

        var sessions = new List<TelemetrySessionSummary>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            sessions.Add(new TelemetrySessionSummary(
                Guid.Parse(reader.GetString(0)),
                ParseTimestamp(reader.GetString(1)),
                reader.IsDBNull(2) ? null : ParseTimestamp(reader.GetString(2)),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetInt64(5)));
        }

        return sessions;
    }

    public async Task<IReadOnlyList<TelemetrySample>> ReadSamplesAsync(
        Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        await using var command = _connection.CreateCommand();
        command.CommandText =
            """
            SELECT sequence, elapsed_seconds, simulation_time_seconds, speed_mps,
                   engine_rpm, gear, throttle, brake, clutch, steering,
                   longitudinal_accel_mps2, lateral_accel_mps2, vertical_accel_mps2,
                   fuel_l, position_x, position_y, position_z
            FROM samples
            WHERE session_id = $session_id
            ORDER BY sequence;
            """;
        command.Parameters.AddWithValue("$session_id", sessionId.ToString("D"));

        var samples = new List<TelemetrySample>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            samples.Add(new TelemetrySample(
                reader.GetInt64(0),
                reader.GetDouble(1),
                ReadNullableDouble(reader, 2),
                ReadNullableDouble(reader, 3),
                ReadNullableDouble(reader, 4),
                ReadNullableInt32(reader, 5),
                ReadNullableDouble(reader, 6),
                ReadNullableDouble(reader, 7),
                ReadNullableDouble(reader, 8),
                ReadNullableDouble(reader, 9),
                ReadNullableDouble(reader, 10),
                ReadNullableDouble(reader, 11),
                ReadNullableDouble(reader, 12),
                ReadNullableDouble(reader, 13),
                ReadNullableDouble(reader, 14),
                ReadNullableDouble(reader, 15),
                ReadNullableDouble(reader, 16)));
        }

        return samples;
    }

    public async ValueTask DisposeAsync()
    {
        await _connection.DisposeAsync();
    }

    private async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await using var command = _connection.CreateCommand();
        command.CommandText =
            """
            PRAGMA foreign_keys = ON;
            PRAGMA journal_mode = WAL;
            PRAGMA synchronous = NORMAL;
            CREATE TABLE IF NOT EXISTS sessions (
                id TEXT PRIMARY KEY NOT NULL,
                started_utc TEXT NOT NULL,
                ended_utc TEXT,
                track_name TEXT NOT NULL,
                track_id INTEGER,
                layout_name TEXT NOT NULL,
                layout_id INTEGER
            );
            CREATE TABLE IF NOT EXISTS samples (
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
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static void AddNullable(SqliteCommand command, string name, object? value)
    {
        command.Parameters.AddWithValue(name, value ?? DBNull.Value);
    }

    private static double? ReadNullableDouble(SqliteDataReader reader, int ordinal)
    {
        return reader.IsDBNull(ordinal) ? null : reader.GetDouble(ordinal);
    }

    private static int? ReadNullableInt32(SqliteDataReader reader, int ordinal)
    {
        return reader.IsDBNull(ordinal) ? null : reader.GetInt32(ordinal);
    }

    private static string FormatTimestamp(DateTimeOffset value)
    {
        return value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
    }

    private static DateTimeOffset ParseTimestamp(string value)
    {
        return DateTimeOffset.Parse(value, CultureInfo.InvariantCulture);
    }
}
