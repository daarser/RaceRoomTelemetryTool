using System.Buffers.Binary;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using R3E.Data;

namespace RaceRoomTelemetry.Cli.Telemetry;

internal static class RaceRoomDataParser
{
    private const int SharedDataSize = 44024;
    private const int SupportedMajorVersion = 3;
    private const int SupportedMinorVersion = 6;
    private static readonly IReadOnlyList<ChannelField> ChannelFields = CreateChannelFields();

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
    private const int EventIndexOffset = 776;
    private const int SessionIterationOffset = 784;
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

        var trackName = ReadUtf8(data, TrackNameOffset, 64);
        var layoutName = ReadUtf8(data, LayoutNameOffset, 64);
        var vehicleInfoOffset = Marshal.OffsetOf<Shared>(nameof(Shared.VehicleInfo)).ToInt32();
        var playerNameOffset = Marshal.OffsetOf<Shared>(nameof(Shared.PlayerName)).ToInt32();
        var modelIdOffset = vehicleInfoOffset +
                            Marshal.OffsetOf<DriverInfo>(nameof(DriverInfo.ModelId)).ToInt32();
        var modelId = ReadNullableId(ReadInt32(data, modelIdOffset));
        var sessionType = ReadInt32(data, SessionTypeOffset);

        var metadata = new RaceRoomMetadata(
            trackName,
            layoutName,
            ReadNullableId(ReadInt32(data, TrackIdOffset)),
            ReadNullableId(ReadInt32(data, LayoutIdOffset)),
            ReadUtf8(data, playerNameOffset, 64),
            trackName,
            GetSessionTypeName(sessionType),
            ReadNullableId(sessionType),
            ReadNullableId(ReadInt32(data, SessionIterationOffset)),
            ReadNullableId(ReadInt32(data, EventIndexOffset)),
            RaceRoomCarCatalog.GetCarName(modelId),
            modelId,
            majorVersion,
            minorVersion);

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
            ToNullableFinite(ReadDouble(data, PositionOffset + sizeof(double) * 2)),
            ReadChannels(data));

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

    private static IReadOnlyDictionary<string, double?> ReadChannels(ReadOnlySpan<byte> data)
    {
        var channels = new Dictionary<string, double?>(ChannelFields.Count, StringComparer.Ordinal);
        foreach (var channel in ChannelFields)
        {
            channels.Add(channel.Name, ReadNumeric(data, channel.Offset, channel.Type));
        }

        return channels;
    }

    private static IReadOnlyList<ChannelField> CreateChannelFields()
    {
        var fields = new List<ChannelField>();
        AddChannelFields(typeof(Shared), 0, string.Empty, fields);
        return fields;
    }

    private static void AddChannelFields(
        Type type,
        int baseOffset,
        string prefix,
        ICollection<ChannelField> fields)
    {
        foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public))
        {
            if (field.Name.StartsWith("Unused", StringComparison.Ordinal) ||
                field.FieldType.IsArray ||
                field.FieldType == typeof(string))
            {
                continue;
            }

            var offset = checked(baseOffset + Marshal.OffsetOf(type, field.Name).ToInt32());
            var fieldType = field.FieldType;
            var name = string.IsNullOrEmpty(prefix) ? field.Name : $"{prefix}.{field.Name}";

            if (IsNumericType(fieldType))
            {
                fields.Add(new ChannelField(name, offset, fieldType));
            }
            else if (fieldType.IsValueType && !fieldType.IsPrimitive)
            {
                AddChannelFields(fieldType, offset, name, fields);
            }
        }
    }

    private static bool IsNumericType(Type type)
    {
        if (type.IsEnum)
        {
            type = Enum.GetUnderlyingType(type);
        }

        return type == typeof(byte) ||
               type == typeof(sbyte) ||
               type == typeof(short) ||
               type == typeof(ushort) ||
               type == typeof(int) ||
               type == typeof(uint) ||
               type == typeof(long) ||
               type == typeof(ulong) ||
               type == typeof(float) ||
               type == typeof(double);
    }

    private static double? ReadNumeric(ReadOnlySpan<byte> data, int offset, Type type)
    {
        if (type.IsEnum)
        {
            type = Enum.GetUnderlyingType(type);
        }

        double value = type == typeof(byte)
            ? data[offset]
            : type == typeof(sbyte)
                ? (sbyte)data[offset]
                : type == typeof(short)
                    ? BinaryPrimitives.ReadInt16LittleEndian(data.Slice(offset, sizeof(short)))
                    : type == typeof(ushort)
                        ? BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset, sizeof(ushort)))
                        : type == typeof(int)
                            ? BinaryPrimitives.ReadInt32LittleEndian(data.Slice(offset, sizeof(int)))
                            : type == typeof(uint)
                                ? BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(offset, sizeof(uint)))
                                : type == typeof(long)
                                    ? BinaryPrimitives.ReadInt64LittleEndian(data.Slice(offset, sizeof(long)))
                                    : type == typeof(ulong)
                                        ? BinaryPrimitives.ReadUInt64LittleEndian(data.Slice(offset, sizeof(ulong)))
                                        : type == typeof(float)
                                            ? BinaryPrimitives.ReadSingleLittleEndian(data.Slice(offset, sizeof(float)))
                                            : BinaryPrimitives.ReadDoubleLittleEndian(data.Slice(offset, sizeof(double)));

        return double.IsFinite(value) ? value : null;
    }

    private static string GetSessionTypeName(int sessionType)
    {
        return sessionType switch
        {
            0 => "Practice",
            1 => "Qualifying",
            2 => "Race",
            3 => "Warmup",
            _ => "Unknown"
        };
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
    int? LayoutId,
    string DriverName,
    string SessionName,
    string SessionType,
    int? SessionTypeId,
    int? SessionIteration,
    int? EventIndex,
    string CarName,
    int? CarModelId,
    int ApiMajorVersion,
    int ApiMinorVersion);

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

    public bool IsInPits => PlayerInGarage == 1 || InPitlane == 1;

    public bool IsCheckered => SessionPhase == 6;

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
    double? PositionZ,
    IReadOnlyDictionary<string, double?> Channels);

internal sealed record ChannelField(string Name, int Offset, Type Type);
