using RaceRoomTelemetry.Cli.Telemetry;

namespace RaceRoomTelemetry.Tests;

public sealed class TelemetryRecorderTests
{
    [Fact]
    public async Task WaitForRaceRoomRetriesUntilSharedMemoryAppears()
    {
        var attempts = 0;
        var messages = new List<string>();
        var expectedSource = new object();

        var source = await TelemetryRecorder.WaitForRaceRoomAsync(
            () =>
            {
                if (++attempts < 3)
                {
                    throw new RaceRoomNotRunningException(
                        "RaceRoom is not running.",
                        new FileNotFoundException());
                }

                return expectedSource;
            },
            CancellationToken.None,
            messages.Add,
            TimeSpan.Zero);

        Assert.Same(expectedSource, source);
        Assert.Equal(3, attempts);
        Assert.Contains(messages, message => message.Contains("en espera", StringComparison.Ordinal));
        Assert.Contains(messages, message => message.Contains("detectado", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WaitForRaceRoomCanBeCancelledWhileWaiting()
    {
        using var cancellationSource = new CancellationTokenSource();
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var recordingTask = TelemetryRecorder.WaitForRaceRoomAsync<object>(
            () => throw new RaceRoomNotRunningException(
                "RaceRoom is not running.",
                new FileNotFoundException()),
            cancellationSource.Token,
            _ => waiting.TrySetResult(),
            TimeSpan.FromMinutes(1));

        await waiting.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellationSource.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await recordingTask);
    }
}
