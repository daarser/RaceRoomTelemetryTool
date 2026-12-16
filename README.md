# RaceRoom Telemetry Tool

C#/.NET 10 CLI for recording RaceRoom shared-memory telemetry on Windows. The project can be developed and built on Linux; the game integration itself requires Windows and RaceRoom running.

## Commands

```text
dotnet run --project src/RaceRoomTelemetry.Cli -- record [--database telemetry.db]
dotnet run --project src/RaceRoomTelemetry.Cli -- sessions [--database telemetry.db]
```

Recording polls the shared-memory block at a 20 ms target interval (50 Hz). It records available samples without interpolation. Press Ctrl+C to stop. Session metadata and samples are stored in SQLite.

The shared-memory reader currently supports RaceRoom API version 3.6. Its layout is based on the public [RaceRoom shared-memory API sample](https://github.com/kwstudios-sweden/r3e-api).

Native MoTeC `.ld` export is deferred until a reference file is available. The CLI reports this explicitly rather than producing an unverified file. Once the reference is shared, validate generated output in MoTeC i2 on Windows. CSV fallback is not enabled.

## Build and test

```text
dotnet build RaceRoomTelemetryTool.sln
dotnet test RaceRoomTelemetryTool.sln
dotnet publish src/RaceRoomTelemetry.Cli -c Release -r win-x64 --self-contained
```
