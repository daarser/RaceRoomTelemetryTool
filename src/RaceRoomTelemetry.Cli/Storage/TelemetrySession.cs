namespace RaceRoomTelemetry.Cli.Storage;

public sealed record TelemetrySession(
    Guid Id,
    DateTimeOffset StartedUtc,
    string TrackName,
    int? TrackId,
    string LayoutName,
    int? LayoutId);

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
    double? PositionZ);

public sealed record TelemetrySessionSummary(
    Guid Id,
    DateTimeOffset StartedUtc,
    DateTimeOffset? EndedUtc,
    string TrackName,
    string LayoutName,
    long SampleCount);
