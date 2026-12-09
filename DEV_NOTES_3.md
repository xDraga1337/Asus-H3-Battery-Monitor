# v0.0.3 development notes: timestamps and stale readings

This is development toward v0.0.3, not a release. Version metadata remains
`0.0.2-alpha`. No Git or GitHub operations were performed.

## Features and behavior

- Every successful battery query records its local completion time, including
  date and UTC offset. The display uses a fixed timestamp format.
- Reading age uses monotonic elapsed time, independently of the wall clock.
  The console redraws every second without issuing additional HID queries.
  Age shows whole seconds below one minute and whole minutes thereafter.
- A failed query preserves the last valid battery reading and its original
  timestamp. The battery line gains `(STALE)` and connection status becomes
  `Disconnected / Unavailable`. Further failures do not reset reading age.
- Before any success, battery, voltage and reading age are unavailable;
  `Last successful reading` says `Never`.
- A successful subsequent query replaces the cached reading and timestamp,
  resets age, clears stale status, and restores `Connected` automatically.
- Connection status describes the latest completed query. Disconnects become
  visible on the next manual or scheduled query. Age alone does not mark data
  stale, and a pending query retains the previous completed state.

## Implementation decisions and files changed

- `src/MonitoringState.cs` (new): typed query results and console-independent
  state containing the last valid `BatteryReading`, local timestamp, monotonic
  age, connection state and derived stale flag. `TimeProvider` permits controlled
  offline clocks. Failed results update connection state without replacing data.
- `src/InteractiveRefresh.cs`: the existing serialized worker now returns a typed
  reading and captures its wall-clock and monotonic timestamps when the query
  completes. The controller applies completed results on its owning thread.
  Delayed UI collection does not make an old result appear newly acquired.
- `src/Program.cs`: passes successful reading data from the existing HID query
  into the controller, renders monitoring state, and refreshes age once per
  second. A nonzero query status is treated as failure even if data was produced
  before later cleanup failed. Successful one-shot reads also show time and age.
- `src/BatteryDisplay.cs`: renders timestamps, age, unavailable state, connection
  status and stale labels using the existing percentage calculation and style.
- `src/OfflineChecks.cs`: adds controlled-clock and synthetic-result checks for
  state transitions, age, clock changes, delayed collection and refresh modes.
- `docs/USAGE.md`: explains the displays, recovery behavior and polling limits.
- `dev/AsusH3BatteryMonitor_dev.exe`: rebuilt and verified development executable.
- `DEV_NOTES_3.md`: this development record.

The R/A/I/Q controls, 5/15/30/60-second intervals, monotonic scheduling,
serialized HID transactions, device enumeration and reconnection behavior are
preserved. Protocol commands, parsing, transaction delays and percentage
thresholds were not changed. No GUI dependencies or additional projects were added.

## Build, tests and problems resolved

The existing `build-dev.ps1` workflow completed successfully using the Windows
.NET SDK `10.0.401`. It ran source offline checks, published the self-contained
Windows x64 executable, copied it into `dev/`, and tested that exact EXE.

- Source offline checks: **93 passed**, exit code 0.
- Development EXE offline checks: **93 passed**, exit code 0.
- Build/publish: succeeded without warnings or errors; warnings remain errors.
- Offline checks use synthetic data and do not enumerate or access HID devices.

Coverage includes first and repeated successes, missing initial data, age in
seconds and minutes, minute-boundary rounding, backward/forward wall-clock
changes, retained data after failures, stale display, recovery, manual refresh
with automatic mode both ON and OFF, automatic recovery, actual completion time
rather than UI collection time, and existing serialized scheduling/interval tests.

The first test run exposed locale-dependent time separators: the Windows locale
rendered dots instead of the expected colons. Timestamp rendering now explicitly
uses invariant formatting while preserving the captured local time and offset.
The complete build workflow passed after that correction.

## Manual testing with the physical headset

1. Run `dev\AsusH3BatteryMonitor_dev.exe` in a normal interactive Windows console
   with the dongle attached and the headset available. Confirm a valid battery
   reading, voltage, `Connected`, local success timestamp and increasing age.
2. With auto refresh OFF, wait and confirm age increases without the timestamp
   changing. Press R; a successful query must update the timestamp and reset age.
3. Press A to enable auto refresh. Confirm an immediate query, then periodic
   successful timestamp updates. Press I through 5, 15, 30 and 60 seconds and
   confirm the selected interval controls the next automatic refresh.
4. Disconnect/power off the headset, then trigger R or wait for the next poll.
   Confirm the previous percentage and voltage remain, `(STALE)` appears,
   status becomes unavailable, and the successful timestamp does not change.
   Repeat with the dongle unplugged, allowing for existing HID timeout behavior.
5. Reconnect the dongle/headset. With auto refresh ON, verify the next successful
   poll restores `Connected` and clears `(STALE)`; with it OFF, press R.
6. Start the app with no available headset. Confirm unavailable values and `Never`.
   Reconnect and refresh to confirm the first valid reading appears correctly.
7. Leave a reading for over a minute and confirm age switches to minutes.
   Exercise R/A/I during queries and Q to check responsive controls and orderly
   exit after any active transaction completes its cleanup.

Physical headset testing was not performed during this task. Offline checks
cannot establish real USB/HID behavior or console appearance. Charging detection
remains unconfirmed; the existing voltage-based percentage is approximate and
can be misleading while charging. No elapsed-age threshold or background
connection probe has been added.

## Future system tray development

Reuse the monitoring state and serialized controller for a future WinForms
`NotifyIcon` interface; do not derive state by parsing console text or duplicate
polling/HID logic. The current state is updated only by the controller thread;
a tray host should own that controller on one thread and marshal notifications
or snapshots as needed. Use monotonic age, not subtraction of displayed times.
An icon percentage should retain clear stale/unavailable semantics, while a
tooltip can show voltage, success time and age. Refresh and interval menu actions
should use the same controller requests. No tray UI is implemented here.


## Battery discharge logging implementation (2026-11-14)

This additional work remains development toward v0.0.3. Version metadata and
`DEV_NOTES.md` / `DEV_NOTES_2.md` were not edited. No Git commands or GitHub
operations were used. The earlier timestamp/stale-reading notes above remain
historical; the test count below supersedes their earlier count for this build.

### Implemented behavior and files

- `src/BatteryCsvLogger.cs` (new): console-independent, synchronized logging
  service; OFF by default, explicit session toggles, CreateNew filenames with
  timestamp plus GUID, duplicate/older-result filtering using monotonic completion
  timestamps, invariant CSV, immediate header/row flush, clean disposal, and
  contained directory/open/write/flush/close failures. File errors disable
  logging and expose a message for presentation; enabling again retries.
- `src/InteractiveRefresh.cs`: optional completion callback after the existing
  query returns and its timestamp is captured. The serialized worker sends each
  result once, including an active query drained during exit. It does not log
  cached monitoring state or alter HID selection, protocol, parsing or timing.
- `src/Program.cs`: L toggle, ON/OFF indicator, active path and visible errors.
  Path resolution is deferred until logging is requested so invalid logging
  configuration cannot block HID access. Disposal finishes refresh work before
  closing logging. Ctrl+C also requests orderly cleanup. R/A/I/Q and stale/timestamp behavior remain intact.
- `src/OfflineChecks.cs`: 28 additional offline checks (121 total), including
  OFF/ON/OFF/restart, file creation, invariant timestamp/numbers, failed and
  duplicate results, row order, immediate flush and exclusive reopen after close,
  directory/file/write/flush/disposal failures, retry, development path discovery,
  standalone fallback/configuration, manual/automatic integration, and active
  query completion on exit. All fixtures are synthetic and temporary.
- `.gitignore`: added only the requested `/logs/` exclusion and its comment.
- `docs/USAGE.md`, `README.md`: logging controls, locations, configuration and
  calibration limitations. `DEV_NOTES_3.md`: this additional development record.
- `dev/AsusH3BatteryMonitor_dev.exe`: rebuilt self-contained Windows x64 development
  artifact. Build intermediates remain under the existing `tmp/` directory.

### CSV and storage

Header: `timestamp,voltage_mv,estimated_percent`. Example row:
`2026-11-14T14:00:00.0000000+02:00,4020,100`.

Only successful fresh query completions are recorded. Percentages use the
unchanged approximate mapping. Results arriving while OFF are not replayed.
Repeated voltage values from distinct queries are valid separate measurements.
Rows preserve acquisition order; wall-clock corrections can make displayed CSV
timestamps regress, without changing their actual captured times.

Development `dev/`, nested `tmp/build/`, and repository `publish/` layouts resolve
repository `logs/` by walking from AppContext.BaseDirectory and requiring both
`src/AsusH3BatteryMonitor.csproj` and `build-dev.ps1`. CWD is never used. The local
location is `D:\programming\BIGPROJECTS\AsusH3BatteryMonitor\logs\`.
Standalone installations outside this source tree use
`%LOCALAPPDATA%\AsusH3BatteryMonitor\logs\`. An absolute
`ASUSH3_LOG_DIRECTORY` override has highest priority, allowing a future installer
to choose appropriate storage without a repository or a writable EXE directory.

### Validation and problems resolved

Executed the unchanged `build-dev.ps1` through Windows PowerShell from WSL.
Windows SDK: 10.0.401. Source self-test: **121 passed**; publish succeeded;
rebuilt development EXE self-test: **121 passed**. No compiler warnings/errors
were reported, and warnings remain errors. Build evidence is local at
`tmp/battery-logging-build.txt`. The script validates the exact copied EXE and
fails rather than leaving a stale development executable on errors.

The initial test reader used File.ReadAllLines, whose Windows sharing mode
conflicts with an active writer. The offline helper now opens a read-only stream
with FileShare.ReadWrite so it can inspect flushed rows during a session. The
production writer allows concurrent readers and retains exclusive write access.
The retry fixture also uses a new writer for each reopened session, matching
real file behavior. All checks passed after these fixture corrections.

No Docker, deployment, release, package, credential, or version changes were
needed. Logs contain only completion time, millivolts and estimated percent.
No secrets were introduced; credential rotation is not required by these edits.
No physical hardware testing was performed; real HID and interactive console
behavior remains a manual verification step.

### Manual hardware checks and calibration limits

1. Run `dev\AsusH3BatteryMonitor_dev.exe` in an interactive Windows console. Confirm
   Logging OFF; opening the app should not create a CSV. Press L, confirm ON and
   repository logs path. A new file initially contains the header only unless a
   startup query was still completing.
2. Press R and check one new row for each successful query with the displayed
   raw millivolts and approximate percentage. Leave the app idle: age/display
   redraws must not append rows. Open the CSV in a viewer that permits sharing.
3. Press A and cycle I through all intervals. Confirm one row per successful
   query and no duplicate row when a manual request coincides with a timer.
4. Disconnect the headset/dongle. Failed attempts should retain stale display
   values without adding CSV measurements. Reconnect and refresh; rows resume.
5. Press L/OFF: file closes and refresh continues without appends. L/ON must
   create a different file without copying a prior cached reading. Q closes the
   session after any active transaction finishes. Restart defaults OFF.
6. Set ASUSH3_LOG_DIRECTORY to an unwritable or invalid location and launch:
   L should display an error and leave manual/automatic refresh working. Fix the
   location/permission and retry. Also test a standalone copy launched from an
   unrelated working directory; verify Local AppData or the explicit override.
7. For calibration, run unplugged discharge sessions and separately record
   headset usage, charging periods, disconnects and power-off times. Compare
   multiple cycles before proposing changes to the provisional mapping.

Each row is flushed to OS buffers, not guaranteed durable through power loss.
Abrupt termination or a disk failure can leave a partial final row. There is no
log rotation/retention or charging-state column. UTC offsets are retained but
wall-clock changes are not normalized. Files accumulate until manually managed.
Voltage remains primary calibration data; neither voltage accuracy nor charging
detection is established by these synthetic checks. Reuse the logging service
and existing serialized controller for a future tray UI; no GUI was added.


## Development executable filename (2026-11-14)

The development build now produces `dev/AsusH3BatteryMonitor_dev.exe` so it is
recognizable outside its folder. `build-dev.ps1` keeps the original publish
assembly name in staging, copies it to the suffixed development filename and
runs that exact file with `--self-test`. It removes an existing unsuffixed
legacy development EXE as well as the previous suffixed build before building;
failed builds remove the suffixed target. Version/assembly metadata and release
filenames are unchanged. README.md and docs/USAGE.md development paths, plus
this file's development artifact references, use the new name.

Validation: the unchanged 121 offline checks passed for source and the renamed
EXE through build-dev.ps1 (Windows .NET SDK 10.0.401). Publish/build succeeded
without reported warnings/errors. The suffixed EXE exists and the old filename
is absent in dev/. No hardware checks are needed for the filename-only change.
No Git commands, GitHub, Docker, deployment or credential changes were involved.

## Console flicker (2026-12-09)

`RunMenu` called `Console.Clear()` and printed the entire menu for every
one-second age tick, completed query, automatic refresh or interval toggle,
and logging toggle. Writing the frame with newlines could also wrap or scroll
the menu when diagnostics, a CSV path, or an error exceeded the window.

The menu now clears once at startup and updates only changed rows using cursor
positioning. Shorter or removed text is padded with spaces. Controls and
logging status stay ahead of optional CSV, logging error, and query details.
The renderer reserves space at the right and bottom edges to avoid ordinary
wrap and scroll, and repaints within the new viewport on resize. It clips
details that exceed the space available. Redirect `--diagnostic` output to
capture the complete one-shot diagnostic in a file. Protocol, refresh
scheduling, timestamp and stale-state logic, and CSV writing are unchanged.

`build-dev.ps1` cleans before building and targets
`dev/AsusH3BatteryMonitor.exe`. The clean Release build with Windows .NET SDK
10.0.401 reported 0 warnings and 0 errors. All 124 offline checks passed in
both the source run and the published EXE, including shorter replacement text,
CSV row removal, reconnection, and resize repaint. The pre-existing
`_dev.exe` artifact was moved to `/mnt/d/programming/BIGPROJECTS/AsusH3BatteryMonitor/tmp/previous-dev-77cfdcak/` so
`dev/` contains only the current executable.

Manual validation in an interactive Windows console remains open. Check that
the age ticks and automatic refresh do not flash or scroll, toggle logging,
disconnect and reconnect the headset, and resize the window around the menu
while it updates. The offline checks do not exercise Windows console rendering
or HID hardware.

## Development executable filename correction (2026-12-09)

`build-dev.ps1` again produces and tests `dev/AsusH3BatteryMonitor_dev.exe`.
It removes the old development filename after the new executable passes
`--self-test`. The old executable was running during this correction, so it
was moved to `tmp/retired-dev-kutqfetq/` without stopping the session.
The clean Windows build reported 0 warnings and 0 errors, and all 124 offline
checks passed in both the source run and published development EXE.
The SHA-256 of `publish/AsusH3BatteryMonitor.exe` matched before and after.

## v0.0.3 Alpha release preparation (2026-12-09)

The release includes selectable 5/15/30/60-second automatic refresh, the
last-successful timestamp and reading age, stale battery values during
disconnects, recovery on successful refresh, optional CSV logging, and
in-place console row updates. HID device selection, packets, parsing, timing,
and percentage thresholds retain their existing behavior.

The project now uses `0.0.3-alpha`. Windows reports file version `0.0.3.0`
and product version `0.0.3-alpha` with the SDK's source revision suffix.
The clean Windows x64 Release build using .NET SDK 10.0.401 reported 0
warnings and 0 errors. All 124 offline checks passed in the source run, the
staged single-file EXE, and the final `publish/AsusH3BatteryMonitor.exe`
(73,844,782 bytes). The existing development build remains separate at
`dev/AsusH3BatteryMonitor_dev.exe`. Direct inspection of the ignore rules
and index confirmed that local outputs are excluded.

The battery percentage is approximate, charging detection is unconfirmed,
and voltage readings have not been independently verified with a multimeter.
Manual headset, CSV, and interactive console flicker/resize checks remain
outstanding. Multiple-dongle support and a system tray interface are deferred
to v0.0.4 planning. Version control and release publication remain manual.
