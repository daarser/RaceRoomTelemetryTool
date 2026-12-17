using System.Buffers.Binary;
using System.Text;
using System.Xml.Linq;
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
        var stint = new TelemetryStintSummary(
            Guid.NewGuid(),
            session.Id,
            1,
            session.StartedUtc,
            DateTimeOffset.UtcNow.AddSeconds(1),
            50,
            2);
        var samples = new[]
        {
            CreateSample(0, 0),
            CreateSample(1, 0.02)
        };

        try
        {
            MotecLdExporter.Write(outputPath, session, stint, samples);
            var file = File.ReadAllBytes(outputPath);

            var metadataPointer = ReadUInt32(file, 8);
            Assert.Equal(0x40u, ReadUInt32(file, 0));
            Assert.Equal(13384u, metadataPointer);
            Assert.Equal(19u, ReadUInt32(file, 86));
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

            var metadataPath = Path.ChangeExtension(outputPath, ".ldx");
            if (File.Exists(metadataPath))
            {
                File.Delete(metadataPath);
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
        var stint = new TelemetryStintSummary(
            Guid.NewGuid(),
            session.Id,
            1,
            session.StartedUtc,
            null,
            50,
            2);

        Assert.Throws<InvalidDataException>(() => MotecLdExporter.Write(
            outputPath,
            session,
            stint,
            new[] { CreateSample(0, 1), CreateSample(1, 1) }));
        Assert.False(File.Exists(outputPath));
    }

    [Fact]
    public void WriteExportsAllRaceRoomChannelsAndUsesStintFrequency()
    {
        var outputPath = Path.Combine(Path.GetTempPath(), $"race-room-{Guid.NewGuid():N}.ld");
        var session = new TelemetrySessionSummary(
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            null,
            "Test Track",
            "Practice",
            2);
        var stint = new TelemetryStintSummary(
            Guid.NewGuid(),
            session.Id,
            2,
            session.StartedUtc.AddSeconds(5),
            null,
            20,
            2);
        var samples = new[]
        {
            CreateSample(0, 0) with
            {
                Channels = new Dictionary<string, double?>
                {
                    ["CompletedLaps"] = 2,
                    ["LapDistance"] = 100
                }
            },
            CreateSample(1, 0.05) with
            {
                Channels = new Dictionary<string, double?>
                {
                    ["CompletedLaps"] = 2,
                    ["LapDistance"] = 101,
                    ["Player.TireLoad.FrontLeft"] = 455
                }
            }
        };

        try
        {
            MotecLdExporter.Write(outputPath, session, stint, samples);
            var file = File.ReadAllBytes(outputPath);
            var firstChannel = ReadChannel(file, ReadUInt32(file, 8));
            Assert.Equal(24u, ReadUInt32(file, 86));
            Assert.Equal((ushort)20, ReadUInt16(file, (int)ReadUInt32(file, 8) + 22));

            var channelPointer = firstChannel.NextPointer;
            ParsedChannel? lapNumber = null;
            ParsedChannel? lapDistance = null;
            ParsedChannel? tireLoad = null;
            while (channelPointer != 0)
            {
                var channel = ReadChannel(file, channelPointer);
                if (channel.Name == "Lap Number")
                {
                    lapNumber = channel;
                }
                else if (channel.Name == "Lap Distance")
                {
                    lapDistance = channel;
                }
                else if (channel.Name == "Player TireLoad FrontLeft")
                {
                    tireLoad = channel;
                }

                channelPointer = channel.NextPointer;
            }

            Assert.NotNull(lapNumber);
            Assert.Equal(3f, ReadSingle(file, (int)lapNumber!.DataPointer));
            Assert.NotNull(lapDistance);
            Assert.Equal(100f, ReadSingle(file, (int)lapDistance!.DataPointer));
            Assert.NotNull(tireLoad);
            Assert.Equal(455f, ReadSingle(file, (int)tireLoad!.DataPointer + sizeof(float)));
        }
        finally
        {
            if (File.Exists(outputPath))
            {
                File.Delete(outputPath);
            }

            var metadataPath = Path.ChangeExtension(outputPath, ".ldx");
            if (File.Exists(metadataPath))
            {
                File.Delete(metadataPath);
            }
        }
    }

    [Fact]
    public void WriteMapsAvailableRaceRoomValuesToWorksheetChannelNames()
    {
        var outputPath = Path.Combine(Path.GetTempPath(), $"race-room-{Guid.NewGuid():N}.ld");
        var session = new TelemetrySessionSummary(
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            null,
            "Test Track",
            "Practice",
            2);
        var stint = new TelemetryStintSummary(
            Guid.NewGuid(),
            session.Id,
            1,
            session.StartedUtc,
            null,
            50,
            2);
        var channels = new Dictionary<string, double?>
        {
            ["Player.SteerInputRaw"] = 0.5,
            ["Player.SteerLockDegrees"] = 360,
            ["Player.BrakeBias"] = 0.3,
            ["Player.EngineTemp"] = 95,
            ["Player.EngineOilTemp"] = 110,
            ["Player.EngineOilPressure"] = 350,
            ["Player.FuelPressure"] = 240,
            ["Player.BrakeTemp.FrontLeft.CurrentTemp"] = 550,
            ["Player.SuspensionDeflection.FrontLeft"] = 0.03,
            ["Player.SuspensionVelocity.FrontLeft"] = -0.4,
            ["Player.TireTemp.FrontLeft.CurrentTemp.Center"] = 81
        };
        var samples = new[]
        {
            CreateSample(0, 0) with { Channels = channels },
            CreateSample(1, 0.02) with { Channels = channels }
        };

        try
        {
            MotecLdExporter.Write(outputPath, session, stint, samples);
            var file = File.ReadAllBytes(outputPath);
            var metadataPointer = ReadUInt32(file, 8);

            AssertChannel(file, metadataPointer, "Corr Speed", "km/h", 261f);
            AssertChannel(file, metadataPointer, "G Force Long", "G", (float)(1.2 / 9.80665));
            AssertChannel(file, metadataPointer, "Steered Angle", "deg", 180f);
            AssertChannel(file, metadataPointer, "Brake Status", "", 1f);
            AssertChannel(file, metadataPointer, "Brake Bias Setting", "%", 30f);
            AssertChannel(file, metadataPointer, "Engine Temp", "C", 95f);
            AssertChannel(file, metadataPointer, "Eng Oil Temp", "C", 110f);
            AssertChannel(file, metadataPointer, "Eng Oil Pres", "kPa", 350f);
            AssertChannel(file, metadataPointer, "Fuel Pres", "kPa", 240f);
            AssertChannel(file, metadataPointer, "Brake Temp FL", "C", 550f);
            AssertChannel(file, metadataPointer, "Susp Pos FL", "mm", 30f);
            AssertChannel(file, metadataPointer, "Damper Vel FL", "mm/s", -400f);
            AssertChannel(file, metadataPointer, "Tyre Temp FL Centre", "C", 81f);
        }
        finally
        {
            if (File.Exists(outputPath))
            {
                File.Delete(outputPath);
            }

            var metadataPath = Path.ChangeExtension(outputPath, ".ldx");
            if (File.Exists(metadataPath))
            {
                File.Delete(metadataPath);
            }
        }
    }

    [Fact]
    public void WriteCreatesLapBeaconsForCompletedLaps()
    {
        var outputPath = Path.Combine(Path.GetTempPath(), $"race-room-{Guid.NewGuid():N}.ld");
        var session = new TelemetrySessionSummary(
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            null,
            "Test Track",
            "Practice",
            5);
        var stint = new TelemetryStintSummary(
            Guid.NewGuid(),
            session.Id,
            1,
            session.StartedUtc,
            null,
            50,
            5);
        var samples = new[]
        {
            CreateLapSample(0, 0, 0),
            CreateLapSample(1, 0.02, 0),
            CreateLapSample(2, 0.04, 1),
            CreateLapSample(3, 0.06, 1),
            CreateLapSample(4, 0.08, 2)
        };

        try
        {
            MotecLdExporter.Write(outputPath, session, stint, samples);
            var document = XDocument.Load(Path.ChangeExtension(outputPath, ".ldx"));
            var markers = document.Descendants("Marker").ToArray();
            var details = document.Descendants("String")
                .ToDictionary(
                    element => (string)element.Attribute("Id")!,
                    element => (string)element.Attribute("Value")!);

            Assert.Equal(2, markers.Length);
            Assert.Equal("40000", (string?)markers[0].Attribute("Time"));
            Assert.Equal("80000", (string?)markers[1].Attribute("Time"));
            Assert.Equal("2", details["Total Laps"]);
            Assert.Equal("0:00.040", details["Fastest Time"]);
            Assert.Equal("1", details["Fastest Lap"]);
        }
        finally
        {
            if (File.Exists(outputPath))
            {
                File.Delete(outputPath);
            }

            var metadataPath = Path.ChangeExtension(outputPath, ".ldx");
            if (File.Exists(metadataPath))
            {
                File.Delete(metadataPath);
            }
        }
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

    private static TelemetrySample CreateLapSample(
        long sequence,
        double elapsedSeconds,
        double completedLaps)
    {
        return CreateSample(sequence, elapsedSeconds) with
        {
            Channels = new Dictionary<string, double?>
            {
                ["CompletedLaps"] = completedLaps,
                ["LapDistance"] = elapsedSeconds * 100
            }
        };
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

    private static void AssertChannel(
        byte[] file,
        uint metadataPointer,
        string name,
        string unit,
        float expectedValue)
    {
        var pointer = metadataPointer;
        while (pointer != 0)
        {
            var channel = ReadChannel(file, pointer);
            if (channel.Name == name)
            {
                Assert.Equal(unit, channel.Unit);
                Assert.Equal(expectedValue, ReadSingle(file, (int)channel.DataPointer), precision: 4);
                return;
            }

            pointer = channel.NextPointer;
        }

        Assert.Fail($"Channel '{name}' was not exported.");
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
