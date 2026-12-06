# DriveWell

![DriveWell app icon](docs/drivewell.png)

![DriveWell app screenshot preview with sample device readings](docs/preview.png)

## Features

- **SSD health:** firmware SMART remaining-life percentage, temperature, power-on time, and status when the drive exposes them.
- **HDD health:** SMART status, temperature, and power-on time; DriveWell avoids inventing a standardized life percentage when the drive does not provide one.
- **Battery health:** capacity health calculated from Windows battery-report design and full-charge values, with charge level and cycle count when available.
- **External storage:** reads SMART data through compatible USB enclosures and readers; pass-through depends on the reader bridge.
- **Live monitoring:** separate SSD, HDD, and battery views with animated indicators and automatic refresh while a health page is open.
- **Device details:** model, serial, capacity, connection, health source, SMART status, temperature, power-on time, battery capacities, charge, cycles, and report path stay visible in the app.
- **Window controls:** in-app minimize, maximize/restore, and close controls in a resizable window.
- **Automatic updates:** checks the latest GitHub release on startup, downloads the matching Windows architecture, verifies GitHub's SHA-256 asset digest, and installs/restarts in-app.
- **Windows support:** Windows 10 and 11 on 32-bit (x86) and 64-bit (x64) Windows. Linux, macOS, and older Windows (including Windows 7) are not supported by this WPF/.NET 8 build.

## What powers it

- **C# / .NET 8 / WPF / XAML** for the Windows desktop application and interface.
- **Windows PowerShell, CIM, and Windows Storage** for device discovery and reliability information.
- **`powercfg /batteryreport`** to generate and parse the Windows battery report for battery capacity health.
- **smartmontools 7.5 `smartctl`** for ATA/SATA, NVMe, SCSI, and compatible USB SMART health data.
- **GitHub Releases API** for version checks and SHA-256-verified update downloads over HTTPS.

The screenshot uses sample device readings rather than data from a user's computer.
