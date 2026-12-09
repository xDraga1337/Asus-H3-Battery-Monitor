namespace AsusH3BatteryProbe;

// null means charging state is unknown, not that the headset is unplugged.
// v0.0.3 Alpha supplies only millivolts: no H3 charging flag has been confirmed.
internal sealed record BatteryReading(int Millivolts, bool? IsCharging = null,
    int? EstimatedPercentWhileCharging = null);

internal static class BatteryDisplay
{
    // Coarse, approximate discharge thresholds supplied by the user.
    // Charging raises voltage, so this mapping cannot measure charge accurately then.
    internal static int ApproximatePercent(int millivolts) => millivolts switch
    {
        >= 3950 => 100,
        >= 3850 => 75,
        >= 3750 => 50,
        >= 3500 => 25,
        _ => 0
    };

    internal static void Print(BatteryReading reading, TextWriter? output = null, bool stale = false)
    {
        output ??= Console.Out;
        output.WriteLine("ASUS TUF Gaming H3 Wireless");
        if (reading.IsCharging == true)
        {
            // Reserved for a future confirmed detector. An estimate must come from
            // independent evidence, such as a trusted prior unplugged measurement.
            // Never derive it from the elevated charging voltage.
            output.WriteLine(reading.EstimatedPercentWhileCharging is int estimate
                ? $"Battery: ~{estimate}%" + (stale ? " (STALE)" : "")
                : "Battery: Unknown" + (stale ? " (STALE)" : ""));
            if (!stale) output.WriteLine("Status: Charging");
        }
        else
        {
            // Preserve current behavior while charging state remains unconfirmed.
            int percent = ApproximatePercent(reading.Millivolts);
            output.WriteLine($"Battery: {percent}%" + (percent == 0 ? " (critically low)" : "") +
                (stale ? " (STALE)" : ""));
        }
        output.WriteLine($"Voltage: {reading.Millivolts} mV");
    }

    internal static void Print(MonitoringState state, TextWriter? output = null)
    {
        output ??= Console.Out;
        if (state.LastReading is { } reading)
            Print(reading, output, state.IsStale);
        else
        {
            output.WriteLine("ASUS TUF Gaming H3 Wireless");
            output.WriteLine("Battery: Unavailable");
            output.WriteLine("Voltage: Unavailable");
        }
        output.WriteLine(state.IsConnected ? "Status: Connected" : "Status: Disconnected / Unavailable");
        output.WriteLine();
        // Include the date and offset so readings across midnight or a clock change
        // remain identifiable. Wall time is never used to calculate age.
        output.WriteLine(state.LastSuccessfulReading is { } localTime
            ? $"Last successful reading: {localTime.ToString("yyyy-MM-dd HH:mm:ss zzz", System.Globalization.CultureInfo.InvariantCulture)}"
            : "Last successful reading: Never");
        output.WriteLine(state.ReadingAge is { } age
            ? $"Reading age: {FormatAge(age)}"
            : "Reading age: Unavailable");
    }

    private static string FormatAge(TimeSpan age)
    {
        bool seconds = age.TotalSeconds < 60;
        double value = Math.Floor(seconds ? age.TotalSeconds : age.TotalMinutes);
        string unit = seconds ? "second" : "minute";
        return $"{value:0} {unit}{(value == 1 ? "" : "s")}";
    }
}
