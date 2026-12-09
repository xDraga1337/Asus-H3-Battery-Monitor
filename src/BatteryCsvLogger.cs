using System.Globalization;
using System.Text;

namespace AsusH3BatteryProbe;

// Independent of the console and HID transport. Calls may come from the UI and
// query worker; serialize toggles, rows and disposal in acquisition order.
internal sealed class BatteryCsvLogger(string directory,
    Func<string, TextWriter>? openWriter = null) : IDisposable
{
    private readonly object gate = new();
    private TextWriter? writer;
    private long? lastTimestamp;
    internal bool Enabled { get { lock (gate) return writer is not null; } }
    internal string? FilePath { get; private set; }
    internal string? Error { get; private set; }

    internal void Toggle()
    {
        lock (gate)
        {
            if (writer is not null) { Close(); return; }
            Error = null;
            try
            {
                Directory.CreateDirectory(directory);
                // CreateNew protects existing sessions even across processes.
                string name = $"battery_{DateTimeOffset.Now:yyyy-MM-dd_HH-mm-ss}_{Guid.NewGuid():N}.csv";
                FilePath = Path.Combine(directory, name);
                writer = openWriter is null
                    ? new StreamWriter(new FileStream(FilePath, FileMode.CreateNew, FileAccess.Write, FileShare.Read), new UTF8Encoding(false))
                    : openWriter(FilePath);
                writer.WriteLine("timestamp,voltage_mv,estimated_percent");
                writer.Flush();
            }
            catch (Exception ex) when (IsFileError(ex)) { Fail(ex); }
        }
    }

    internal void Record(BatteryQueryResult result)
    {
        lock (gate)
        {
            // Monotonic completion identities prevent duplicate or older results.
            // Remember consumed successes even while OFF: enabling never replays cache.
            if (result.Reading is not { } reading ||
                (lastTimestamp is long previous && result.Timestamp <= previous)) return;
            lastTimestamp = result.Timestamp;
            if (writer is null) return;
            try
            {
                string timestamp = result.LocalTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffffzzz", CultureInfo.InvariantCulture);
                writer.WriteLine(FormattableString.Invariant($"{timestamp},{reading.Millivolts},{BatteryDisplay.ApproximatePercent(reading.Millivolts)}"));
                writer.Flush(); // Every sample survives a later process failure once flushed to OS.
            }
            catch (Exception ex) when (IsFileError(ex)) { Fail(ex); }
        }
    }

    private static bool IsFileError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException or NotSupportedException;

    private void Fail(Exception ex)
    {
        Error = $"Battery logging error ({FilePath ?? directory}): {ex.Message}";
        Close();
    }

    private void Close()
    {
        var closing = writer;
        writer = null;
        try { closing?.Dispose(); }
        catch (Exception ex) when (IsFileError(ex))
        {
            Error = $"Battery logging error ({FilePath ?? directory}): {ex.Message}";
        }
    }

    public void Dispose() { lock (gate) Close(); }
}

internal static class BatteryLogPaths
{
    internal static string Resolve(string? baseDirectory = null, string? configuredDirectory = null)
    {
        configuredDirectory ??= Environment.GetEnvironmentVariable("ASUSH3_LOG_DIRECTORY");
        if (!string.IsNullOrWhiteSpace(configuredDirectory))
        {
            if (!Path.IsPathFullyQualified(configuredDirectory))
                throw new ArgumentException("ASUSH3_LOG_DIRECTORY must be an absolute directory path.");
            return Path.GetFullPath(configuredDirectory);
        }
        // The established dev/, tmp/build/ and publish/ layouts all descend
        // from a root containing these source/build markers. Never use CWD.
        for (var parent = new DirectoryInfo(baseDirectory ?? AppContext.BaseDirectory);
             parent is not null; parent = parent.Parent)
        {
            if (File.Exists(Path.Combine(parent.FullName, "src", "AsusH3BatteryMonitor.csproj")) &&
                File.Exists(Path.Combine(parent.FullName, "build-dev.ps1")))
                return Path.Combine(parent.FullName, "logs");
        }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AsusH3BatteryMonitor", "logs");
    }
}
