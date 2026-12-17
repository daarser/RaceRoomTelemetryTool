using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using RaceRoomTelemetry.Cli.Storage;

namespace RaceRoomTelemetry.Cli.Export;

public static class MotecLdExporter
{
    // These offsets and channel records match the supplied ACTI-exported reference log.
    private const int HeaderSize = 1890;
    private const int EventPointer = 1762;
    private const int ChannelMetadataPointer = 13384;
    private const int ChannelHeaderSize = 116;
    private const int ChannelDataGap = 100;
    private static readonly ChannelDefinition[] ChannelDefinitions =
    [
        new("Ground Speed", "Gnd Spd", "km/h", sample => Scale(sample.SpeedMetersPerSecond, 3.6)),
        new("Engine RPM", "Eng RPM", "rpm", sample => sample.EngineRpm),
        new("Gear", "Gear", "", sample => sample.Gear),
        new("Throttle Pos", "Thr Pos", "%", sample => Scale(sample.Throttle, 100)),
        new("Brake Pos", "Brk Pos", "%", sample => Scale(sample.Brake, 100)),
        new("Clutch Pos", "Clt Pos", "%", sample => Scale(sample.Clutch, 100)),
        new("Steering", "Steering", "", sample => sample.Steering),
        new("CG Accel Longitudinal", "CG AccF", "G", sample => Scale(sample.LongitudinalAcceleration, 1 / 9.80665)),
        new("CG Accel Lateral", "CG AccH", "G", sample => Scale(sample.LateralAcceleration, 1 / 9.80665)),
        new("CG Accel Vertical", "CG AccV", "G", sample => Scale(sample.VerticalAcceleration, 1 / 9.80665)),
        new("Fuel Level", "Fuel", "l", sample => sample.FuelLiters),
        new("Car Coord X", "CarCrdX", "m", sample => sample.PositionX),
        new("Car Coord Y", "CarCrdY", "m", sample => sample.PositionY),
        new("Car Coord Z", "CarCrdZ", "m", sample => sample.PositionZ),
        new("Lap Number", "LapNo", "", sample => GetChannel(sample, "CompletedLaps") is { } lap
            ? lap + 1
            : null),
        new("Lap Distance", "LapDist", "m", sample => GetChannel(sample, "LapDistance")),
        new("Corr Speed", "CorrSpd", "km/h", sample => Scale(sample.SpeedMetersPerSecond, 3.6)),
        new("G Force Long", "GForceL", "G", sample => Scale(sample.LongitudinalAcceleration, 1 / 9.80665)),
        new("G Force Lat", "GForceH", "G", sample => Scale(sample.LateralAcceleration, 1 / 9.80665)),
        new("G Force Vert", "GForceV", "G", sample => Scale(sample.VerticalAcceleration, 1 / 9.80665)),
        new("Steered Angle", "SteerAng", "deg", GetSteeredAngle),
        new("Brake Status", "BrkStat", "", sample => sample.Brake is { } brake
            ? brake > 0 ? 1d : 0d
            : null),
        new("Brake Bias Setting", "BrkBias", "%", sample => Scale(
            GetNonNegativeChannel(sample, "Player.BrakeBias"),
            100)),
        new("Engine Temp", "EngTemp", "C", sample =>
            GetNonNegativeChannel(sample, "Player.EngineTemp")),
        new("Eng Oil Temp", "OilTemp", "C", sample =>
            GetNonNegativeChannel(sample, "Player.EngineOilTemp")),
        new("Eng Oil Pres", "OilPres", "kPa", sample =>
            GetNonNegativeChannel(sample, "Player.EngineOilPressure")),
        new("Fuel Pres", "FuelPres", "kPa", sample =>
            GetNonNegativeChannel(sample, "Player.FuelPressure")),
        new("Brake Temp FL", "BrkTmpFL", "C", sample =>
            GetNonNegativeChannel(sample, "Player.BrakeTemp.FrontLeft.CurrentTemp")),
        new("Brake Temp FR", "BrkTmpFR", "C", sample =>
            GetNonNegativeChannel(sample, "Player.BrakeTemp.FrontRight.CurrentTemp")),
        new("Brake Temp RL", "BrkTmpRL", "C", sample =>
            GetNonNegativeChannel(sample, "Player.BrakeTemp.RearLeft.CurrentTemp")),
        new("Brake Temp RR", "BrkTmpRR", "C", sample =>
            GetNonNegativeChannel(sample, "Player.BrakeTemp.RearRight.CurrentTemp")),
        new("Susp Pos FL", "SuspFL", "mm", sample =>
            Scale(GetChannel(sample, "Player.SuspensionDeflection.FrontLeft"), 1000)),
        new("Susp Pos FR", "SuspFR", "mm", sample =>
            Scale(GetChannel(sample, "Player.SuspensionDeflection.FrontRight"), 1000)),
        new("Susp Pos RL", "SuspRL", "mm", sample =>
            Scale(GetChannel(sample, "Player.SuspensionDeflection.RearLeft"), 1000)),
        new("Susp Pos RR", "SuspRR", "mm", sample =>
            Scale(GetChannel(sample, "Player.SuspensionDeflection.RearRight"), 1000)),
        new("Damper Vel FL", "DamVelFL", "mm/s", sample =>
            Scale(GetChannel(sample, "Player.SuspensionVelocity.FrontLeft"), 1000)),
        new("Damper Vel FR", "DamVelFR", "mm/s", sample =>
            Scale(GetChannel(sample, "Player.SuspensionVelocity.FrontRight"), 1000)),
        new("Damper Vel RL", "DamVelRL", "mm/s", sample =>
            Scale(GetChannel(sample, "Player.SuspensionVelocity.RearLeft"), 1000)),
        new("Damper Vel RR", "DamVelRR", "mm/s", sample =>
            Scale(GetChannel(sample, "Player.SuspensionVelocity.RearRight"), 1000)),
        new("Tyre Temp FL Centre", "TTempFLC", "C", sample =>
            GetNonNegativeChannel(sample, "Player.TireTemp.FrontLeft.CurrentTemp.Center")),
        new("Tyre Temp FR Center", "TTempFRC", "C", sample =>
            GetNonNegativeChannel(sample, "Player.TireTemp.FrontRight.CurrentTemp.Center"))
    ];

    public static void Write(
        string outputPath,
        TelemetrySessionSummary session,
        TelemetryStintSummary stint,
        IReadOnlyList<TelemetrySample> samples)
    {
        if (samples.Count < 2)
        {
            throw new InvalidDataException("At least two telemetry samples are required to export a MoTeC log.");
        }

        ValidateSampleTimes(samples);
        var channels = CreateChannels(samples, stint.SampleFrequencyHz);
        if (channels.Count == 0)
        {
            throw new InvalidDataException("The selected session contains no exportable telemetry channels.");
        }

        var header = CreateHeader(session, stint, channels.Count, out var dataPointer);
        var eventMetadata = CreateEventMetadata(session, stint);
        var channelMetadata = CreateChannelMetadata(channels, dataPointer, stint.SampleFrequencyHz);
        var lapMetadata = CreateLapMetadata(samples);

        var fullOutputPath = Path.GetFullPath(outputPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullOutputPath)!);
        using (var stream = new FileStream(fullOutputPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(header);
            stream.Position = EventPointer;
            stream.Write(eventMetadata);
            stream.Position = ChannelMetadataPointer;
            stream.Write(channelMetadata);
            stream.Position = dataPointer;

            using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
            foreach (var channel in channels)
            {
                foreach (var value in channel.Values)
                {
                    writer.Write(value);
                }
            }
        }

        File.WriteAllBytes(Path.ChangeExtension(fullOutputPath, ".ldx"), lapMetadata);
    }

    private static byte[] CreateLapMetadata(IReadOnlyList<TelemetrySample> samples)
    {
        var lapEndTimes = new List<double>();
        int? previousCompletedLaps = GetCompletedLaps(samples[0]);

        for (var index = 1; index < samples.Count; index++)
        {
            var completedLaps = GetCompletedLaps(samples[index]);
            if (previousCompletedLaps is { } previous &&
                completedLaps is { } current &&
                current > previous)
            {
                lapEndTimes.Add(samples[index].ElapsedSeconds - samples[0].ElapsedSeconds);
            }

            previousCompletedLaps = completedLaps;
        }

        if (lapEndTimes.Count == 0)
        {
            lapEndTimes.Add(samples[^1].ElapsedSeconds - samples[0].ElapsedSeconds);
        }

        var fastestLapIndex = 0;
        var fastestLapSeconds = double.PositiveInfinity;
        var previousLapEnd = 0d;
        for (var index = 0; index < lapEndTimes.Count; index++)
        {
            var lapSeconds = lapEndTimes[index] - previousLapEnd;
            if (lapSeconds < fastestLapSeconds)
            {
                fastestLapSeconds = lapSeconds;
                fastestLapIndex = index;
            }

            previousLapEnd = lapEndTimes[index];
        }

        var markerGroup = new XElement(
            "MarkerGroup",
            new XAttribute("Name", "Beacons"),
            new XAttribute("Index", "3"),
            lapEndTimes.Select((time, index) =>
                new XElement(
                    "Marker",
                    new XAttribute("Version", "100"),
                    new XAttribute("ClassName", "BCN"),
                    new XAttribute("Name", $"Manual.{index + 1}"),
                    new XAttribute("Flags", "77"),
                    new XAttribute(
                        "Time",
                        checked((long)Math.Round(
                            time * 1_000_000,
                            MidpointRounding.AwayFromZero))))));
        var details = new XElement(
            "Details",
            new XElement(
                "String",
                new XAttribute("Id", "Total Laps"),
                new XAttribute("Value", lapEndTimes.Count)),
            new XElement(
                "String",
                new XAttribute("Id", "Fastest Time"),
                new XAttribute("Value", FormatLapTime(fastestLapSeconds))),
            new XElement(
                "String",
                new XAttribute("Id", "Fastest Lap"),
                new XAttribute("Value", fastestLapIndex + 1)));
        var document = new XDocument(
            new XDeclaration("1.0", "utf-8", null),
            new XElement(
                "LDXFile",
                new XAttribute("Locale", "Spanish_Spain.1252"),
                new XAttribute("DefaultLocale", "C"),
                new XAttribute("Version", "1.6"),
                new XElement(
                    "Layers",
                    new XElement(
                        "Layer",
                        new XElement("MarkerBlock", markerGroup),
                        new XElement("RangeBlock")),
                    details)));

        using var stream = new MemoryStream();
        using (var writer = XmlWriter.Create(
                   stream,
                   new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true }))
        {
            document.Save(writer);
        }

        return stream.ToArray();
    }

    private static int? GetCompletedLaps(TelemetrySample sample)
    {
        var completedLaps = GetChannel(sample, "CompletedLaps");
        return completedLaps is { } value &&
               value >= 0 &&
               value <= int.MaxValue &&
               Math.Truncate(value) == value
            ? (int)value
            : null;
    }

    private static string FormatLapTime(double seconds)
    {
        var totalMilliseconds = checked((long)Math.Round(seconds * 1000, MidpointRounding.AwayFromZero));
        var minutes = totalMilliseconds / 60_000;
        var secondsPart = totalMilliseconds % 60_000 / 1000;
        var milliseconds = totalMilliseconds % 1000;
        return FormattableString.Invariant($"{minutes}:{secondsPart:D2}.{milliseconds:D3}");
    }

    private static List<ExportChannel> CreateChannels(
        IReadOnlyList<TelemetrySample> samples,
        int sampleFrequencyHz)
    {
        var channels = new List<ExportChannel>();
        var definitions = ChannelDefinitions.Concat(
            samples
                .SelectMany(sample =>
                    sample.Channels is { } sampleChannels
                        ? sampleChannels.Keys
                        : Enumerable.Empty<string>())
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .Select(CreateApiChannelDefinition));

        foreach (var definition in definitions)
        {
            if (!samples.Any(sample => IsFinite(definition.Value(sample))))
            {
                continue;
            }

            var duration = samples[^1].ElapsedSeconds - samples[0].ElapsedSeconds;
            if (!double.IsFinite(duration) || duration <= 0)
            {
                throw new InvalidDataException("Telemetry duration must be finite and greater than zero.");
            }

            var sampleCountValue = Math.Floor(duration * sampleFrequencyHz + 1e-9) + 1;
            if (!double.IsFinite(sampleCountValue) || sampleCountValue > int.MaxValue)
            {
                throw new InvalidDataException("The selected session is too long to export.");
            }

            var sampleCount = (int)sampleCountValue;
            var values = new float[sampleCount];
            var sourceIndex = 0;
            double? lastValue = null;

            for (var index = 0; index < sampleCount; index++)
            {
                var targetTime = samples[0].ElapsedSeconds + (double)index / sampleFrequencyHz;
                while (sourceIndex < samples.Count && samples[sourceIndex].ElapsedSeconds <= targetTime)
                {
                    var value = definition.Value(samples[sourceIndex]);
                    if (IsFinite(value))
                    {
                        lastValue = value;
                    }

                    sourceIndex++;
                }

                var sampleValue = (float)(lastValue ?? 0);
                if (!float.IsFinite(sampleValue))
                {
                    throw new InvalidDataException($"Channel '{definition.Name}' contains a value outside the supported range.");
                }

                values[index] = sampleValue;
            }

            channels.Add(new ExportChannel(definition, values));
        }

        return channels;
    }

    private static byte[] CreateHeader(
        TelemetrySessionSummary session,
        TelemetryStintSummary stint,
        int channelCount,
        out uint dataPointer)
    {
        var firstDataOffset = checked(
            (long)ChannelMetadataPointer + (long)channelCount * ChannelHeaderSize + ChannelDataGap);
        if (firstDataOffset > uint.MaxValue)
        {
            throw new InvalidDataException("The exported MoTeC log exceeds the supported file size.");
        }

        dataPointer = (uint)firstDataOffset;
        var localStart = stint.StartedUtc.ToLocalTime();
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);

        writer.Write(0x40u);
        WriteZeros(writer, 4);
        writer.Write((uint)ChannelMetadataPointer);
        writer.Write(dataPointer);
        WriteZeros(writer, 20);
        writer.Write((uint)EventPointer);
        WriteZeros(writer, 24);
        writer.Write((ushort)1);
        writer.Write((ushort)0x4240);
        writer.Write((ushort)0x0f);
        writer.Write(0x1f44u);
        WriteFixedLatin1(writer, "ADL", 8);
        writer.Write((ushort)420);
        writer.Write((ushort)0xadb0);
        writer.Write((uint)channelCount);
        WriteZeros(writer, 4);
        WriteFixedLatin1(writer, localStart.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), 16);
        WriteZeros(writer, 16);
        WriteFixedLatin1(writer, localStart.ToString("HH:mm:ss", CultureInfo.InvariantCulture), 16);
        WriteZeros(writer, 16);
        WriteFixedLatin1(writer, "", 64);
        WriteFixedLatin1(writer, "", 64);
        WriteZeros(writer, 64);
        WriteFixedLatin1(writer, session.TrackName, 64);
        WriteZeros(writer, 64 + 1024);
        writer.Write(0xc81a4u);
        WriteZeros(writer, 66);
        WriteFixedLatin1(writer, "RaceRoom telemetry export", 64);
        WriteZeros(writer, 126);
        WriteFixedLatin1(writer, session.TrackName, 64);
        WriteFixedLatin1(writer, session.LayoutName, 64);

        var header = stream.ToArray();
        if (header.Length != HeaderSize)
        {
            throw new InvalidDataException($"Unexpected MoTeC header size: {header.Length} bytes.");
        }

        return header;
    }

    private static byte[] CreateEventMetadata(
        TelemetrySessionSummary session,
        TelemetryStintSummary stint)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
        WriteFixedLatin1(writer, session.TrackName, 64);
        WriteFixedLatin1(writer, session.LayoutName, 64);
        WriteFixedLatin1(
            writer,
            $"RaceRoom Telemetry Tool - Stint {stint.StintNumber}",
            1024);
        writer.Write((ushort)0);
        return stream.ToArray();
    }

    private static byte[] CreateChannelMetadata(
        IReadOnlyList<ExportChannel> channels,
        uint firstDataPointer,
        int sampleFrequencyHz)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
        var dataPointer = (long)firstDataPointer;

        for (var index = 0; index < channels.Count; index++)
        {
            var channel = channels[index];
            var nextMetadataPointer = index + 1 < channels.Count
                ? (uint)(ChannelMetadataPointer + (index + 1) * ChannelHeaderSize)
                : 0u;

            writer.Write(0u);
            writer.Write(nextMetadataPointer);
            writer.Write(checked((uint)dataPointer));
            writer.Write(checked((uint)channel.Values.Length));
            writer.Write(checked((ushort)(0x2ee1 + index)));
            writer.Write((ushort)0x07);
            writer.Write((ushort)4);
            writer.Write(checked((ushort)sampleFrequencyHz));
            writer.Write((ushort)0);
            writer.Write((ushort)1);
            writer.Write((ushort)1);
            writer.Write((short)0);
            WriteFixedLatin1(writer, channel.Definition.Name, 32);
            WriteFixedLatin1(writer, channel.Definition.ShortName, 8);
            WriteFixedLatin1(writer, channel.Definition.Unit, 12);
            WriteZeros(writer, 32);

            dataPointer = checked(dataPointer + (long)channel.Values.Length * sizeof(float));
            if (dataPointer > uint.MaxValue)
            {
                throw new InvalidDataException("The exported MoTeC log exceeds the supported file size.");
            }
        }

        return stream.ToArray();
    }

    private static void ValidateSampleTimes(IReadOnlyList<TelemetrySample> samples)
    {
        for (var index = 0; index < samples.Count; index++)
        {
            if (!double.IsFinite(samples[index].ElapsedSeconds))
            {
                throw new InvalidDataException("Telemetry sample times must be finite.");
            }

            if (index > 0 && samples[index].ElapsedSeconds <= samples[index - 1].ElapsedSeconds)
            {
                throw new InvalidDataException("Telemetry sample times must be strictly increasing.");
            }
        }
    }

    private static double? Scale(double? value, double factor)
    {
        return value is { } number ? number * factor : null;
    }

    private static double? GetChannel(TelemetrySample sample, string name)
    {
        return sample.Channels?.TryGetValue(name, out var value) == true ? value : null;
    }

    private static double? GetNonNegativeChannel(TelemetrySample sample, string name)
    {
        return GetChannel(sample, name) is { } value && value >= 0 ? value : null;
    }

    private static double? GetSteeredAngle(TelemetrySample sample)
    {
        var steeringInput = GetChannel(sample, "Player.SteerInputRaw");
        var steeringLock = GetChannel(sample, "Player.SteerLockDegrees");
        return steeringInput is { } input &&
               steeringLock is { } lockDegrees &&
               lockDegrees > 0
            ? input * lockDegrees
            : null;
    }

    private static ChannelDefinition CreateApiChannelDefinition(string key)
    {
        var cleanName = key.Replace('.', ' ');
        var shortHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..4];
        if (cleanName.Length > 27)
        {
            cleanName = $"{cleanName[..27]} {shortHash}";
        }

        var shortName = string.Concat(key.Where(char.IsLetterOrDigit)).ToUpperInvariant();
        shortName = $"{(shortName.Length > 3 ? shortName[..3] : shortName)}{shortHash}";

        return new ChannelDefinition(
            cleanName,
            shortName,
            "",
            sample => GetChannel(sample, key));
    }

    private static bool IsFinite(double? value)
    {
        return value is { } number && double.IsFinite(number);
    }

    private static void WriteFixedLatin1(BinaryWriter writer, string value, int width)
    {
        if (value.Any(character => character > 0xff))
        {
            throw new InvalidDataException("MoTeC log metadata must be representable in Latin-1.");
        }

        var bytes = Encoding.Latin1.GetBytes(value);
        if (bytes.Length > width)
        {
            throw new InvalidDataException($"MoTeC log metadata exceeds its {width}-byte field.");
        }

        writer.Write(bytes);
        WriteZeros(writer, width - bytes.Length);
    }

    private static void WriteZeros(BinaryWriter writer, int count)
    {
        writer.Write(new byte[count]);
    }

    private sealed record ChannelDefinition(
        string Name,
        string ShortName,
        string Unit,
        Func<TelemetrySample, double?> Value);

    private sealed record ExportChannel(ChannelDefinition Definition, float[] Values);
}
