# v0.0.3 Alpha

Changes since v0.0.2 Alpha:

- Press I to cycle the automatic refresh interval through 5, 15, 30, and 60 seconds.
- The menu shows the timestamp and age of the last successful reading. It marks
  cached readings as stale after a failed query and shows fresh data on recovery.
- Press L to toggle optional CSV logging for successful battery queries.
- The console updates changed rows in place to reduce flicker during refresh,
  age updates, and logging changes.
- The self-contained, single-file Windows x64 release is
  `publish/AsusH3BatteryMonitor.exe`.

Battery percentages are approximate. Voltage readings have not been independently
verified with a multimeter, and charging detection is unconfirmed.

# v0.0.2 Alpha

Changes since v0.0.1:

- Press R to refresh, A to toggle automatic refresh, and Q to exit without Enter.
- Automatic refresh starts disabled; enabling it queries immediately, then every 5 seconds.
- Manual and automatic queries share one worker, preventing overlapping transactions.
- Refresh errors stay in the menu. Automatic mode retries after headset or USB dongle reconnection; press R to retry when automatic mode is off.
- Improved offline self-tests cover refresh scheduling and report actual failures. All 49 checks pass with exit code 0.
- Distributed as a self-contained, single-file Windows x64 console executable.

Battery percentage estimates remain experimental; voltage accuracy is unverified
and charging detection is unconfirmed. HID packets, transaction order and waits,
voltage parsing, and battery percentage thresholds are unchanged.
