using System.Diagnostics;
using RaceRoomTelemetry.Cli.Storage;

namespace RaceRoomTelemetry.Cli.Telemetry;

internal static class TelemetryRecorder
{
    private static readonly TimeSpan SampleInterval = TimeSpan.FromMilliseconds(20);

    public static async Task RecordAsync(
        RaceRoomSharedMemorySource source,
        string databasePath,
        CancellationToken cancellationToken)
    {
        Console.WriteLine("Waiting for the session to go green and the player to leave the pits...");
        using var timer = new PeriodicTimer(SampleInterval);
        RaceRoomFrame firstFrame;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            firstFrame = source.ReadFrame();
            if (firstFrame.SessionState.CanStartRecording)
            {
                break;
            }

            await timer.WaitForNextTickAsync(cancellationToken);
        }

        await using var store = await TelemetryStore.OpenAsync(databasePath, cancellationToken);
        var session = new TelemetrySession(
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            firstFrame.Metadata.TrackName,
            firstFrame.Metadata.TrackId,
            firstFrame.Metadata.LayoutName,
            firstFrame.Metadata.LayoutId);
        await store.CreateSessionAsync(session, cancellationToken);

        Console.WriteLine($"Recording session {session.Id} on {session.TrackName} / {session.LayoutName}.");
        Console.WriteLine("Target sample interval: 20 ms (50 Hz). Press Ctrl+C to stop.");

        var stopwatch = Stopwatch.StartNew();
        long sequence = 0;
        using var recordingTimer = new PeriodicTimer(SampleInterval);

        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var frame = sequence == 0 ? firstFrame : source.ReadFrame();
                var sample = CreateSample(sequence, stopwatch.Elapsed.TotalSeconds, frame.Telemetry);
                await store.AppendSampleAsync(session.Id, sample, cancellationToken);
                sequence++;

                if (sequence % 50 == 0)
                {
                    Console.WriteLine($"{sequence} samples recorded.");
                }

                await recordingTimer.WaitForNextTickAsync(cancellationToken);
            }
        }
        finally
        {
            await store.FinishSessionAsync(session.Id, DateTimeOffset.UtcNow, CancellationToken.None);
        }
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
            telemetry.PositionZ);
    }
}
