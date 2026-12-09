using System.Diagnostics;
using System.Runtime.InteropServices;
using HidSharp;

namespace AsusH3BatteryProbe;

internal static class Program
{
    private const int VendorId = 0x0B05;
    private const int ProductId = 0x1963;
    private const uint CollectionUsage = 0xFF000001;

    private static int Main(string[] args)
    {
        // Offline failures must report the failed check, never a HID error.
        if (args.Length == 1 && args[0] == "--self-test")
        {
            try { return OfflineChecks.Run(); }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"OFFLINE CHECKS FAILED: {ex}");
                return 3;
            }
        }

        bool diagnostic = args.Contains("--diagnostic") || args.Contains("--inspect");
        bool menuUsed = false;
        try
        {
            // Handle help before any device enumeration or HID access.
            if (args.Length == 1 && args[0] is "--help" or "-h")
            {
                PrintHelp();
                return 0;
            }

            int delayMs = 35;
            bool inspectOnly = false;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--inspect") inspectOnly = true;
                else if (args[i] == "--diagnostic") diagnostic = true;
                else if (args[i] == "--delay" && i + 1 < args.Length &&
                         int.TryParse(args[++i], out int requested) && Protocol.IsAllowedDelay(requested))
                    delayMs = requested;
                else
                {
                    Console.Error.WriteLine("Invalid argument. Allowed: --diagnostic, --inspect, --delay 20|35|50|100, --help, --self-test.");
                    return 1;
                }
            }

            if (!OperatingSystem.IsWindows())
            {
                Console.Error.WriteLine("This probe targets Windows only. No HID access attempted.");
                return 1;
            }

            // Redirected CLI runs remain one-shot and unattended. Inspection/help/
            // self-test keep their existing behavior instead of entering the menu.
            if (inspectOnly || Console.IsInputRedirected || Console.IsOutputRedirected)
                return ReadBattery(diagnostic, delayMs, inspectOnly);

            // The menu itself keeps a double-click console alive. Suppress the old
            // Enter-to-close pause so Q exits immediately without a second prompt.
            menuUsed = true;
            RunMenu(diagnostic, delayMs);
            return 0;
        }
        catch (Exception ex)
        {
            PrintUnavailable(diagnostic, ex);
            return 3;
        }
        finally
        {
            // Covers success, early returns and handled exceptions in one place.
            if (!menuUsed) PauseIfConsoleWouldClose();
        }
    }

    private static void RunMenu(bool diagnostic, int delayMs)
    {
        // Resolve on toggle so invalid logging configuration cannot stop HID reads.
        BatteryCsvLogger? logging = null;
        string? loggingPathError = null;
        using var loggerLifetime = new LoggingLifetime(() => logging);
        using var refresh = new InteractiveRefresh(writer =>
        {
            BatteryReading? reading = null;
            int status = ReadBattery(diagnostic, delayMs, inspectOnly: false, writer, writer,
                value => reading = value);
            return status == 0 ? reading : null;
        }, onCompleted: result => logging?.Record(result));
        var clock = Stopwatch.StartNew();
        string display = "Reading battery...";
        var renderer = new ConsoleRows();
        long displayedSecond = -1;
        bool redraw = true;
        int exitRequested = 0;
        ConsoleCancelEventHandler cancel = (_, e) =>
        {
            e.Cancel = true;
            Interlocked.Exchange(ref exitRequested, 1);
        };
        Console.CancelKeyPress += cancel;
        try
        {
            while (Volatile.Read(ref exitRequested) == 0)
            {
                // Drain input before scheduling work, so Q and A/OFF cannot leave a
                // queued timer callback or a second transaction behind.
                while (Console.KeyAvailable)
                {
                    var key = Console.ReadKey(true).Key;
                    if (key == ConsoleKey.Q) return;
                    if (key == ConsoleKey.A) { refresh.ToggleAutomatic(); redraw = true; }
                    if (key == ConsoleKey.L)
                    {
                        try
                        {
                            logging ??= new BatteryCsvLogger(BatteryLogPaths.Resolve());
                            logging.Toggle();
                            loggingPathError = null;
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException)
                        { loggingPathError = "Battery logging error: " + ex.Message; }
                        redraw = true;
                    }
                    if (key == ConsoleKey.R) refresh.RequestManual();
                    if (key == ConsoleKey.I) { refresh.CycleInterval(clock.Elapsed); redraw = true; }
                }

                if (refresh.Update(clock.Elapsed) is string result)
                {
                    display = result;
                    redraw = true;
                }
                long currentSecond = (long)clock.Elapsed.TotalSeconds;
                if (currentSecond != displayedSecond) redraw = true;
                if (redraw || renderer.SizeChanged)
                {
                    using var frame = new StringWriter();
                    BatteryDisplay.Print(refresh.State, frame);
                    frame.WriteLine();
                    frame.WriteLine($"Automatic refresh: {(refresh.Automatic ? "ON" : "OFF")} ({refresh.Interval.TotalSeconds:0} seconds)");
                    frame.WriteLine($"Logging: {(logging?.Enabled == true ? "ON" : "OFF")}");
                    frame.WriteLine("[R] Refresh  [A] Auto  [I] Interval  [L] Logging  [Q] Quit");
                    frame.WriteLine(logging?.Enabled == true ? $"CSV: {logging.FilePath}" : "");
                    frame.WriteLine(loggingPathError ?? logging?.Error);
                    frame.Write(display);
                    redraw = !renderer.Draw(frame.ToString());
                    displayedSecond = currentSecond;
                }
                Thread.Sleep(25);
            }
        }
        finally { Console.CancelKeyPress -= cancel; }
        // Dispose stops scheduling and allows the one active A/B/C/D sequence
        // to close its stream. Never interrupt the captured cleanup packet.
    }

    // Keep a complete read attempt in its own scope: the existing protocol runs
    // once, D cleanup completes, and the using stream is closed before the menu.
    // A failed attempt returns its status rather than ending the interactive app.
    private static int ReadBattery(bool diagnostic, int delayMs, bool inspectOnly,
        TextWriter? output = null, TextWriter? error = null, Action<BatteryReading>? onReading = null)
    {
        output ??= Console.Out;
        error ??= Console.Error;
        try
        {
            var watch = Stopwatch.StartNew();
            void Log(string text)
            {
                if (diagnostic) output.WriteLine($"[{watch.Elapsed.TotalMilliseconds,10:F3} ms] {text}");
            }

            Log("ASUS TUF Gaming H3 Wireless monitor v0.0.3 Alpha; HidSharp 2.6.4; Windows x64.");
            Log($"Target VID=0B05 PID=1963 MI_03 usagePage=FF00 usage=0001; delay={delayMs} ms.");
            Log("Only the user-provided capture packets are enabled. Setup/closing packet meanings are unconfirmed.");

            // Verify the existing interface, collection and feature report requirements.
            var candidates = new List<HidDevice>();
            var devices = DeviceList.Local.GetHidDevices(VendorId, ProductId).ToArray();
            Log($"Matching VID/PID HID paths: {devices.Length}");
            bool uncertainTarget = false;
            foreach (var device in devices)
            {
                Log($"HID path: {device.DevicePath}");
                try
                {
                    Log($"Report sizes including ID: input={device.GetMaxInputReportLength()}, output={device.GetMaxOutputReportLength()}, feature={device.GetMaxFeatureReportLength()} bytes.");
                    var descriptor = device.GetReportDescriptor();
                    bool usageMatches = false;
                    bool featureMatches = false;
                    foreach (var item in descriptor.DeviceItems)
                    {
                        var usages = item.Usages.GetAllValues().ToArray();
                        Log("Collection usages: " + string.Join(", ", usages.Select(value =>
                            $"usagePage=0x{value >> 16:X4} usage=0x{value & 0xFFFF:X4}")));
                        if (!usages.Contains(CollectionUsage)) continue;
                        usageMatches = true;
                        foreach (var report in item.FeatureReports)
                        {
                            Log($"Target collection feature report: ID=0x{report.ReportID:X2}, length={report.Length} bytes including ID.");
                            if (report.ReportID == Protocol.ReportId && report.Length == Protocol.ReportSize)
                                featureMatches = true;
                        }
                    }
                    bool interfaceMatches = device.DevicePath.Contains("&mi_03", StringComparison.OrdinalIgnoreCase);
                    if (usageMatches && interfaceMatches && featureMatches &&
                        device.GetMaxFeatureReportLength() >= Protocol.ReportSize)
                        candidates.Add(device);
                    else
                        Log($"Not selected: usage FF00:0001={usageMatches}, MI_03={interfaceMatches}, feature FF/64={featureMatches}.");
                }
                catch (Exception ex)
                {
                    PrintUnavailable(diagnostic, ex, error);
                    return 3;
                }
            }

            if (uncertainTarget || candidates.Count != 1)
            {
                Log($"Refusing feature transaction: eligible paths={candidates.Count}; uninspectable MI_03 path={uncertainTarget}. Expected one verified FF00:0001 collection with feature FF/64.");
                PrintUnavailable(diagnostic, output: error);
                return 4;
            }

            var selected = candidates[0];
            Log($"Selected HID device path: {selected.DevicePath}");
            Log($"Selected report sizes: input={selected.GetMaxInputReportLength()}, output={selected.GetMaxOutputReportLength()}, feature={selected.GetMaxFeatureReportLength()} bytes.");
            if (inspectOnly)
            {
                Log("Inspection only. No HidStream opened; no SET_FEATURE or GET_FEATURE sent.");
                return 0;
            }

            Log("Performing ONE captured candidate sequence: A -> B -> C -> D; no retries within the transaction.");
            var configuration = new OpenConfiguration();
            configuration.SetOption(OpenOption.Exclusive, false);
            using var stream = selected.Open(configuration);
            stream.ReadTimeout = 2000;
            stream.WriteTimeout = 2000;
            Log("Device stream opened with Exclusive=false. Read/write timeouts=2000 ms; synchronous feature IO is governed by Windows.");
            // Protocol.Run owns the captured packet sequence and its existing delays.
            var result = Protocol.Run(new HidTransport(stream), delayMs, Thread.Sleep, Log);
            foreach (string transactionError in result.Errors) Log("ERROR: " + transactionError);
            if (diagnostic && result.Response is not null) Protocol.PrintResponse(result.Response, Log);
            Log("Transaction finished.");
            // Preserve the existing per-attempt status codes for one-shot CLI runs.
            if (result.Errors.Count > 0)
            {
                PrintUnavailable(diagnostic, output: error);
                return 3;
            }
            if (result.Response is null || !Protocol.Parse(result.Response).PatternMatched)
            {
                PrintUnavailable(diagnostic, output: error);
                return 2;
            }

            // Presentation is separate from the unchanged protocol parser and HID transaction.
            var reading = new BatteryReading(Protocol.Parse(result.Response).Millivolts);
            if (onReading is not null) onReading(reading);
            else
            {
                var clock = TimeProvider.System;
                var state = new MonitoringState(clock);
                state.Apply(new BatteryQueryResult(reading, clock.GetLocalNow(), clock.GetTimestamp(), ""));
                BatteryDisplay.Print(state, output);
            }
            return 0;
        }
        catch (Exception ex)
        {
            PrintUnavailable(diagnostic, ex, error);
            return 3;
        }
    }

    private static void PrintUnavailable(bool diagnostic, Exception? ex = null, TextWriter? output = null)
    {
        output ??= Console.Error;
        output.WriteLine("Headset not connected or unavailable.");
        if (!diagnostic || ex is null) return;
        output.WriteLine($"ERROR: {ex.GetType().Name}: {ex.Message} (HRESULT 0x{ex.HResult:X8})");
        if (ex.InnerException is not null)
            output.WriteLine($"Inner error: {ex.InnerException.GetType().Name}: {ex.InnerException.Message}");
        output.WriteLine("This query failed. Use R to refresh, or A for automatic refresh in the interactive menu. Include this error in the pasted results.");
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint GetConsoleProcessList([Out] uint[] processList, uint processCount);

    private static void PauseIfConsoleWouldClose()
    {
        // A double-click normally creates a console owned only by this process.
        // A shell shares its console; redirected CLI runs must also remain unattended.
        if (!OperatingSystem.IsWindows() || Console.IsInputRedirected || Console.IsOutputRedirected)
            return;

        if (GetConsoleProcessList(new uint[2], 2) != 1)
            return;

        try
        {
            Console.WriteLine();
            Console.WriteLine("Press Enter to close...");
            Console.ReadLine();
        }
        catch (IOException)
        {
            // A console closed during the pause must not replace the probe's exit code.
        }
        catch (InvalidOperationException)
        {
            // Console input may become unavailable while the program is exiting.
        }
    }

    private static void PrintHelp()
    {
        Console.WriteLine("AsusH3BatteryMonitor v0.0.3 Alpha");
        Console.WriteLine("AsusH3BatteryMonitor.exe [--diagnostic] [--delay 20|35|50|100] [--inspect]");
        Console.WriteLine("Default: read battery with 35 ms waits; [R] Refresh, [A] Auto ON/OFF, [I] Cycle interval, [L] Logging ON/OFF, [Q] Quit (no Enter).");
        Console.WriteLine("Auto refresh defaults OFF; enabling queries immediately, then at the selected interval (default 5 seconds). Each refresh opens a fresh HID connection and performs one A/B/C/D transaction. Redirected runs read once.");
        Console.WriteLine("I cycles 5/15/30/60 seconds and resets the next poll from the change; while OFF it selects without querying.");
        Console.WriteLine("L toggles CSV logging (default OFF); development logs use repository logs/, standalone copies use Local AppData. ASUSH3_LOG_DIRECTORY overrides with an absolute path.");
        Console.WriteLine("Battery percentage is approximate: >=3950 mV=100%, >=3850=75%, >=3750=50%, >=3500=25%, below=0% (critically low).");
        Console.WriteLine("Charging detection is unconfirmed; voltage-based percentages can be misleading while charging.");
        Console.WriteLine("--diagnostic: show verbose HID metadata, packets, timestamps and response bytes.");
        Console.WriteLine("--inspect: enumerate matching devices and report metadata; send no feature reports.");
        Console.WriteLine("--self-test: offline synthetic checks only; never access DeviceList or HID devices.");
        Console.WriteLine("No custom packets, automatic delay sweep, firmware or configuration commands.");
        Console.WriteLine("Exit codes: 0=match/inspection/checks OK; 1=arguments/platform; 2=pattern mismatch; 3=IO/check failure; 4=selection refused.");
    }

    // Declared before the refresh controller so active query cleanup/logging finishes first.
    private sealed class LoggingLifetime(Func<BatteryCsvLogger?> current) : IDisposable
    {
        public void Dispose() => current()?.Dispose();
    }

    private sealed class HidTransport(HidStream stream) : IFeatureTransport
    {
        public void SetFeature(byte[] packet) => stream.SetFeature(packet);
        public void GetFeature(byte[] buffer) => stream.GetFeature(buffer);
    }
}
