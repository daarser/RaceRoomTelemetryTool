# RaceRoom Telemetry Tool

C#/.NET 10 CLI for recording RaceRoom shared-memory telemetry on Windows. The project can be developed and built on Linux; the game integration itself requires Windows and RaceRoom running.

## Commands

```text
dotnet run --project src/RaceRoomTelemetry.Cli -- record [--database telemetry.db]
dotnet run --project src/RaceRoomTelemetry.Cli -- sessions [--database telemetry.db]
dotnet run --project src/RaceRoomTelemetry.Cli -- export --session <id> --output session.ld [--database telemetry.db]
```

Recording waits until RaceRoom reports an active (green) session and the player has left the garage and pit lane. While waiting it does not open or write to the database. It then polls at a 20 ms target interval (50 Hz), recording available samples without interpolation. Press Ctrl+C to stop waiting or recording. Session metadata and samples are stored in SQLite.

The shared-memory reader currently supports RaceRoom API version 3.6. Its layout is based on the public [RaceRoom shared-memory API sample](https://github.com/kwstudios-sweden/r3e-api).

MoTeC `.ld` export reads a selected session directly from SQLite; it does not create an intermediate CSV. The exporter writes the channels currently captured by this tool at 50 Hz, resampling by holding the most recent value; it does not recreate every channel in the reference log. Validate generated output in MoTeC i2 on Windows before relying on it for analysis.

## Build and test

```text
dotnet build RaceRoomTelemetryTool.sln
dotnet test RaceRoomTelemetryTool.sln
dotnet publish src/RaceRoomTelemetry.Cli -c Release -r win-x64 --self-contained
```
