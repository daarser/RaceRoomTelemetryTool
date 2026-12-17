using System.Buffers.Binary;
using System.Text;

namespace RaceRoomTelemetry.Cli.Telemetry;

internal static class RaceRoomDataParser
{
    private const int SharedDataSize = 44024;
    private const int SupportedMajorVersion = 3;
    private const int SupportedMinorVersion = 6;

    // These offsets follow the published RaceRoom shared-memory v3.6 layout.
    private const int GamePausedOffset = 20;
    private const int GameInMenusOffset = 24;
    private const int GameInReplayOffset = 28;
    private const int GamePlayerInGarageOffset = 36;
    private const int TrackNameOffset = 600;
    private const int LayoutNameOffset = 664;
    private const int TrackIdOffset = 728;
    private const int LayoutIdOffset = 732;
    private const int SessionTypeOffset = 780;
    private const int SessionPhaseOffset = 796;
    private const int InPitlaneOffset = 848;
    private const int ControlTypeOffset = 1388;
    private const int SimulationTimeOffset = 48;
    private const int PositionOffset = 56;
    private const int SpeedOffset = 1392;
    private const int EngineRpsOffset = 1396;
    private const int GearOffset = 1408;
    private const int LocalAccelerationOffset = 1440;
    private const int FuelLeftOffset = 1456;
    private const int ThrottleOffset = 1500;
    private const int BrakeOffset = 1508;
    private const int ClutchOffset = 1516;
    private const int SteeringOffset = 1524;

    public static RaceRoomFrame Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length < SharedDataSize)
        {
            throw new ArgumentException(
                $"RaceRoom shared memory is too small: expected at least {SharedDataSize} bytes, got {data.Length}.",
                nameof(data));
        }

        var majorVersion = ReadInt32(data, 0);
        var minorVersion = ReadInt32(data, 4);
        if (majorVersion != SupportedMajorVersion || minorVersion != SupportedMinorVersion)
        {
            throw new NotSupportedException(
                $"RaceRoom shared-memory version {majorVersion}.{minorVersion} is unsupported; this parser supports {SupportedMajorVersion}.{SupportedMinorVersion}.");
        }

        var engineRps = ReadSingle(data, EngineRpsOffset);
        var accelerationOffset = LocalAccelerationOffset;
        var gameTime = ReadDouble(data, SimulationTimeOffset);
        var gear = ReadInt32(data, GearOffset);

        var metadata = new RaceRoomMetadata(
            ReadUtf8(data, TrackNameOffset, 64),
            ReadUtf8(data, LayoutNameOffset, 64),
            ReadNullableId(ReadInt32(data, TrackIdOffset)),
            ReadNullableId(ReadInt32(data, LayoutIdOffset)));

        var sessionState = new RaceRoomSessionState(
            ReadInt32(data, GamePausedOffset),
            ReadInt32(data, GameInMenusOffset),
            ReadInt32(data, GameInReplayOffset),
            ReadInt32(data, GamePlayerInGarageOffset),
            ReadInt32(data, SessionTypeOffset),
            ReadInt32(data, SessionPhaseOffset),
            ReadInt32(data, InPitlaneOffset),
            ReadInt32(data, ControlTypeOffset));

        var telemetry = new RaceRoomSnapshot(
            IsFiniteAndNonNegative(gameTime) ? gameTime : null,
            ToNullableNonNegative(ReadSingle(data, SpeedOffset)),
            IsFiniteAndNonNegative(engineRps) ? engineRps * (60.0 / (2.0 * Math.PI)) : null,
            gear == -2 ? null : gear,
            ToNullableNonNegative(ReadSingle(data, ThrottleOffset)),
            ToNullableNonNegative(ReadSingle(data, BrakeOffset)),
            ToNullableNonNegative(ReadSingle(data, ClutchOffset)),
            ToNullableFinite(ReadSingle(data, SteeringOffset)),
            ToNullableFinite(-ReadSingle(data, accelerationOffset + sizeof(float) * 2)),
            ToNullableFinite(ReadSingle(data, accelerationOffset)),
            ToNullableFinite(ReadSingle(data, accelerationOffset + sizeof(float))),
            ToNullableNonNegative(ReadSingle(data, FuelLeftOffset)),
            ToNullableFinite(ReadDouble(data, PositionOffset)),
            ToNullableFinite(ReadDouble(data, PositionOffset + sizeof(double))),
            ToNullableFinite(ReadDouble(data, PositionOffset + sizeof(double) * 2)));

        return new RaceRoomFrame(metadata, telemetry, sessionState);
    }

    private static int ReadInt32(ReadOnlySpan<byte> data, int offset)
    {
        return BinaryPrimitives.ReadInt32LittleEndian(data.Slice(offset, sizeof(int)));
    }

    private static float ReadSingle(ReadOnlySpan<byte> data, int offset)
    {
        return BinaryPrimitives.ReadSingleLittleEndian(data.Slice(offset, sizeof(float)));
    }

    private static double ReadDouble(ReadOnlySpan<byte> data, int offset)
    {
        return BinaryPrimitives.ReadDoubleLittleEndian(data.Slice(offset, sizeof(double)));
    }

    private static string ReadUtf8(ReadOnlySpan<byte> data, int offset, int length)
    {
        return Encoding.UTF8.GetString(data.Slice(offset, length)).TrimEnd('\0');
    }

    private static int? ReadNullableId(int value)
    {
        return value < 0 ? null : value;
    }

    private static double? ToNullableFinite(double value)
    {
        return double.IsFinite(value) ? value : null;
    }

    private static double? ToNullableFinite(float value)
    {
        return float.IsFinite(value) ? value : null;
    }

    private static double? ToNullableNonNegative(float value)
    {
        return float.IsFinite(value) && value >= 0 ? value : null;
    }

    private static bool IsFiniteAndNonNegative(double value)
    {
        return double.IsFinite(value) && value >= 0;
    }

    private static bool IsFiniteAndNonNegative(float value)
    {
        return float.IsFinite(value) && value >= 0;
    }
}

internal sealed record RaceRoomMetadata(
    string TrackName,
    string LayoutName,
    int? TrackId,
    int? LayoutId);

internal sealed record RaceRoomFrame(
    RaceRoomMetadata Metadata,
    RaceRoomSnapshot Telemetry,
    RaceRoomSessionState SessionState);

internal sealed record RaceRoomSessionState(
    int GamePaused,
    int GameInMenus,
    int GameInReplay,
    int PlayerInGarage,
    int SessionType,
    int SessionPhase,
    int InPitlane,
    int ControlType)
{
    private const int PlayerControl = 0;
    private const int GreenSessionPhase = 5;

    public bool CanStartRecording =>
        GamePaused == 0 &&
        GameInMenus == 0 &&
        GameInReplay == 0 &&
        PlayerInGarage == 0 &&
        SessionType >= 0 &&
        SessionPhase == GreenSessionPhase &&
        InPitlane == 0 &&
        ControlType == PlayerControl;
}

internal sealed record RaceRoomSnapshot(
    double? SimulationTimeSeconds,
    double? SpeedMetersPerSecond,
    double? EngineRpm,
    int? Gear,
    double? Throttle,
    double? Brake,
    double? Clutch,
    double? Steering,
    double? LongitudinalAcceleration,
    double? LateralAcceleration,
    double? VerticalAcceleration,
    double? FuelLiters,
    double? PositionX,
    double? PositionY,
    double? PositionZ);
