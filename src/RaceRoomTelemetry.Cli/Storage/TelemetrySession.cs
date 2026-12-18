namespace RaceRoomTelemetry.Cli.Storage;

public sealed record TelemetrySession(
    Guid Id,
    DateTimeOffset StartedUtc,
    string TrackName,
    int? TrackId,
    string LayoutName,
    int? LayoutId,
    string DriverName = "Unknown",
    string SessionName = "",
    string SessionType = "Unknown",
    int? SessionTypeId = null,
    int? SessionIteration = null,
    int? EventIndex = null,
    string CarName = "Unknown",
    int? CarModelId = null,
    int ApiMajorVersion = 3,
    int ApiMinorVersion = 6);

public sealed record TelemetryStint(
    Guid Id,
    Guid SessionId,
    int StintNumber,
    DateTimeOffset StartedUtc,
    int SampleFrequencyHz);

public sealed record TelemetrySample(
    long Sequence,
    double ElapsedSeconds,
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
    IReadOnlyDictionary<string, double?>? Channels = null);

public sealed record TelemetrySessionSummary(
    Guid Id,
    DateTimeOffset StartedUtc,
    DateTimeOffset? EndedUtc,
    string TrackName,
    string LayoutName,
    long SampleCount,
    int StintCount = 0,
    string DriverName = "Unknown",
    string SessionName = "",
    string SessionType = "Unknown",
    int? SessionTypeId = null,
    int? SessionIteration = null,
    int? EventIndex = null,
    string CarName = "Unknown",
    int? CarModelId = null);

public sealed record TelemetryStintSummary(
    Guid Id,
    Guid SessionId,
    int StintNumber,
    DateTimeOffset StartedUtc,
    DateTimeOffset? EndedUtc,
    int SampleFrequencyHz,
    long SampleCount,
    int? LapsDriven = null,
    int? TireSubtypeFront = null,
    int? TireSubtypeRear = null,
    double? StartingFuelLiters = null);
