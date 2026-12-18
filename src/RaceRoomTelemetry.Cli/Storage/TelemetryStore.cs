using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace RaceRoomTelemetry.Cli.Storage;

public sealed class TelemetryStore : IAsyncDisposable
{
    private const int CurrentSchemaVersion = 2;
    private const string StintSummaryQuery =
        """
        SELECT st.id, st.session_id, st.stint_number, st.started_utc,
               st.ended_utc, st.sample_frequency_hz,
               (SELECT COUNT(*) FROM samples AS sm WHERE sm.stint_id = st.id),
               (SELECT MAX(CAST(json_extract(sm.channels_json, '$."CompletedLaps"') AS INTEGER))
                       - MIN(CAST(json_extract(sm.channels_json, '$."CompletedLaps"') AS INTEGER))
                FROM samples AS sm
                WHERE sm.stint_id = st.id
                  AND CAST(json_extract(sm.channels_json, '$."CompletedLaps"') AS INTEGER) >= 0),
               (SELECT CAST(json_extract(sm.channels_json, '$."Player.TireSubtypeFront"') AS INTEGER)
                FROM samples AS sm
                WHERE sm.stint_id = st.id
                ORDER BY sm.sequence
                LIMIT 1),
               (SELECT CAST(json_extract(sm.channels_json, '$."Player.TireSubtypeRear"') AS INTEGER)
                FROM samples AS sm
                WHERE sm.stint_id = st.id
                ORDER BY sm.sequence
                LIMIT 1),
               (SELECT sm.fuel_l
                FROM samples AS sm
                WHERE sm.stint_id = st.id
                ORDER BY sm.sequence
                LIMIT 1)
        FROM stints AS st
        """;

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

        try
        {
            var store = new TelemetryStore(connection);
            await store.InitializeAsync(cancellationToken);
            return store;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    public async Task CreateSessionAsync(
        TelemetrySession session,
        CancellationToken cancellationToken = default)
    {
        await using var command = _connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO sessions (
                id, started_utc, track_name, track_id, layout_name, layout_id,
                driver_name, session_name, session_type, session_type_id,
                session_iteration, event_index, car_name, car_model_id,
                api_major_version, api_minor_version)
            VALUES (
                $id, $started_utc, $track_name, $track_id, $layout_name, $layout_id,
                $driver_name, $session_name, $session_type, $session_type_id,
                $session_iteration, $event_index, $car_name, $car_model_id,
                $api_major_version, $api_minor_version);
            """;
        command.Parameters.AddWithValue("$id", session.Id.ToString("D"));
        command.Parameters.AddWithValue("$started_utc", FormatTimestamp(session.StartedUtc));
        command.Parameters.AddWithValue("$track_name", session.TrackName);
        AddNullable(command, "$track_id", session.TrackId);
        command.Parameters.AddWithValue("$layout_name", session.LayoutName);
        AddNullable(command, "$layout_id", session.LayoutId);
        command.Parameters.AddWithValue("$driver_name", session.DriverName);
        command.Parameters.AddWithValue("$session_name", session.SessionName);
        command.Parameters.AddWithValue("$session_type", session.SessionType);
        AddNullable(command, "$session_type_id", session.SessionTypeId);
        AddNullable(command, "$session_iteration", session.SessionIteration);
        AddNullable(command, "$event_index", session.EventIndex);
        command.Parameters.AddWithValue("$car_name", session.CarName);
        AddNullable(command, "$car_model_id", session.CarModelId);
        command.Parameters.AddWithValue("$api_major_version", session.ApiMajorVersion);
        command.Parameters.AddWithValue("$api_minor_version", session.ApiMinorVersion);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task CreateStintAsync(
        TelemetryStint stint,
        CancellationToken cancellationToken = default)
    {
        await using var command = _connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO stints (
                id, session_id, stint_number, started_utc, sample_frequency_hz)
            VALUES ($id, $session_id, $stint_number, $started_utc, $sample_frequency_hz);
            """;
        command.Parameters.AddWithValue("$id", stint.Id.ToString("D"));
        command.Parameters.AddWithValue("$session_id", stint.SessionId.ToString("D"));
        command.Parameters.AddWithValue("$stint_number", stint.StintNumber);
        command.Parameters.AddWithValue("$started_utc", FormatTimestamp(stint.StartedUtc));
        command.Parameters.AddWithValue("$sample_frequency_hz", stint.SampleFrequencyHz);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task AppendSampleAsync(
        Guid stintId,
        TelemetrySample sample,
        CancellationToken cancellationToken = default)
    {
        await using var command = _connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO samples (
                stint_id, sequence, elapsed_seconds, simulation_time_seconds,
                speed_mps, engine_rpm, gear, throttle, brake, clutch, steering,
                longitudinal_accel_mps2, lateral_accel_mps2, vertical_accel_mps2,
                fuel_l, position_x, position_y, position_z, channels_json)
            VALUES (
                $stint_id, $sequence, $elapsed_seconds, $simulation_time_seconds,
                $speed_mps, $engine_rpm, $gear, $throttle, $brake, $clutch, $steering,
                $longitudinal_accel_mps2, $lateral_accel_mps2, $vertical_accel_mps2,
                $fuel_l, $position_x, $position_y, $position_z, $channels_json);
            """;
        command.Parameters.AddWithValue("$stint_id", stintId.ToString("D"));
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
        command.Parameters.AddWithValue(
            "$channels_json",
            JsonSerializer.Serialize(sample.Channels ?? new Dictionary<string, double?>()));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task FinishStintAsync(
        Guid stintId,
        DateTimeOffset endedUtc,
        CancellationToken cancellationToken = default)
    {
        await using var command = _connection.CreateCommand();
        command.CommandText = "UPDATE stints SET ended_utc = $ended_utc WHERE id = $id;";
        command.Parameters.AddWithValue("$id", stintId.ToString("D"));
        command.Parameters.AddWithValue("$ended_utc", FormatTimestamp(endedUtc));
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
        string? carFilter = null,
        CancellationToken cancellationToken = default)
    {
        await using var command = _connection.CreateCommand();
        command.CommandText =
            """
            SELECT s.id, s.started_utc, s.ended_utc, s.track_name, s.layout_name,
                   s.driver_name, s.session_name, s.session_type, s.session_type_id,
                   s.session_iteration, s.event_index, s.car_name, s.car_model_id,
                   (SELECT COUNT(*) FROM stints AS st WHERE st.session_id = s.id),
                   (SELECT COUNT(*) FROM samples AS sm
                    INNER JOIN stints AS st ON st.id = sm.stint_id
                    WHERE st.session_id = s.id)
            FROM sessions AS s
            WHERE $car_filter IS NULL OR s.car_name LIKE $car_filter
            ORDER BY s.started_utc DESC;
            """;
        command.Parameters.AddWithValue(
            "$car_filter",
            string.IsNullOrWhiteSpace(carFilter) ? DBNull.Value : $"%{carFilter.Trim()}%");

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
                reader.GetInt64(14),
                reader.GetInt32(13),
                reader.GetString(5),
                reader.GetString(6),
                reader.GetString(7),
                ReadNullableInt32(reader, 8),
                ReadNullableInt32(reader, 9),
                ReadNullableInt32(reader, 10),
                reader.GetString(11),
                ReadNullableInt32(reader, 12)));
        }

        return sessions;
    }

    public async Task<IReadOnlyList<TelemetryStintSummary>> ListStintsAsync(
        Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        await using var command = _connection.CreateCommand();
        command.CommandText = $"""
            {StintSummaryQuery}
            WHERE st.session_id = $session_id
            ORDER BY st.stint_number;
            """;
        command.Parameters.AddWithValue("$session_id", sessionId.ToString("D"));

        var stints = new List<TelemetryStintSummary>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            stints.Add(new TelemetryStintSummary(
                Guid.Parse(reader.GetString(0)),
                Guid.Parse(reader.GetString(1)),
                reader.GetInt32(2),
                ParseTimestamp(reader.GetString(3)),
                reader.IsDBNull(4) ? null : ParseTimestamp(reader.GetString(4)),
                reader.GetInt32(5),
                reader.GetInt64(6),
                ReadNullableInt32(reader, 7),
                ReadNullableInt32(reader, 8),
                ReadNullableInt32(reader, 9),
                ReadNullableDouble(reader, 10)));
        }

        return stints;
    }

    public async Task<TelemetryStintSummary?> GetStintAsync(
        Guid stintId,
        CancellationToken cancellationToken = default)
    {
        await using var command = _connection.CreateCommand();
        command.CommandText = $"""
            {StintSummaryQuery}
            WHERE st.id = $stint_id;
            """;
        command.Parameters.AddWithValue("$stint_id", stintId.ToString("D"));

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new TelemetryStintSummary(
            Guid.Parse(reader.GetString(0)),
            Guid.Parse(reader.GetString(1)),
            reader.GetInt32(2),
            ParseTimestamp(reader.GetString(3)),
            reader.IsDBNull(4) ? null : ParseTimestamp(reader.GetString(4)),
            reader.GetInt32(5),
            reader.GetInt64(6),
            ReadNullableInt32(reader, 7),
            ReadNullableInt32(reader, 8),
            ReadNullableInt32(reader, 9),
            ReadNullableDouble(reader, 10));
    }

    public async Task<IReadOnlyList<TelemetrySample>> ReadSamplesAsync(
        Guid stintId,
        CancellationToken cancellationToken = default)
    {
        await using var command = _connection.CreateCommand();
        command.CommandText =
            """
            SELECT sequence, elapsed_seconds, simulation_time_seconds, speed_mps,
                   engine_rpm, gear, throttle, brake, clutch, steering,
                   longitudinal_accel_mps2, lateral_accel_mps2, vertical_accel_mps2,
                   fuel_l, position_x, position_y, position_z, channels_json
            FROM samples
            WHERE stint_id = $stint_id
            ORDER BY sequence;
            """;
        command.Parameters.AddWithValue("$stint_id", stintId.ToString("D"));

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
                ReadNullableDouble(reader, 16),
                JsonSerializer.Deserialize<Dictionary<string, double?>>(reader.GetString(17))
                    ?? throw new InvalidDataException("A sample contains invalid channel JSON.")));
        }

        return samples;
    }

    public async ValueTask DisposeAsync()
    {
        await _connection.DisposeAsync();
    }

    private async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await using (var pragma = _connection.CreateCommand())
        {
            pragma.CommandText = """
                PRAGMA foreign_keys = ON;
                PRAGMA journal_mode = WAL;
                PRAGMA synchronous = NORMAL;
                """;
            await pragma.ExecuteNonQueryAsync(cancellationToken);
        }

        var version = await GetSchemaVersionAsync(cancellationToken);
        if (version > CurrentSchemaVersion)
        {
            throw new InvalidDataException(
                $"Database schema version {version} is newer than supported version {CurrentSchemaVersion}.");
        }

        if (version == CurrentSchemaVersion)
        {
            return;
        }

        var hasSessions = await TableExistsAsync("sessions", cancellationToken);
        var hasSamples = await TableExistsAsync("samples", cancellationToken);
        if (hasSessions != hasSamples)
        {
            throw new InvalidDataException("The existing database has an incomplete telemetry schema.");
        }

        using var transaction = _connection.BeginTransaction();
        if (hasSessions)
        {
            await MigrateLegacySchemaAsync(transaction, cancellationToken);
        }
        else
        {
            await CreateCurrentSchemaAsync(transaction, cancellationToken);
        }

        await ExecuteAsync(
            "PRAGMA user_version = 2;",
            transaction,
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task CreateCurrentSchemaAsync(
        SqliteTransaction transaction,
        CancellationToken cancellationToken)
    {
        await ExecuteAsync(
            """
            CREATE TABLE sessions (
                id TEXT PRIMARY KEY NOT NULL,
                started_utc TEXT NOT NULL,
                ended_utc TEXT,
                track_name TEXT NOT NULL,
                track_id INTEGER,
                layout_name TEXT NOT NULL,
                layout_id INTEGER,
                driver_name TEXT NOT NULL,
                session_name TEXT NOT NULL,
                session_type TEXT NOT NULL,
                session_type_id INTEGER,
                session_iteration INTEGER,
                event_index INTEGER,
                car_name TEXT NOT NULL,
                car_model_id INTEGER,
                api_major_version INTEGER NOT NULL,
                api_minor_version INTEGER NOT NULL
            );
            CREATE TABLE stints (
                id TEXT PRIMARY KEY NOT NULL,
                session_id TEXT NOT NULL REFERENCES sessions(id) ON DELETE CASCADE,
                stint_number INTEGER NOT NULL CHECK (stint_number > 0),
                started_utc TEXT NOT NULL,
                ended_utc TEXT,
                sample_frequency_hz INTEGER NOT NULL CHECK (sample_frequency_hz > 0),
                UNIQUE(session_id, stint_number)
            );
            CREATE TABLE samples (
                stint_id TEXT NOT NULL REFERENCES stints(id) ON DELETE CASCADE,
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
                channels_json TEXT NOT NULL,
                PRIMARY KEY (stint_id, sequence)
            );
            CREATE INDEX ix_sessions_car_name ON sessions(car_name);
            CREATE INDEX ix_stints_session_id ON stints(session_id);
            CREATE INDEX ix_samples_stint_id ON samples(stint_id);
            """,
            transaction,
            cancellationToken);
    }

    private async Task MigrateLegacySchemaAsync(
        SqliteTransaction transaction,
        CancellationToken cancellationToken)
    {
        await ExecuteAsync(
            """
            ALTER TABLE sessions ADD COLUMN driver_name TEXT NOT NULL DEFAULT 'Unknown';
            ALTER TABLE sessions ADD COLUMN session_name TEXT NOT NULL DEFAULT '';
            ALTER TABLE sessions ADD COLUMN session_type TEXT NOT NULL DEFAULT 'Unknown';
            ALTER TABLE sessions ADD COLUMN session_type_id INTEGER;
            ALTER TABLE sessions ADD COLUMN session_iteration INTEGER;
            ALTER TABLE sessions ADD COLUMN event_index INTEGER;
            ALTER TABLE sessions ADD COLUMN car_name TEXT NOT NULL DEFAULT 'Unknown';
            ALTER TABLE sessions ADD COLUMN car_model_id INTEGER;
            ALTER TABLE sessions ADD COLUMN api_major_version INTEGER NOT NULL DEFAULT 3;
            ALTER TABLE sessions ADD COLUMN api_minor_version INTEGER NOT NULL DEFAULT 6;
            UPDATE sessions SET session_name = track_name;

            CREATE TABLE stints (
                id TEXT PRIMARY KEY NOT NULL,
                session_id TEXT NOT NULL REFERENCES sessions(id) ON DELETE CASCADE,
                stint_number INTEGER NOT NULL CHECK (stint_number > 0),
                started_utc TEXT NOT NULL,
                ended_utc TEXT,
                sample_frequency_hz INTEGER NOT NULL CHECK (sample_frequency_hz > 0),
                UNIQUE(session_id, stint_number)
            );
            INSERT INTO stints (id, session_id, stint_number, started_utc, ended_utc, sample_frequency_hz)
            SELECT id, id, 1, started_utc, ended_utc, 50 FROM sessions;

            ALTER TABLE samples RENAME TO samples_legacy;
            CREATE TABLE samples (
                stint_id TEXT NOT NULL REFERENCES stints(id) ON DELETE CASCADE,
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
                channels_json TEXT NOT NULL,
                PRIMARY KEY (stint_id, sequence)
            );
            INSERT INTO samples (
                stint_id, sequence, elapsed_seconds, simulation_time_seconds,
                speed_mps, engine_rpm, gear, throttle, brake, clutch, steering,
                longitudinal_accel_mps2, lateral_accel_mps2, vertical_accel_mps2,
                fuel_l, position_x, position_y, position_z, channels_json)
            SELECT
                session_id, sequence, elapsed_seconds, simulation_time_seconds,
                speed_mps, engine_rpm, gear, throttle, brake, clutch, steering,
                longitudinal_accel_mps2, lateral_accel_mps2, vertical_accel_mps2,
                fuel_l, position_x, position_y, position_z, '{}'
            FROM samples_legacy;
            DROP TABLE samples_legacy;

            CREATE INDEX ix_sessions_car_name ON sessions(car_name);
            CREATE INDEX ix_stints_session_id ON stints(session_id);
            CREATE INDEX ix_samples_stint_id ON samples(stint_id);
            """,
            transaction,
            cancellationToken);
    }

    private async Task<int> GetSchemaVersionAsync(CancellationToken cancellationToken)
    {
        await using var command = _connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    private async Task<bool> TableExistsAsync(string tableName, CancellationToken cancellationToken)
    {
        await using var command = _connection.CreateCommand();
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = $name);";
        command.Parameters.AddWithValue("$name", tableName);
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture) != 0;
    }

    private async Task ExecuteAsync(
        string sql,
        SqliteTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using var command = _connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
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
