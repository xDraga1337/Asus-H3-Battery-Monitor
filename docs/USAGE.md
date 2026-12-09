# ASUS TUF Gaming H3 Wireless Battery Monitor

Version **v0.0.3 Alpha** (project version `0.0.3-alpha`). Supported device: **ASUS TUF Gaming H3 Wireless**.

This Windows x64 console reader performs one known-working HID feature-report
transaction, then shows an approximate battery percentage and the reported
millivolts. The protocol is reverse engineered and experimental.

## Run

For a development build, run `build-dev.ps1` from the repository root, then copy
`dev\AsusH3BatteryMonitor_dev.exe` anywhere and double-click it. The console
stays open with **R** to refresh, **A** to toggle automatic refresh, **I** to cycle the interval, **L** to toggle CSV logging, and **Q** to
quit (no Enter). Automatic refresh is **OFF by default**. Enabling it requests a
battery query immediately, then polls at the selected interval (5 seconds by default).
**I** cycles **5, 15, 30, 60 seconds**, then returns to 5. The displayed interval
updates immediately; the next automatic query is scheduled one selected interval
from the change. While automatic refresh is OFF, selecting an interval does not
start a query. The selection lasts for the current session. A busy query always
finishes before another starts; missed polls never build a backlog.
Manual and automatic requests share one worker; transactions never overlap.
The menu updates changed rows in place. If the window is too small, an
ellipsis marks clipped text or details. For a complete one-shot diagnostic,
run the EXE with `--diagnostic > diagnostic.txt 2>&1` from PowerShell. Errors remain
in the menu so manual or automatic refresh can recover after the headset or USB
dongle reconnects. With automatic refresh enabled, recovery is attempted on
the next scheduled query after reconnection; with it disabled, press R.
Q stops scheduling immediately and lets any active transaction
finish its existing cleanup before exiting; it never waits for the next poll. From PowerShell:

```powershell
.\AsusH3BatteryMonitor.exe
```

Example:

```text
ASUS TUF Gaming H3 Wireless
Battery: 50%
Voltage: 3782 mV
Status: Connected

Last successful reading: 2026-11-04 14:32:08 +02:00
Reading age: 12 seconds

Automatic refresh: OFF (5 seconds)
Logging: OFF
[R] Refresh  [A] Auto  [I] Interval  [L] Logging  [Q] Quit

```

Each successful manual or automatic query records its local completion time
(date, time and UTC offset). **Last successful reading** retains that timestamp
until the next success. **Reading age** advances independently every second,
showing whole seconds below one minute and whole minutes thereafter, even with
automatic refresh OFF. Age and scheduling use monotonic clocks, so changing the
Windows clock does not change the elapsed age.

If a query fails, the last valid percentage and voltage remain visible, with
**(STALE)** on the battery line and **Status: Disconnected / Unavailable**.
The failed attempt never resets the successful timestamp or age. Before the
first success, battery, voltage and age are unavailable and the timestamp says
**Never**. A successful refresh automatically clears STALE and restores
**Status: Connected**. Status reflects the most recent completed query; unplugging
is detected on the next manual or scheduled query, without additional HID polls.
An old reading alone does not imply disconnection; STALE means communication
failed after that reading. A query in progress retains the previous state.

The refresh controller exposes a console-independent monitoring state containing
the cached battery reading, timestamp, monotonic age, connection state and stale
flag. This can also support a future tray UI; no GUI dependencies are included.

Unavailable devices, an unavailable required collection, rejected responses or
failed feature transactions produce `Headset not connected or unavailable.`

For detailed HID paths, report metadata, packets, timestamps, every response byte
and exceptions:

```powershell
.\AsusH3BatteryMonitor.exe --diagnostic
```

`--inspect` prints device metadata without sending a feature transaction.
`--self-test` runs synthetic offline checks without accessing HID devices.
`--help` lists options and exit codes. Redirected runs remain one-shot. There is no GUI or tray.

## Optional battery discharge CSV logging

Press **L** to turn logging ON or OFF. Logging starts **OFF** each time the app
runs. The menu shows its state, active CSV path, and any file error. Enabling
creates a new timestamped session with a unique suffix and never overwrites an
existing session. The header is written immediately; the first measurement is
the next successful fresh query, including one already in progress when enabled.
Enabling does not copy the cached reading. Use **R** for manual samples or **A**
and **I** for automatic sampling at 5/15/30/60 seconds.

During local development, logs are stored in:

```text
D:\programming\BIGPROJECTS\AsusH3BatteryMonitor\logs\
```

The app locates this directory by walking up from its executable/build directory
and checking the existing project and build-script layout, independently of the
current working directory. It creates `logs/` when needed. A standalone copy
outside the source tree defaults to
`%LOCALAPPDATA%\AsusH3BatteryMonitor\logs\`, rather than the EXE directory.
For an explicit installation location, set `ASUSH3_LOG_DIRECTORY` to an absolute
directory before starting the app, for example in PowerShell:

```powershell
$env:ASUSH3_LOG_DIRECTORY = 'D:\HeadsetMeasurements\logs'
.\AsusH3BatteryMonitor.exe
```

That setting takes precedence over repository discovery. An invalid path or
permission/write error is displayed and logging remains or becomes OFF; HID
refresh continues. Fix the location or permissions and press L to retry.
The directory is resolved when logging is first enabled. No CSVs are made by
help, inspection, self-test, or redirected one-shot runs.

```csv
timestamp,voltage_mv,estimated_percent
2026-11-14T14:00:00.0000000+02:00,4020,100
2026-11-14T14:05:00.0000000+02:00,3998,100
```

Timestamps are ISO 8601 local query-completion times with fractional seconds and
UTC offset. Numbers use invariant formatting. Rows are appended in serialized
query-completion order; failed attempts, stale cached data and console redraws
never create measurements. Each header and row is flushed to the operating
system immediately. L/OFF closes the file. Q or Ctrl+C lets the active transaction finish
and logs its successful result if enabled, then closes the session. Forced
termination cannot guarantee the final row; OS flushes do not guarantee survival
of power loss. A failed write may leave a partial final row; inspect it before
analysis. Changes to the Windows clock can make wall-clock timestamps go
backwards; acquisition order is retained without rewriting measured times.

Voltage is the primary calibration data. Percentages remain the current
provisional estimates; logging does not change the mapping or infer charging.
For useful discharge curves, record unplugged sessions and separately note
charging, headset activity, disconnects and shutdown times. Logs contain no
charging-state field and cannot establish battery capacity or validated voltage
accuracy by themselves. Session CSV files stay local and `/logs/` is ignored.

## Approximate battery levels

Voltage readings have not been independently verified with a multimeter.
These are explicitly approximate stepped discharge estimates, not calibrated
state-of-charge percentages or direct percentages reported by the headset.
Battery percentage estimates are experimental. Voltage accuracy has not been
independently verified against a calibrated meter; displayed millivolts should
not be treated as a validated physical measurement.

| Millivolts | Displayed level |
| --- | --- |
| >= 3950 | 100% |
| >= 3850 and < 3950 | 75% |
| >= 3750 and < 3850 | 50% |
| >= 3500 and < 3750 | 25% |
| < 3500 | 0% (critically low) |

User-observed discharge data:

| Voltage | Armoury Crate / observed state |
| --- | --- |
| 3996 mV | 100% |
| 3917 mV | 75% |
| 3768 mV | 50% |
| 3750 mV | 25% |
| 3694 mV | 25% |
| 3691 mV | 25% |
| 3659 mV | 25% |
| 3407 mV | Effectively empty; could not power back on until charging |

The requested mapping deliberately shows 50% at 3750 mV despite the observed 25%
reading. More measurements are needed before changing the approximation.

## Charging limitation

**Charging detection is not confirmed in v0.0.3 Alpha.** Observed charging voltages
include 3998 mV and 4303 mV. Charging elevates voltage and can make this mapping
show 100% when the battery is not full. The normal reader behavior is preserved;
use its percentage as a rough indication while unplugged. A displayed 100%
does not establish that charging is complete.

The available evidence contains a H3 response fixture and voltage observations,
but no paired full responses labelled charging/unplugged that establish a H3
charging field. Another headset model's charging flag cannot confirm this one.
No voltage heuristic or speculative flag is used, and no new HID commands were
added. `BatteryReading.IsCharging` remains unknown (`null`) in normal execution.
`BatteryDisplay` is prepared for future confirmed detection: charging shows
`Battery: Unknown`, or `Battery: ~25%` when an independently supported estimate
is available. It never derives that charging estimate from elevated voltage.

## Preserved protocol

`src/Protocol.cs` is copied byte-for-byte from the read-only working probe.
Device selection remains VID `0B05`, PID `1963`, interface `MI_03`, collection
`FF00:0001`, feature report ID `FF`, 64 bytes including ID, and exactly one
eligible path. The same A -> B -> C -> D packets and three 35 ms waits are used
by default. Existing optional delays (20/35/50/100 ms) are preserved.

The existing response-prefix check remains unchanged. Bytes `[11]` and `[12]`
are decoded little-endian as millivolts by the existing parser. Transaction
cleanup, stream options and timeout settings remain unchanged. Each refresh uses
one transaction with no internal retries or additional charging commands.

## Build and layout

The project publishes a **self-contained single-file Windows x64 EXE**, bundling
the .NET runtime and HidSharp. No separate .NET installation or companion DLLs
are needed. Bundled native runtime libraries may extract to a temporary folder
when run; that folder must be writable.

The v0.0.3 Alpha release executable is `publish/AsusH3BatteryMonitor.exe`.
Development builds use a separate executable. From Windows PowerShell in
the repository root:

```powershell
.\build-dev.ps1
.\dev\AsusH3BatteryMonitor_dev.exe --self-test
.\dev\AsusH3BatteryMonitor_dev.exe
```

The script prefers `C:\Users\M\.dotnet\dotnet.exe`, then checks PATH and the
standard Windows .NET installation for a stable .NET 10 SDK. It selects that SDK
using an isolated `global.json` under `tmp/`, leaving the repository SDK pin
unchanged. It can be invoked from another directory using its full path.

Each invocation removes the previous development EXE, runs source offline
self-tests, publishes to a fresh staging directory, copies the result to
`dev/AsusH3BatteryMonitor_dev.exe`, and runs that EXE with `--self-test`. A nonzero
exit, missing output, or failed EXE test fails the script and removes the target
EXE. No success message is printed for an earlier build. Offline tests use
synthetic data and never access HID devices.

The development EXE goes under `dev/`; build intermediates and staging files
stay under `tmp/`. Restore uses locked package versions and may require network
access for uncached packages. Restore uses the local
HidSharp archive when present and official NuGet for missing packages, including
the Windows runtime pack. No publish to GitHub or release creation is performed.

- `src/Program.cs`: CLI, console controls, unchanged device selection and HID handoff.
- `src/InteractiveRefresh.cs`: serialized refresh scheduling and buffered query output.
- `src/BatteryCsvLogger.cs`: reusable CSV session writer and development/standalone path resolution.
- `src/MonitoringState.cs`: query results and cached reading, timestamp, age and connection state.
- `src/Protocol.cs`: preserved packets, transaction, parser and diagnostics.
- `src/BatteryDisplay.cs`: approximate mapping and presentation.
- `src/OfflineChecks.cs`: synthetic protocol, presentation and refresh scheduling checks.
- `build-dev.ps1`: development build and offline verification script.
- `dev/`: generated development executable; ignored by Git.
- `publish/`: existing manual publish output; ignored by Git.
- `tmp/` and `packages/`: local build output, staging, helpers and caches; ignored by Git.
- `notes/`: build and verification evidence.

The active source tree is `src/` at the repository root. `global.json`,
`Directory.Build.props`, and `NuGet.Config` also live at the root.
`docs/USAGE.md` contains this guide. Existing generated artifacts are preserved
under `tmp/prior-structure/`. The Desktop working project remains read-only.

See the repository-root [RELEASE_NOTES.md](../RELEASE_NOTES.md) for changes since v0.0.1.
