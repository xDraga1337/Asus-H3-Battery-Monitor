# AsusH3BatteryMonitor

A ghetto experimental open-source turbo vibe coded battery monitor for the ASUS TUF Gaming H3 Wireless headset.

The project reads battery data directly from the headset dongle using a reverse-engineered HID protocol.

Current version:

- v0.0.3 Alpha

For more in depth  details, usage, limitations, measured battery data, etc.. check out:

[AsusH3BatteryMonitor README](docs/USAGE.md)

## Status

The battery reader is functional on Windows.

Battery percentages are approximate. Voltage readings have not been independently
verified with a multimeter, and charging detection is unconfirmed.

## v0.0.3 Alpha

The release executable is `publish/AsusH3BatteryMonitor.exe`. The console
updates changed rows in place and shows the last successful reading, its age,
and stale data after a failed query. Configurable automatic refresh is available: **I** cycles
5/15/30/60 seconds. **L** toggles optional CSV battery logging (OFF by default),
storing fresh successful readings in repository `logs/` during development.
Standalone copies use Local AppData, or `ASUSH3_LOG_DIRECTORY` when configured.
**R**, **A**, and **Q** retain their existing controls.
See [release notes](RELEASE_NOTES.md).

## Development build

From Windows PowerShell in the repository root:

```powershell
.\build-dev.ps1
.\dev\AsusH3BatteryMonitor_dev.exe --self-test
.\dev\AsusH3BatteryMonitor_dev.exe
```

The script selects a stable .NET 10 SDK (preferring
`C:\Users\M\.dotnet\dotnet.exe`), runs offline self-tests, publishes a
self-contained single-file Windows x64 EXE, then tests that EXE. A failed build
removes `dev/AsusH3BatteryMonitor_dev.exe` to avoid leaving a stale result. Generated
files under `dev/` and `tmp/` stay local. See [usage and build details](docs/USAGE.md).

## License

MIT License
