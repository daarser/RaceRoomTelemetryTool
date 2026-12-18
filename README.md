# RaceRoom Telemetry Tool

C#/.NET 10 telemetry recorder for RaceRoom. The solution includes a CLI and a simple Avalonia desktop application. Develop and build on Linux; live RaceRoom capture requires Windows.

## Desktop application

```text
dotnet run --project src/RaceRoomTelemetry.App
```

The window provides recording controls, a remembered auto-start option, 20/50 Hz sampling selection, a car-name filter, and a session/stint tree. Stint rows show stint number, completed laps, compound and starting fuel; sample count is not displayed. RaceRoom's shared-memory API does not expose a dry/wet tire indicator, so that field is shown as unavailable. Select a stint to export one `.ld`, or a session to export one file per stint. Use **Seleccionar...** to choose and remember the export folder. The 200 Hz option is omitted until it can be verified against RaceRoom's actual shared-memory update rate.

## CLI

```text
dotnet run --project src/RaceRoomTelemetry.Cli -- record [--database telemetry.db]
dotnet run --project src/RaceRoomTelemetry.Cli -- sessions [--database telemetry.db]
dotnet run --project src/RaceRoomTelemetry.Cli -- export --stint <id> --output stint.ld [--database telemetry.db]
dotnet run --project src/RaceRoomTelemetry.Cli -- export --session <id> --output <directory> [--database telemetry.db]
```

Recording stays on standby and retries every two seconds if RaceRoom has not started yet. Once the shared memory is available, it waits for a green session and for the player to leave the garage and pit lane before creating database rows. A session can contain multiple stints; each stint starts when the player leaves the pits and ends on pit entry. A checkered session ends after the current stint returns to the pits. Ctrl+C stops the CLI recorder.

## Storage and telemetry

SQLite schema version 2 relates `sessions` to `stints` (one-to-many), with `samples` linked to a stint. Existing databases are migrated in place: each prior session becomes one legacy stint and its samples are preserved. Session metadata includes driver, event/track, session type, and car.

Common channels remain typed sample columns for querying and MoTeC export. Each sample also stores all numeric scalar fields exposed by the RaceRoom v3.6 shared-memory layout in `channels_json`; this lets the schema retain new channel values without adding a database column for each API update. Driver/opponent arrays are not recorded; the capture is for the player's car.

MoTeC export emits a `.ld` and companion `.ldx` per stint. The `.ld` includes captured RaceRoom channels, lap number and lap distance, plus aliases for channels available in the supplied MoTeC worksheets (for example corrected speed, G forces, engine temperatures and suspension data). The `.ldx` contains lap-beacon markers derived from completed-lap changes so MoTeC separates each lap. Worksheet channels without an equivalent RaceRoom signal are not synthesized. Exports use the stint's selected sampling rate. Validate files in MoTeC i2 on Windows before relying on them for analysis.

The shared-memory structure is based on the public-domain [RaceRoom API sample](https://github.com/kwstudios-sweden/r3e-api). Car names are resolved using the public-domain [RaceRoom car catalog](https://github.com/kwstudios-sweden/r3e-spectator-overlay).

## Build, test, and publish

```text
dotnet build RaceRoomTelemetryTool.sln
dotnet test RaceRoomTelemetryTool.sln
dotnet publish src/RaceRoomTelemetry.App -c Release -r win-x64 --self-contained
```
