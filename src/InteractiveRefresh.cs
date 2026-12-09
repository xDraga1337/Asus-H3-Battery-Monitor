namespace AsusH3BatteryProbe;

// Only the console thread calls this controller. The sole worker owns a complete
// query and private output buffer; it never writes to the live console.
internal sealed class InteractiveRefresh(Func<TextWriter, BatteryReading?> query, TimeProvider? timeProvider = null,
    Action<BatteryQueryResult>? onCompleted = null) : IDisposable
{
    private static readonly int[] IntervalSeconds = [5, 15, 30, 60];
    private int intervalIndex;
    internal TimeSpan Interval => TimeSpan.FromSeconds(IntervalSeconds[intervalIndex]);
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    internal MonitoringState State { get; } = new(timeProvider ?? TimeProvider.System);
    private Task<BatteryQueryResult>? active;
    private bool manualRequested = true; // Preserve the initial startup reading.
    private bool automaticRequested;
    private bool stopped;
    private TimeSpan nextRefresh;

    internal bool Automatic { get; private set; }

    internal void ToggleAutomatic()
    {
        if (stopped) return;
        Automatic = !Automatic;
        automaticRequested = Automatic; // ON requests an immediate query; OFF cancels it.
    }

    internal void CycleInterval(TimeSpan now)
    {
        if (stopped) return;
        intervalIndex = (intervalIndex + 1) % IntervalSeconds.Length;
        nextRefresh = now + Interval;
        automaticRequested = false; // Restart the automatic schedule from this change.
    }

    internal void RequestManual()
    {
        if (!stopped) manualRequested = true;
    }

    internal string? Update(TimeSpan now)
    {
        if (stopped) return null;
        string? result = null;
        if (active is not null)
        {
            if (!active.IsCompleted) return null;
            var completed = active.GetAwaiter().GetResult();
            State.Apply(completed);
            result = completed.Output;
            active = null; // ReadBattery has closed its stream, including on failure.
        }
        if (manualRequested || automaticRequested || (Automatic && now >= nextRefresh))
        {
            manualRequested = false;
            automaticRequested = false;
            nextRefresh = now + Interval;
            active = Task.Run(() =>
            {
                using var output = new StringWriter();
                BatteryReading? reading = null;
                DateTimeOffset localTime = default;
                long timestamp = 0;
                try
                {
                    reading = query(output);
                    if (reading is not null)
                    {
                        localTime = clock.GetLocalNow();
                        timestamp = clock.GetTimestamp();
                    }
                }
                catch (Exception ex)
                {
                    reading = null;
                    // A polling/presentation failure must not kill the menu.
                    output.WriteLine("Headset not connected or unavailable.");
                    output.WriteLine($"Refresh failed: {ex.GetType().Name}: {ex.Message}");
                }
                var completed = new BatteryQueryResult(reading, localTime, timestamp, output.ToString());
                onCompleted?.Invoke(completed);
                return completed;
            });
        }
        return result;
    }

    public void Dispose()
    {
        stopped = true;
        Automatic = false;
        manualRequested = automaticRequested = false;
        // No timer wait on quit. Finish only an already active transaction so its
        // captured D cleanup and stream disposal keep their original ordering.
        active?.GetAwaiter().GetResult();
        active = null;
    }
}
