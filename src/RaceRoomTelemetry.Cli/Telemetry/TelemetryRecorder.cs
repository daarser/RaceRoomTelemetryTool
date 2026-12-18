using System.Diagnostics;
using System.Runtime.Versioning;
using RaceRoomTelemetry.Cli.Storage;

namespace RaceRoomTelemetry.Cli.Telemetry;

public static class TelemetryRecorder
{
    [SupportedOSPlatform("windows")]
    public static async Task RecordAsync(
        string databasePath,
        int sampleFrequencyHz,
        CancellationToken cancellationToken,
        Action<string>? statusCallback = null,
        Action? stintCompletedCallback = null)
    {
        if (sampleFrequencyHz is not (20 or 50))
        {
            throw new ArgumentOutOfRangeException(
                nameof(sampleFrequencyHz),
                "RaceRoom recording currently supports 20 Hz and 50 Hz.");
        }

        using var source = RaceRoomSharedMemorySource.Open();
        await RecordAsync(
            source,
            databasePath,
            sampleFrequencyHz,
            cancellationToken,
            statusCallback,
            stintCompletedCallback);
    }

    internal static async Task RecordAsync(
        RaceRoomSharedMemorySource source,
        string databasePath,
        int sampleFrequencyHz,
        CancellationToken cancellationToken,
        Action<string>? statusCallback = null,
        Action? stintCompletedCallback = null)
    {
        void Report(string message)
        {
            Console.WriteLine(message);
            statusCallback?.Invoke(message);
        }

        var sampleInterval = TimeSpan.FromSeconds(1d / sampleFrequencyHz);
        using var timer = new PeriodicTimer(sampleInterval);
        TelemetryStore? store = null;
        TelemetrySession? session = null;
        TelemetryStint? stint = null;
        var nextStintNumber = 1;
        long sequence = 0;
        Stopwatch? stintTimer = null;

        Report("Waiting for the session to go green and the player to leave the pits...");

        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var frame = source.ReadFrame();

                if (stint is not null && frame.SessionState.IsInPits)
                {
                    await store!.FinishStintAsync(stint.Id, DateTimeOffset.UtcNow, CancellationToken.None);
                    stintCompletedCallback?.Invoke();
                    Report($"Stint {stint.StintNumber} finished ({sequence} samples).");
                    stint = null;
                    stintTimer = null;

                    if (frame.SessionState.IsCheckered)
                    {
                        await store.FinishSessionAsync(session!.Id, DateTimeOffset.UtcNow, CancellationToken.None);
                        session = null;
                        nextStintNumber = 1;
                    }
                }

                if (stint is null)
                {
                    if (session is not null && !BelongsToSameSession(session, frame.Metadata))
                    {
                        await store!.FinishSessionAsync(
                            session.Id,
                            DateTimeOffset.UtcNow,
                            CancellationToken.None);
                        session = null;
                        nextStintNumber = 1;
                    }

                    if (frame.SessionState.CanStartRecording)
                    {
                        store ??= await TelemetryStore.OpenAsync(databasePath, cancellationToken);
                        if (session is null)
                        {
                            session = CreateSession(frame.Metadata);
                            await store.CreateSessionAsync(session, cancellationToken);
                            Report(
                                $"Recording {session.SessionType} on {session.TrackName} for {session.DriverName} in {session.CarName}.");
                        }

                        stint = new TelemetryStint(
                            Guid.NewGuid(),
                            session.Id,
                            nextStintNumber++,
                            DateTimeOffset.UtcNow,
                            sampleFrequencyHz);
                        await store.CreateStintAsync(stint, cancellationToken);
                        sequence = 0;
                        stintTimer = Stopwatch.StartNew();
                        Report($"Stint {stint.StintNumber} started at {sampleFrequencyHz} Hz.");
                    }
                }

                if (stint is not null && !frame.SessionState.IsInPits)
                {
                    var sample = CreateSample(sequence, stintTimer!.Elapsed.TotalSeconds, frame.Telemetry);
                    await store!.AppendSampleAsync(stint.Id, sample, cancellationToken);
                    sequence++;
                }

                await timer.WaitForNextTickAsync(cancellationToken);
            }
        }
        finally
        {
            if (stint is not null && store is not null)
            {
                await store.FinishStintAsync(stint.Id, DateTimeOffset.UtcNow, CancellationToken.None);
            }

            if (session is not null && store is not null)
            {
                await store.FinishSessionAsync(session.Id, DateTimeOffset.UtcNow, CancellationToken.None);
            }

            if (store is not null)
            {
                await store.DisposeAsync();
            }
        }
    }

    private static TelemetrySession CreateSession(RaceRoomMetadata metadata)
    {
        return new TelemetrySession(
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            metadata.TrackName,
            metadata.TrackId,
            metadata.LayoutName,
            metadata.LayoutId,
            metadata.DriverName,
            metadata.SessionName,
            metadata.SessionType,
            metadata.SessionTypeId,
            metadata.SessionIteration,
            metadata.EventIndex,
            metadata.CarName,
            metadata.CarModelId,
            metadata.ApiMajorVersion,
            metadata.ApiMinorVersion);
    }

    private static bool BelongsToSameSession(TelemetrySession session, RaceRoomMetadata metadata)
    {
        return session.TrackId == metadata.TrackId &&
               session.LayoutId == metadata.LayoutId &&
               session.SessionTypeId == metadata.SessionTypeId &&
               session.SessionIteration == metadata.SessionIteration &&
               session.EventIndex == metadata.EventIndex;
    }

    private static TelemetrySample CreateSample(
        long sequence,
        double elapsedSeconds,
        RaceRoomSnapshot telemetry)
    {
        return new TelemetrySample(
            sequence,
            elapsedSeconds,
            telemetry.SimulationTimeSeconds,
            telemetry.SpeedMetersPerSecond,
            telemetry.EngineRpm,
            telemetry.Gear,
            telemetry.Throttle,
            telemetry.Brake,
            telemetry.Clutch,
            telemetry.Steering,
            telemetry.LongitudinalAcceleration,
            telemetry.LateralAcceleration,
            telemetry.VerticalAcceleration,
            telemetry.FuelLiters,
            telemetry.PositionX,
            telemetry.PositionY,
            telemetry.PositionZ,
            telemetry.Channels);
    }
}
