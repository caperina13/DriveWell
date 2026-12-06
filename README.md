# DriveWell

![DriveWell app screenshot preview with sample device readings](docs/preview.png)

## Features

- **SSD health:** firmware SMART remaining-life percentage, temperature, power-on time, and status when the drive exposes them.
- **HDD health:** SMART status, temperature, and power-on time; DriveWell avoids inventing a standardized life percentage when the drive does not provide one.
- **Battery health:** capacity health calculated from Windows battery-report design and full-charge values, with charge level and cycle count when available.
- **External storage:** reads SMART data through compatible USB enclosures and readers; pass-through depends on the reader bridge.
- **Live monitoring:** separate SSD, HDD, and battery views with animated indicators and automatic refresh while a health page is open.
- **Device details:** model, capacity, connection type, health source, temperature, and power-on information where available.
- **Windows 10 and 11:** full-screen desktop app with driver help linking to Windows Update optional drivers.

## What powers it

- **C# / .NET 8 / WPF / XAML** for the Windows desktop application and interface.
- **Windows PowerShell, CIM, and Windows Storage** for device discovery and reliability information.
- **`powercfg /batteryreport`** to generate and parse the Windows battery report for battery capacity health.
- **smartmontools 7.5 `smartctl`** for ATA/SATA, NVMe, SCSI, and compatible USB SMART health data.

The screenshot uses sample device readings rather than data from a user's computer.
