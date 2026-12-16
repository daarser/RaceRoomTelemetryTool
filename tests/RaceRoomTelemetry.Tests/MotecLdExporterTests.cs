using System.Buffers.Binary;
using System.Text;
using RaceRoomTelemetry.Cli.Export;
using RaceRoomTelemetry.Cli.Storage;

namespace RaceRoomTelemetry.Tests;

public sealed class MotecLdExporterTests
{
    [Fact]
    public void WriteCreatesMoTeCChannelsFromTelemetrySamples()
    {
        var outputPath = Path.Combine(Path.GetTempPath(), $"race-room-{Guid.NewGuid():N}.ld");
        var session = new TelemetrySessionSummary(
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow.AddSeconds(1),
            "Nürburgring",
            "Grand Prix",
            2);
        var samples = new[]
        {
            CreateSample(0, 0),
            CreateSample(1, 0.02)
        };

        try
        {
            MotecLdExporter.Write(outputPath, session, samples);
            var file = File.ReadAllBytes(outputPath);

            var metadataPointer = ReadUInt32(file, 8);
            Assert.Equal(0x40u, ReadUInt32(file, 0));
            Assert.Equal(13384u, metadataPointer);
            Assert.Equal(14u, ReadUInt32(file, 86));
            Assert.Equal(
                "Nürburgring",
                Encoding.Latin1.GetString(file, 1762, 64).TrimEnd('\0'));

            var speedChannel = ReadChannel(file, metadataPointer);
            Assert.Equal("Ground Speed", speedChannel.Name);
            Assert.Equal("km/h", speedChannel.Unit);
            Assert.Equal(2u, ReadUInt32(file, (int)metadataPointer + 12));
            Assert.Equal((ushort)0x07, ReadUInt16(file, (int)metadataPointer + 18));
            Assert.Equal((ushort)4, ReadUInt16(file, (int)metadataPointer + 20));
            Assert.Equal((ushort)50, ReadUInt16(file, (int)metadataPointer + 22));
            Assert.Equal(261f, ReadSingle(file, (int)speedChannel.DataPointer));

            var gearChannel = ReadChannel(file, speedChannel.NextPointer);
            Assert.Equal("Engine RPM", gearChannel.Name);
            var thirdChannel = ReadChannel(file, gearChannel.NextPointer);
            Assert.Equal("Gear", thirdChannel.Name);
            Assert.Equal(4f, ReadSingle(file, (int)thirdChannel.DataPointer));
        }
        finally
        {
            if (File.Exists(outputPath))
            {
                File.Delete(outputPath);
            }
        }
    }

    [Fact]
    public void WriteRejectsNonIncreasingSampleTimes()
    {
        var outputPath = Path.Combine(Path.GetTempPath(), $"race-room-{Guid.NewGuid():N}.ld");
        var session = new TelemetrySessionSummary(
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            null,
            "Test Track",
            "Grand Prix",
            2);

        Assert.Throws<InvalidDataException>(() => MotecLdExporter.Write(
            outputPath,
            session,
            new[] { CreateSample(0, 1), CreateSample(1, 1) }));
        Assert.False(File.Exists(outputPath));
    }

    private static TelemetrySample CreateSample(long sequence, double elapsedSeconds)
    {
        return new TelemetrySample(
            sequence,
            elapsedSeconds,
            100 + elapsedSeconds,
            72.5,
            6400,
            4,
            0.75,
            0.2,
            0.1,
            -0.05,
            1.2,
            0.3,
            -0.1,
            45.5,
            10,
            20,
            30);
    }

    private static uint ReadUInt32(byte[] data, int offset)
    {
        return BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset, sizeof(uint)));
    }

    private static ushort ReadUInt16(byte[] data, int offset)
    {
        return BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset, sizeof(ushort)));
    }

    private static float ReadSingle(byte[] data, int offset)
    {
        return BitConverter.Int32BitsToSingle(
            BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset, sizeof(float))));
    }

    private static ParsedChannel ReadChannel(byte[] data, uint metadataPointer)
    {
        var offset = checked((int)metadataPointer);
        return new ParsedChannel(
            ReadUInt32(data, offset + 4),
            ReadUInt32(data, offset + 8),
            ReadFixedAscii(data, offset + 32, 32),
            ReadFixedAscii(data, offset + 72, 12));
    }

    private static string ReadFixedAscii(byte[] data, int offset, int width)
    {
        return Encoding.ASCII.GetString(data, offset, width).TrimEnd('\0');
    }

    private sealed record ParsedChannel(uint NextPointer, uint DataPointer, string Name, string Unit);
}
