using RaceRoomTelemetry.Cli.Telemetry;

namespace RaceRoomTelemetry.Tests;

public sealed class RaceRoomSessionStateTests
{
    [Fact]
    public void CanStartRecordingOnlyAfterGreenSessionAndLeavingPits()
    {
        var state = ActiveOnTrack();

        Assert.True(state.CanStartRecording);
        Assert.False((state with { SessionPhase = 4 }).CanStartRecording);
        Assert.False((state with { PlayerInGarage = 1 }).CanStartRecording);
        Assert.False((state with { InPitlane = 1 }).CanStartRecording);
    }

    [Fact]
    public void DoesNotStartForMenusPausedReplayOrNonPlayerControl()
    {
        var state = ActiveOnTrack();

        Assert.False((state with { GamePaused = 1 }).CanStartRecording);
        Assert.False((state with { GameInMenus = 1 }).CanStartRecording);
        Assert.False((state with { GameInReplay = 1 }).CanStartRecording);
        Assert.False((state with { SessionType = -1 }).CanStartRecording);
        Assert.False((state with { ControlType = 1 }).CanStartRecording);
    }

    private static RaceRoomSessionState ActiveOnTrack()
    {
        return new RaceRoomSessionState(
            GamePaused: 0,
            GameInMenus: 0,
            GameInReplay: 0,
            PlayerInGarage: 0,
            SessionType: 0,
            SessionPhase: 5,
            InPitlane: 0,
            ControlType: 0);
    }
}
