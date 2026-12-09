namespace AsusH3BatteryProbe;

// Runs only when --self-test is explicitly supplied. No HidSharp/DeviceList calls.
internal static class OfflineChecks
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException("Offline check failed: " + name);
            Console.WriteLine("PASS: " + name);
            checks++;
        }

        var expected = new[]
        {
            (Protocol.StepA(), "FF0800FF040CF1030200"),
            (Protocol.StepB(), "FF0700FD040CF10201"),
            (Protocol.StepD(), "FF0800FF040CF1030201"),
            (Protocol.GetBuffer(), "FF")
        };
        foreach (var (packet, prefixHex) in expected)
        {
            byte[] prefix = Convert.FromHexString(prefixHex);
            Check(packet.Length == 64 && packet.AsSpan(0, prefix.Length).SequenceEqual(prefix) &&
                  packet.Skip(prefix.Length).All(value => value == 0), "exact prefix and zero padding: " + prefixHex);
        }
        var independentPacket = Protocol.StepA();
        independentPacket[0] = 0;
        Check(Protocol.StepA()[0] == 0xFF, "packet buffers are independent");

        var fixture = new byte[64];
        Convert.FromHexString("FF1205FE0C041F0B0103054D0F").CopyTo(fixture, 0);
        Check(Protocol.Parse(fixture) is { PatternMatched: true, Millivolts: 3917 }, "capture prefix and little-endian 4D 0F -> 3917");
        Check(Protocol.Parse(fixture).Volts == 3.917, "millivolts to volts");
        fixture[11] = 0x4C;
        Check(Protocol.Parse(fixture).Millivolts == 3916, "4C 0F -> 3916");
        var mismatch = new byte[64];
        Convert.FromHexString("FF0100FE00040F0581AAC6010F00").CopyTo(mismatch, 0);
        Check(!Protocol.Parse(mismatch).PatternMatched, "host manual-test shape is not accepted as capture pattern");
        Check(!Protocol.Parse(new byte[64]).PatternMatched, "all-zero reply is not a match");
        bool rejectedLength = false;
        try { Protocol.Parse(new byte[13]); } catch (ArgumentException) { rejectedLength = true; }
        Check(rejectedLength, "short reply rejected");

        var printLines = new List<string>();
        Protocol.PrintResponse(mismatch, printLines.Add);
        Check(printLines.Any(line => line.Contains("must not be treated as a battery measurement")), "mismatched shape labels decoded number as untrusted");
        Check(printLines.Count(line => line.StartsWith("[")) == 64, "all 64 byte indexes printed");

        foreach (int delay in new[] { 20, 35, 50, 100 })
        {
            var transport = new FakeTransport(fixture);
            var waits = new List<int>();
            var result = Protocol.Run(transport, delay, waits.Add, _ => { });
            Check(transport.Calls.SequenceEqual(new[] { "A", "B", "C", "D" }) &&
                  waits.SequenceEqual(new[] { delay, delay, delay }) && result.Errors.Count == 0 &&
                  result.Response!.SequenceEqual(fixture), "one A/B/C/D sequence and three waits at " + delay + " ms");
        }
        foreach (string failure in new[] { "A", "B", "C", "D" })
        {
            var transport = new FakeTransport(fixture, failure);
            var result = Protocol.Run(transport, 35, _ => { }, _ => { });
            string[] calls = failure == "A" ? ["A", "D"] : failure == "B" ? ["A", "B", "D"] : ["A", "B", "C", "D"];
            Check(transport.Calls.SequenceEqual(calls) && result.Errors.Count == 1,
                "failure at " + failure + " produces no retries and only one closing-packet attempt");
        }
        var bothFailures = new FakeTransport(fixture, "B,D");
        var bothResult = Protocol.Run(bothFailures, 35, _ => { }, _ => { });
        Check(bothResult.Errors.Count == 2 && bothFailures.Calls.SequenceEqual(new[] { "A", "B", "D" }), "primary and closing errors both retained");

        var forbidden = new FakeTransport(fixture);
        bool rejectedDelay = false;
        try { Protocol.Run(forbidden, 36, _ => { }, _ => { }); }
        catch (ArgumentOutOfRangeException) { rejectedDelay = true; }
        Check(rejectedDelay && forbidden.Calls.Count == 0, "unapproved delay rejected before any transport call");

        foreach (var (millivolts, percent) in new[]
        {
            (3996, 100), (3917, 75), (3768, 50), (3750, 50), (3694, 25), (3691, 25), (3659, 25), (3407, 0),
            (3950, 100), (3949, 75), (3850, 75), (3849, 50),
            (3749, 25), (3500, 25), (3499, 0)
        })
            Check(BatteryDisplay.ApproximatePercent(millivolts) == percent,
                $"approximate battery: {millivolts} mV -> {percent}%");

        var originalOutput = Console.Out;
        using var summary = new StringWriter();
        try
        {
            Console.SetOut(summary);
            BatteryDisplay.Print(new BatteryReading(3917));
            BatteryDisplay.Print(new BatteryReading(3407));
            // Synthetic future-status inputs test presentation only, not detection.
            BatteryDisplay.Print(new BatteryReading(3998, IsCharging: true));
            BatteryDisplay.Print(new BatteryReading(3998, IsCharging: true, EstimatedPercentWhileCharging: 25));
        }
        finally
        {
            Console.SetOut(originalOutput);
        }
        Check(summary.ToString() == string.Join(Environment.NewLine,
            "ASUS TUF Gaming H3 Wireless", "Battery: 75%", "Voltage: 3917 mV",
            "ASUS TUF Gaming H3 Wireless", "Battery: 0% (critically low)", "Voltage: 3407 mV",
            "ASUS TUF Gaming H3 Wireless", "Battery: Unknown", "Status: Charging", "Voltage: 3998 mV",
            "ASUS TUF Gaming H3 Wireless", "Battery: ~25%", "Status: Charging", "Voltage: 3998 mV", ""),
            "concise summary, critical-low label and future charging presentation");
        Check(new BatteryReading(4303).IsCharging is null,
            "high voltage alone does not claim charging detection");
        var writes = new List<(int Row, string Text)>();
        ConsoleRows.WriteChanges(["Connected", "Logging: ON", "CSV: log.csv", "Reading age: 59 seconds"],
            ["Stale", "Logging: OFF", "", "Reading age: 1 minute"], 4, 30, false,
            (row, value) => writes.Add((row, value)));
        Check(writes.SequenceEqual(new[] { (0, "Stale    "), (1, "Logging: OFF"), (2, "            "),
            (3, "Reading age: 1 minute  ") }), "shorter status and age overwrite old text and CSV row is erased");
        writes.Clear();
        ConsoleRows.WriteChanges(["Stale", "Logging: OFF"], ["Connected", "Logging: OFF"], 2, 20, false,
            (row, value) => writes.Add((row, value)));
        Check(writes.SequenceEqual(new[] { (0, "Connected") }), "reconnection updates only the changed row");
        writes.Clear();
        ConsoleRows.WriteChanges(["Connected"], ["Connected"], 2, 12, true,
            (row, value) => writes.Add((row, value)));
        Check(writes.SequenceEqual(new[] { (0, "Connected   "), (1, "            ") }),
            "resize repaints current rows and blanks no-longer-used rows");
        CheckBatteryLogging(Check);
        CheckMonitoringState(Check);
        CheckMonitoringRefresh(Check);
        CheckQueryCompletionTime(Check);
        CheckAutomaticRefresh(Check);
        CheckRefreshIntervals(Check);
        Console.WriteLine($"OFFLINE CHECKS PASSED: {checks}. Synthetic data only; no HID enumeration or device access.");
        return 0;
    }

    private static void CheckBatteryLogging(Action<bool, string> check)
    {
        static string[] Lines(string path)
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream);
            var lines = new List<string>();
            while (reader.ReadLine() is string line) lines.Add(line);
            return lines.ToArray();
        }
        string root = Path.Combine(Path.GetTempPath(), "AsusH3Logging-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string directory = Path.Combine(root, "logs");
            var time = new DateTimeOffset(2026, 11, 14, 14, 0, 0, TimeSpan.FromHours(2));
            BatteryQueryResult Sample(long id) => new(new BatteryReading(4020), time.AddSeconds(id), id, "");
            using var logger = new BatteryCsvLogger(directory);
            logger.Record(Sample(1));
            check(!logger.Enabled && !Directory.Exists(directory), "logging defaults OFF and creates nothing");
            logger.Toggle();
            string first = logger.FilePath!;
            check(logger.Enabled && File.Exists(first), "enable creates directory and CSV session");
            check(Lines(first).SequenceEqual(new[] { "timestamp,voltage_mv,estimated_percent" }),
                "CSV header flushed immediately without cached measurement");
            logger.Record(Sample(1));
            check(Lines(first).Length == 1, "enabling does not replay a consumed cached result");
            var culture = System.Globalization.CultureInfo.CurrentCulture;
            try
            {
                System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("fi-FI");
                logger.Record(Sample(2));
            }
            finally { System.Globalization.CultureInfo.CurrentCulture = culture; }
            check(Lines(first)[1] == "2026-11-14T14:00:02.0000000+02:00,4020,100",
                "CSV invariant ISO timestamp with offset, raw mV and provisional percent");
            logger.Record(Sample(2));
            logger.Record(Sample(1));
            logger.Record(new BatteryQueryResult(null, time, 3, "failed"));
            check(Lines(first).Length == 2, "duplicate, older and failed results never add rows");
            logger.Record(Sample(4));
            check(Lines(first)[2].StartsWith("2026-11-14T14:00:04"), "fresh successes stay in acquisition order and flush per row");
            logger.Toggle();
            logger.Record(Sample(5));
            using (new FileStream(first, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
            check(!logger.Enabled && Lines(first).Length == 3, "disable closes file and stops writing");
            logger.Toggle();
            string second = logger.FilePath!;
            check(second != first && Lines(first).Length == 3, "rapid session restart uses distinct filename without overwriting");
            logger.Record(Sample(5));
            check(Lines(second).Length == 1, "restart never replays reading received while OFF");
            logger.Dispose();
            using (new FileStream(second, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
            check(!logger.Enabled, "dispose closes active session cleanly");

            string blocked = Path.Combine(root, "blocked");
            File.WriteAllText(blocked, "not a directory");
            using var badDirectory = new BatteryCsvLogger(blocked);
            badDirectory.Toggle();
            check(!badDirectory.Enabled && badDirectory.Error!.Contains("Battery logging error"), "directory creation failure is clear and contained");
            using var badFile = new BatteryCsvLogger(directory, _ => throw new UnauthorizedAccessException("Synthetic denied file"));
            badFile.Toggle();
            check(!badFile.Enabled && badFile.Error!.Contains("Synthetic denied file"), "file creation failure is contained");
            var failing = new FailingLogWriter();
            using var badWrite = new BatteryCsvLogger(directory, _ => failing);
            badWrite.Toggle();
            failing.Fail = true;
            badWrite.Record(Sample(10));
            check(!badWrite.Enabled && badWrite.Error is not null && failing.Closed, "row write failure disables logging and closes writer");
            failing = new FailingLogWriter();
            badWrite.Toggle();
            check(badWrite.Enabled && badWrite.Error is null, "logging can restart after write failure");
            failing.FailFlush = true;
            badWrite.Record(Sample(11));
            check(!badWrite.Enabled && badWrite.Error is not null, "flush failure is contained");
            using var badClose = new BatteryCsvLogger(directory, _ => new FailingLogWriter { FailClose = true });
            badClose.Toggle();
            badClose.Dispose();
            check(!badClose.Enabled && badClose.Error is not null, "close failure is contained");

            string repo = Path.Combine(root, "repo");
            Directory.CreateDirectory(Path.Combine(repo, "src"));
            File.WriteAllText(Path.Combine(repo, "src", "AsusH3BatteryMonitor.csproj"), "");
            File.WriteAllText(Path.Combine(repo, "build-dev.ps1"), "");
            check(BatteryLogPaths.Resolve(Path.Combine(repo, "dev"), "") == Path.Combine(repo, "logs"), "dev executable resolves repository logs independently of CWD");
            check(BatteryLogPaths.Resolve(Path.Combine(repo, "tmp", "build", "Release"), "") == Path.Combine(repo, "logs"), "nested build layout resolves repository logs");
            string standalone = BatteryLogPaths.Resolve(root, "");
            check(standalone == Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AsusH3BatteryMonitor", "logs"), "standalone defaults to user Local AppData");
            check(BatteryLogPaths.Resolve(root, directory) == directory, "absolute configured standalone directory takes precedence");
            bool rejected = false;
            try { BatteryLogPaths.Resolve(root, "relative"); } catch (ArgumentException) { rejected = true; }
            check(rejected, "relative configured directory rejected instead of relying on CWD");

            using var integration = new BatteryCsvLogger(Path.Combine(root, "integration"));
            integration.Toggle();
            int calls = 0;
            using var refresh = new InteractiveRefresh(_ => ++calls == 2 ? null : new BatteryReading(3917), onCompleted: integration.Record);
            void Collect(TimeSpan now)
            {
                refresh.Update(now);
                if (!SpinWait.SpinUntil(() => refresh.Update(now) is not null, TimeSpan.FromSeconds(5)))
                    throw new TimeoutException("Logging integration result not collected");
            }
            Collect(TimeSpan.Zero);
            refresh.Update(TimeSpan.FromSeconds(1));
            check(Lines(integration.FilePath!).Length == 2, "one startup success logs once despite cached UI update");
            refresh.RequestManual();
            Collect(TimeSpan.FromSeconds(2));
            check(Lines(integration.FilePath!).Length == 2 && refresh.State.IsStale, "failed manual query preserves stale state without logging it");
            refresh.ToggleAutomatic();
            Collect(TimeSpan.FromSeconds(3));
            Collect(TimeSpan.FromSeconds(8));
            refresh.RequestManual();
            Collect(TimeSpan.FromSeconds(9));
            check(Lines(integration.FilePath!).Length == 5, "automatic and manual successes each log exactly once");
            integration.Toggle();
            refresh.RequestManual();
            Collect(TimeSpan.FromSeconds(10));
            check(Lines(integration.FilePath!).Length == 5 && refresh.State.IsConnected, "logging OFF leaves HID refresh working");
            using var failedLogging = new BatteryCsvLogger(directory, _ => throw new IOException("Synthetic failure"));
            failedLogging.Toggle();
            using var healthyRefresh = new InteractiveRefresh(_ => new BatteryReading(3917), onCompleted: failedLogging.Record);
            healthyRefresh.Update(TimeSpan.Zero);
            check(SpinWait.SpinUntil(() => healthyRefresh.Update(TimeSpan.Zero) is not null, TimeSpan.FromSeconds(5)) && healthyRefresh.State.IsConnected,
                "logging file failure cannot interrupt successful query delivery");
            using var exitLogger = new BatteryCsvLogger(Path.Combine(root, "exit"));
            exitLogger.Toggle();
            var exiting = new InteractiveRefresh(_ => new BatteryReading(3917), onCompleted: exitLogger.Record);
            exiting.Update(TimeSpan.Zero);
            exiting.Dispose();
            check(Lines(exitLogger.FilePath!).Length == 2, "quit drains and logs the active successful query before logger disposal");
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private sealed class FailingLogWriter : StringWriter
    {
        internal bool Fail;
        internal bool FailFlush;
        internal bool FailClose;
        internal bool Closed;
        public override void WriteLine(string? value)
        {
            if (Fail) throw new IOException("Synthetic write failure");
            base.WriteLine(value);
        }
        public override void Flush()
        {
            if (FailFlush) throw new IOException("Synthetic flush failure");
            base.Flush();
        }
        protected override void Dispose(bool disposing)
        {
            Closed = true;
            if (FailClose) throw new IOException("Synthetic close failure");
            base.Dispose(disposing);
        }
    }

    private static void CheckAutomaticRefresh(Action<bool, string> check)
    {
        int calls = 0;
        int inFlight = 0;
        int maxInFlight = 0;
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim(true);
        using var completed = new AutoResetEvent(false);
        using var refresh = new InteractiveRefresh(output =>
        {
            int current = Interlocked.Increment(ref inFlight);
            maxInFlight = Math.Max(maxInFlight, current);
            int attempt = Interlocked.Increment(ref calls);
            entered.Set();
            try
            {
                if (!release.Wait(TimeSpan.FromSeconds(5)))
                    throw new TimeoutException("Synthetic query was not released");
                if (attempt == 2) throw new IOException("Synthetic disconnect");
                output.WriteLine("Synthetic battery reading " + attempt);
                return new BatteryReading(3864);
            }
            finally
            {
                Interlocked.Decrement(ref inFlight);
                completed.Set();
            }
        });
        void AwaitQuery()
        {
            if (!completed.WaitOne(TimeSpan.FromSeconds(5)))
                throw new TimeoutException("Synthetic query did not finish");
        }
        string Collect(TimeSpan time)
        {
            string? result = null;
            if (!SpinWait.SpinUntil(() => (result = refresh.Update(time)) is not null,
                    TimeSpan.FromSeconds(5)))
                throw new TimeoutException("Query result was not collected");
            return result!;
        }

        check(!refresh.Automatic && refresh.Interval == TimeSpan.FromSeconds(5),
            "automatic refresh defaults OFF with default 5-second interval");
        refresh.Update(TimeSpan.Zero);
        AwaitQuery();
        Collect(TimeSpan.Zero);
        refresh.Update(TimeSpan.FromHours(1));
        check(calls == 1, "startup query occurs once; OFF never polls");

        refresh.ToggleAutomatic();
        refresh.Update(TimeSpan.FromHours(1));
        AwaitQuery();
        check(Collect(TimeSpan.FromHours(1)).Contains("Synthetic disconnect"),
            "enabling automatic refresh queries immediately; polling errors become display results");
        refresh.Update(TimeSpan.FromHours(1) + TimeSpan.FromSeconds(4.999));
        check(calls == 2, "no automatic query before 5 seconds");
        refresh.Update(TimeSpan.FromHours(1) + refresh.Interval);
        AwaitQuery();
        check(Collect(TimeSpan.FromSeconds(3605)).Contains("Synthetic battery reading 3"),
            "polls at 5 seconds and recovers after a failed query");

        entered.Reset();
        release.Reset();
        try
        {
            refresh.RequestManual();
            refresh.Update(TimeSpan.FromSeconds(3606));
            check(entered.Wait(TimeSpan.FromSeconds(5)), "manual refresh starts while automatic mode is ON");
            refresh.RequestManual();
            refresh.ToggleAutomatic(); // OFF
            refresh.ToggleAutomatic(); // ON: immediate request while busy
            refresh.Update(TimeSpan.FromHours(2));
            check(calls == 4 && maxInFlight == 1, "manual, toggle and overdue polling never overlap HID queries");
            refresh.ToggleAutomatic(); // OFF cancels its queued immediate request.
        }
        finally { release.Set(); }
        AwaitQuery();
        Collect(TimeSpan.FromHours(2)); // The coalesced manual request still runs.
        AwaitQuery();
        Collect(TimeSpan.FromHours(2));
        refresh.Update(TimeSpan.FromHours(3));
        check(calls == 5 && !refresh.Automatic && maxInFlight == 1,
            "OFF cancels automatic polling while preserving a queued manual refresh");

        refresh.ToggleAutomatic();
        refresh.Dispose();
        refresh.Update(TimeSpan.FromDays(1));
        refresh.RequestManual();
        refresh.ToggleAutomatic();
        refresh.Update(TimeSpan.FromDays(2));
        check(calls == 5 && !refresh.Automatic, "quit cancels pending work without waiting for the polling interval");
    }

    private static void CheckRefreshIntervals(Action<bool, string> check)
    {
        int calls = 0;
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim(true);
        using var refresh = new InteractiveRefresh(output =>
        {
            Interlocked.Increment(ref calls);
            entered.Set();
            if (!release.Wait(TimeSpan.FromSeconds(5)))
                throw new TimeoutException("Synthetic interval query was not released");
            output.WriteLine("Synthetic interval reading");
            return new BatteryReading(3864);
        });
        void Collect(TimeSpan now)
        {
            if (!SpinWait.SpinUntil(() => refresh.Update(now) is not null, TimeSpan.FromSeconds(5)))
                throw new TimeoutException("Interval query result was not collected");
        }

        refresh.Update(TimeSpan.Zero);
        Collect(TimeSpan.Zero);
        var now = TimeSpan.FromSeconds(1);
        foreach (int seconds in new[] { 15, 30, 60, 5 })
        {
            refresh.CycleInterval(now);
            check(refresh.Interval == TimeSpan.FromSeconds(seconds), $"interval cycles to {seconds} seconds while OFF");
            now += TimeSpan.FromMinutes(2);
            refresh.Update(now);
            check(calls == 1 && !refresh.Automatic, "interval selection while OFF never starts a query");
        }

        refresh.ToggleAutomatic();
        refresh.Update(now);
        Collect(now);
        check(calls == 2, "enabling after interval selection still queries immediately");
        foreach (int seconds in new[] { 15, 30, 60, 5 })
        {
            now += TimeSpan.FromSeconds(1);
            refresh.CycleInterval(now);
            int before = calls;
            var due = now + TimeSpan.FromSeconds(seconds);
            refresh.Update(due - TimeSpan.FromMilliseconds(1));
            check(calls == before && refresh.Interval == TimeSpan.FromSeconds(seconds),
                $"changing to {seconds} seconds while polling resets the deadline from the change");
            refresh.Update(due);
            Collect(due);
            check(calls == before + 1, $"automatic query starts at the selected {seconds}-second deadline");
            now = due;
        }

        entered.Reset();
        release.Reset();
        try
        {
            refresh.RequestManual();
            refresh.Update(now);
            check(entered.Wait(TimeSpan.FromSeconds(5)), "synthetic query is active for interval change");
            now += TimeSpan.FromSeconds(10); // The previous 5-second deadline is overdue.
            refresh.CycleInterval(now); // 15 seconds
            refresh.Update(now);
        }
        finally { release.Set(); }
        int activeCalls = calls;
        Collect(now);
        refresh.Update(now + TimeSpan.FromSeconds(14.999));
        check(calls == activeCalls, "interval change during an active query cancels the overdue poll");
        refresh.Update(now + TimeSpan.FromSeconds(15));
        Collect(now + TimeSpan.FromSeconds(15));
        check(calls == activeCalls + 1, "active query finishes before polling resumes at the changed deadline");

        refresh.ToggleAutomatic(); // OFF
        refresh.CycleInterval(now + TimeSpan.FromSeconds(16)); // 30 seconds
        refresh.Update(now + TimeSpan.FromHours(1));
        check(calls == activeCalls + 1 && refresh.Interval == TimeSpan.FromSeconds(30),
            "changing interval after disabling polling leaves it OFF without querying");
    }

    private sealed class ControlledClock : TimeProvider
    {
        internal DateTimeOffset WallTime = new(2026, 11, 4, 12, 0, 0, TimeSpan.Zero);
        internal long Ticks;
        internal Action? TimestampCaptured;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override DateTimeOffset GetUtcNow() => WallTime;
        public override long GetTimestamp()
        {
            long timestamp = Ticks;
            TimestampCaptured?.Invoke();
            return timestamp;
        }
        internal void Advance(TimeSpan elapsed)
        {
            Ticks += elapsed.Ticks;
            WallTime += elapsed;
        }
    }

    private static void CheckMonitoringState(Action<bool, string> check)
    {
        var clock = new ControlledClock();
        var state = new MonitoringState(clock);
        BatteryQueryResult Result(BatteryReading? reading) =>
            new(reading, clock.GetLocalNow(), clock.GetTimestamp(), "");
        string Display()
        {
            using var output = new StringWriter();
            BatteryDisplay.Print(state, output);
            return output.ToString();
        }
        check(state.LastReading is null && state.LastSuccessfulReading is null &&
            state.ReadingAge is null && !state.IsConnected && !state.IsStale,
            "no success has no reading, timestamp or age");
        state.Apply(Result(null));
        check(Display().Contains("Battery: Unavailable") && Display().Contains("Last successful reading: Never") &&
            Display().Contains("Reading age: Unavailable"), "first failed query displays unavailable without a fabricated reading");
        var first = new BatteryReading(3864);
        var firstTime = clock.GetLocalNow();
        state.Apply(Result(first));
        check(state.LastReading == first && state.LastSuccessfulReading == firstTime &&
            state.ReadingAge == TimeSpan.Zero && state.IsConnected && !state.IsStale,
            "first success records data, local timestamp and fresh connection");
        check(Display().Contains("Battery: 75%") && Display().Contains("Status: Connected") &&
            Display().Contains("2026-11-04 12:00:00 +00:00") && !Display().Contains("STALE"),
            "fresh display includes local timestamp and connected status");
        clock.Advance(TimeSpan.FromSeconds(12));
        check(state.ReadingAge == TimeSpan.FromSeconds(12) && Display().Contains("Reading age: 12 seconds"),
            "age advances in seconds without querying");
        clock.WallTime -= TimeSpan.FromDays(1);
        check(state.ReadingAge == TimeSpan.FromSeconds(12) && state.LastSuccessfulReading == firstTime,
            "backward wall clock change cannot affect age or stored timestamp");
        clock.Advance(TimeSpan.FromMilliseconds(47999));
        check(Display().Contains("Reading age: 59 seconds"), "age floors fractional seconds below one minute");
        clock.Advance(TimeSpan.FromMilliseconds(1));
        check(Display().Contains("Reading age: 1 minute"), "age switches to whole minutes at sixty seconds");
        clock.Advance(TimeSpan.FromSeconds(60));
        state.Apply(Result(null));
        check(state.LastReading == first && state.LastSuccessfulReading == firstTime &&
            state.ReadingAge == TimeSpan.FromMinutes(2) && state.IsStale && !state.IsConnected,
            "communication failure preserves last reading and its original timestamp and age");
        check(Display().Contains("Battery: 75% (STALE)") && Display().Contains("Voltage: 3864 mV") &&
            Display().Contains("Status: Disconnected / Unavailable") && Display().Contains("Reading age: 2 minutes"),
            "cached display labels stale data and minutes while disconnected");
        clock.WallTime += TimeSpan.FromDays(3);
        state.Apply(Result(null));
        check(state.LastSuccessfulReading == firstTime && state.ReadingAge == TimeSpan.FromMinutes(2),
            "repeated failure and forward wall clock change preserve successful timestamp and monotonic age");
        var second = new BatteryReading(3750);
        state.Apply(Result(second));
        check(state.LastReading == second && state.LastSuccessfulReading == clock.GetLocalNow() &&
            state.ReadingAge == TimeSpan.Zero && state.IsConnected && !state.IsStale && !Display().Contains("STALE"),
            "recovery replaces reading and timestamp and clears stale status");
        clock.Advance(TimeSpan.FromSeconds(60));
        state.Apply(Result(first));
        check(state.LastReading == first && state.LastSuccessfulReading == clock.GetLocalNow() &&
            state.ReadingAge == TimeSpan.Zero, "multiple successful readings each reset timestamp and age");
    }

    private static void CheckMonitoringRefresh(Action<bool, string> check)
    {
        var clock = new ControlledClock();
        int calls = 0;
        using var live = new InteractiveRefresh(_ =>
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            if (++calls == 3) throw new IOException("Synthetic communication failure");
            return calls == 2 ? null : new BatteryReading(3864 - calls);
        }, clock);
        void CollectLive(TimeSpan now)
        {
            if (!SpinWait.SpinUntil(() => live.Update(now) is not null, TimeSpan.FromSeconds(5)))
                throw new TimeoutException("Monitoring result was not collected");
        }
        live.Update(TimeSpan.Zero);
        CollectLive(TimeSpan.Zero);
        var initialTime = live.State.LastSuccessfulReading;
        check(live.State.IsConnected && live.State.ReadingAge == TimeSpan.Zero,
            "startup refresh publishes successful monitoring state");
        live.RequestManual();
        live.Update(TimeSpan.FromSeconds(2));
        CollectLive(TimeSpan.FromSeconds(2));
        check(live.State.IsStale && live.State.LastSuccessfulReading == initialTime,
            "manual failed result marks cached reading stale without advancing timestamp");
        live.ToggleAutomatic();
        live.Update(TimeSpan.FromSeconds(3));
        CollectLive(TimeSpan.FromSeconds(3));
        check(live.State.IsStale && live.State.LastSuccessfulReading == initialTime,
            "automatic query exception preserves stale state and timestamp");
        live.Update(TimeSpan.FromSeconds(8));
        CollectLive(TimeSpan.FromSeconds(8));
        check(live.State.IsConnected && !live.State.IsStale && live.State.LastReading?.Millivolts == 3860 &&
            live.State.LastSuccessfulReading > initialTime && live.State.ReadingAge == TimeSpan.Zero,
            "scheduled automatic recovery updates data and timestamps and clears stale status");
        live.RequestManual();
        live.Update(TimeSpan.FromSeconds(9));
        CollectLive(TimeSpan.FromSeconds(9));
        check(live.State.LastReading?.Millivolts == 3859 && live.State.ReadingAge == TimeSpan.Zero,
            "manual success during automatic mode updates monitoring state");
        live.ToggleAutomatic();
        clock.Advance(TimeSpan.FromMinutes(2));
        live.Update(TimeSpan.FromHours(1));
        check(calls == 5 && live.State.ReadingAge == TimeSpan.FromMinutes(2) && live.State.IsConnected,
            "age advances while automatic mode is OFF without extra queries or invented disconnects");
        live.RequestManual();
        live.Update(TimeSpan.FromHours(1) + TimeSpan.FromSeconds(1));
        CollectLive(TimeSpan.FromHours(1) + TimeSpan.FromSeconds(1));
        check(calls == 6 && !live.Automatic && live.State.LastReading?.Millivolts == 3858 &&
            live.State.LastSuccessfulReading == clock.GetLocalNow() && live.State.ReadingAge == TimeSpan.Zero,
            "manual success while automatic mode is OFF resets timestamp and age");
    }

    private static void CheckQueryCompletionTime(Action<bool, string> check)
    {
        var clock = new ControlledClock();
        using var captured = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        clock.TimestampCaptured = () =>
        {
            captured.Set();
            if (!release.Wait(TimeSpan.FromSeconds(5)))
                throw new TimeoutException("Synthetic completion timestamp was not released");
        };
        using var refresh = new InteractiveRefresh(_ => new BatteryReading(3864), clock);
        var completionTime = clock.GetLocalNow();
        refresh.Update(TimeSpan.Zero);
        try
        {
            check(captured.Wait(TimeSpan.FromSeconds(5)), "successful worker captures its completion timestamp");
            check(refresh.State.LastReading is null, "in-flight query does not publish incomplete state");
            clock.Advance(TimeSpan.FromSeconds(12));
            clock.TimestampCaptured = null;
        }
        finally { release.Set(); }
        if (!SpinWait.SpinUntil(() => refresh.Update(TimeSpan.FromSeconds(12)) is not null,
                TimeSpan.FromSeconds(5)))
            throw new TimeoutException("Delayed completion was not collected");
        check(refresh.State.LastSuccessfulReading == completionTime &&
            refresh.State.ReadingAge == TimeSpan.FromSeconds(12),
            "delayed UI collection retains actual query completion time and elapsed age");
    }

    private sealed class FakeTransport(byte[] response, string failure = "") : IFeatureTransport
    {
        public List<string> Calls { get; } = [];
        public void SetFeature(byte[] packet)
        {
            string step = packet.SequenceEqual(Protocol.StepA()) ? "A" :
                packet.SequenceEqual(Protocol.StepB()) ? "B" :
                packet.SequenceEqual(Protocol.StepD()) ? "D" : throw new InvalidOperationException("Unobserved packet");
            Call(step);
        }
        public void GetFeature(byte[] buffer)
        {
            if (!buffer.SequenceEqual(Protocol.GetBuffer())) throw new InvalidOperationException("Wrong GET buffer");
            Call("C");
            response.CopyTo(buffer, 0);
        }
        private void Call(string step)
        {
            Calls.Add(step);
            if (failure.Split(',').Contains(step)) throw new IOException("Synthetic failure at " + step);
        }
    }
}
