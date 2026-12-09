namespace AsusH3BatteryProbe;

// A completed attempt carries data independently of its optional diagnostic text.
internal sealed record BatteryQueryResult(BatteryReading? Reading,
    DateTimeOffset LocalTime, long Timestamp, string Output);

// Updated by the controller thread only. A future UI can consume this same state.
internal sealed class MonitoringState(TimeProvider clock)
{
    private long lastSuccessfulTimestamp;
    internal BatteryReading? LastReading { get; private set; }
    internal DateTimeOffset? LastSuccessfulReading { get; private set; }
    internal bool IsConnected { get; private set; }
    internal bool IsStale => LastReading is not null && !IsConnected;
    internal TimeSpan? ReadingAge => LastReading is null ? null :
        clock.GetElapsedTime(lastSuccessfulTimestamp, clock.GetTimestamp());

    internal void Apply(BatteryQueryResult result)
    {
        IsConnected = result.Reading is not null;
        if (result.Reading is null) return;
        LastReading = result.Reading;
        LastSuccessfulReading = result.LocalTime;
        lastSuccessfulTimestamp = result.Timestamp;
    }
}
