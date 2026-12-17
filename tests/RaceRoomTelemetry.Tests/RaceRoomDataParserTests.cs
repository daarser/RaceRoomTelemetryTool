using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using RaceRoomTelemetry.Cli.Telemetry;
using R3E.Data;

namespace RaceRoomTelemetry.Tests;

public sealed class RaceRoomDataParserTests
{
    [Fact]
    public void ParseReadsMetadataAndConvertsTelemetry()
    {
        var data = CreateSharedMemoryBlock();
        Encoding.UTF8.GetBytes("Test Track").CopyTo(data, 600);
        Encoding.UTF8.GetBytes("Grand Prix").CopyTo(data, 664);
        WriteInt32(data, 728, 12);
        WriteInt32(data, 732, 3);
        WriteInt32(data, 780, 0);
        WriteInt32(data, 796, 5);
        WriteInt32(data, 848, 0);
        WriteInt32(data, 1388, 0);
        Encoding.UTF8.GetBytes("Test Driver").CopyTo(
            data,
            Marshal.OffsetOf<Shared>(nameof(Shared.PlayerName)).ToInt32());
        var vehicleInfoOffset = Marshal.OffsetOf<Shared>(nameof(Shared.VehicleInfo)).ToInt32();
        var modelIdOffset = vehicleInfoOffset +
                            Marshal.OffsetOf<DriverInfo>(nameof(DriverInfo.ModelId)).ToInt32();
        WriteInt32(data, modelIdOffset, 252);
        WriteDouble(data, 48, 123.5);
        WriteDouble(data, 56, 1000.25);
        WriteDouble(data, 64, 2.5);
        WriteDouble(data, 72, -40.75);
        WriteSingle(data, 1392, 50);
        WriteSingle(data, 1396, 2 * MathF.PI);
        WriteInt32(data, 1408, 4);
        WriteSingle(data, 1440, 1.25f);
        WriteSingle(data, 1444, 2.5f);
        WriteSingle(data, 1448, -3.75f);
        WriteSingle(data, 1456, 44.5f);
        WriteSingle(data, 1500, 0.75f);
        WriteSingle(data, 1508, 0.25f);
        WriteSingle(data, 1516, 0.5f);
        WriteSingle(data, 1524, -0.1f);

        var frame = RaceRoomDataParser.Parse(data);

        Assert.Equal("Test Track", frame.Metadata.TrackName);
        Assert.Equal("Grand Prix", frame.Metadata.LayoutName);
        Assert.Equal(12, frame.Metadata.TrackId);
        Assert.Equal(3, frame.Metadata.LayoutId);
        Assert.Equal("Test Track", frame.Metadata.SessionName);
        Assert.Equal("Practice", frame.Metadata.SessionType);
        Assert.Equal("Test Driver", frame.Metadata.DriverName);
        Assert.Equal("Aquila CR1 Sports GT", frame.Metadata.CarName);
        Assert.True(frame.SessionState.CanStartRecording);
        Assert.True(frame.Telemetry.Channels.Count > 100);
        Assert.Equal(123.5, frame.Telemetry.Channels["Player.GameSimulationTime"]);
        Assert.Equal(123.5, frame.Telemetry.SimulationTimeSeconds!.Value);
        Assert.Equal(50, frame.Telemetry.SpeedMetersPerSecond!.Value);
        Assert.Equal(60, frame.Telemetry.EngineRpm!.Value, precision: 4);
        Assert.Equal(4, frame.Telemetry.Gear);
        Assert.Equal(0.75, frame.Telemetry.Throttle!.Value);
        Assert.Equal(0.25, frame.Telemetry.Brake!.Value);
        Assert.Equal(0.5, frame.Telemetry.Clutch!.Value);
        Assert.Equal(-0.1, frame.Telemetry.Steering!.Value, precision: 6);
        Assert.Equal(3.75, frame.Telemetry.LongitudinalAcceleration!.Value);
        Assert.Equal(1.25, frame.Telemetry.LateralAcceleration!.Value);
        Assert.Equal(2.5, frame.Telemetry.VerticalAcceleration!.Value);
        Assert.Equal(44.5, frame.Telemetry.FuelLiters!.Value);
        Assert.Equal(1000.25, frame.Telemetry.PositionX!.Value);
        Assert.Equal(2.5, frame.Telemetry.PositionY!.Value);
        Assert.Equal(-40.75, frame.Telemetry.PositionZ!.Value);
    }

    [Fact]
    public void ParseRejectsUnsupportedSharedMemoryVersion()
    {
        var data = CreateSharedMemoryBlock();
        WriteInt32(data, 4, 7);

        Assert.Throws<NotSupportedException>(() => RaceRoomDataParser.Parse(data));
    }

    [Fact]
    public void ParsePreservesSentinelsAsUnavailableValues()
    {
        var data = CreateSharedMemoryBlock();
        WriteDouble(data, 48, -1);
        WriteSingle(data, 1392, -1);
        WriteSingle(data, 1396, -1);
        WriteInt32(data, 1408, -2);
        WriteInt32(data, 796, 4);
        WriteInt32(data, 848, 1);
        WriteSingle(data, 1456, -1);
        WriteSingle(data, 1500, -1);
        WriteSingle(data, 1508, -1);
        WriteSingle(data, 1516, -1);
        WriteSingle(data, 1524, -0.25f);

        var frame = RaceRoomDataParser.Parse(data);

        Assert.Null(frame.Telemetry.SimulationTimeSeconds);
        Assert.Null(frame.Telemetry.SpeedMetersPerSecond);
        Assert.Null(frame.Telemetry.EngineRpm);
        Assert.Null(frame.Telemetry.Gear);
        Assert.Null(frame.Telemetry.FuelLiters);
        Assert.Null(frame.Telemetry.Throttle);
        Assert.Null(frame.Telemetry.Brake);
        Assert.Null(frame.Telemetry.Clutch);
        Assert.Equal(-0.25, frame.Telemetry.Steering!.Value, precision: 6);
        Assert.False(frame.SessionState.CanStartRecording);
    }

    [Fact]
    public void ParseRejectsTruncatedSharedMemoryBlock()
    {
        Assert.Throws<ArgumentException>(() => RaceRoomDataParser.Parse(new byte[16]));
    }

    private static byte[] CreateSharedMemoryBlock()
    {
        var data = new byte[44024];
        WriteInt32(data, 0, 3);
        WriteInt32(data, 4, 6);
        return data;
    }

    private static void WriteInt32(byte[] data, int offset, int value)
    {
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(offset), value);
    }

    private static void WriteSingle(byte[] data, int offset, float value)
    {
        BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(offset), value);
    }

    private static void WriteDouble(byte[] data, int offset, double value)
    {
        BinaryPrimitives.WriteDoubleLittleEndian(data.AsSpan(offset), value);
    }
}
