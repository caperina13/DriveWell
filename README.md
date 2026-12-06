# DriveWell

DriveWell is a Windows desktop health dashboard for internal and USB-connected storage devices and laptop batteries. It targets Windows 10 and Windows 11 and is built with .NET 8 WPF.

## Run from source

Install the .NET 8 SDK on a Windows 10/11 PC, then from this folder run:

```powershell
dotnet run --project .\DriveWell.csproj
```

To publish a self-contained x64 build (the recipient does not need to install the .NET runtime):

```powershell
dotnet publish .\DriveWell.csproj -c Release -r win-x64 --self-contained true
```

The app is in `bin\Release\net8.0-windows\win-x64\publish\DriveWell.exe` after publishing.

The self-contained x64 build created for this delivery is packaged as `../DriveWell-win-x64.zip`. Extract the ZIP, then run `DriveWell.exe` from the extracted folder; keep the accompanying files and `Hardware` folder together with it.

## What it reads

- Physical drives reported by Windows Storage (`Get-PhysicalDisk`) and a `Win32_DiskDrive` fallback, de-duplicated by serial number.
- Bundled smartmontools 7.5 `smartctl` for ATA/SATA, SCSI/SAS, NVMe, and USB SMART readers/bridges that support pass-through. SSD remaining-life percentage uses the drive's endurance value or an explicit lifetime SMART attribute (including ID 209); temperature, power-on hours, and SMART pass/fail are shown where available.
- Battery design/full-charge capacity and current charge. Each scan runs `powercfg /batteryreport`, parses its design/full-charge capacity and cycle count, and prioritizes those fresh report values for the health percentage. The latest report is saved to `Documents\DriveWell\battery-report.html` and can be opened from the Battery Health section.

The application only reads telemetry; it does not benchmark, write to, repair, or modify a drive. It requests Administrator approval at startup so Windows can open USB storage devices and query reliability counters. USB SMART pass-through still depends on the enclosure/reader bridge and driver. Most HDDs do not report a standardized lifespan percentage, so DriveWell shows their SMART pass/fail status instead of inventing one. If health data is unavailable, that is not automatically a fault.

Drive health fields come from [smartmontools 7.5](https://github.com/smartmontools/smartmontools/releases/tag/RELEASE_7_5); USB pass-through availability varies by bridge. SMART ID 209 is treated as remaining drive life, matching [Hard Disk Sentinel's documentation](https://kb.hdsentinel.com/help/en/57_desc.html). Its GPL-2.0-only license, license text, and corresponding upstream source are bundled in `ThirdParty\smartmontools-7.5`. Battery health is estimated as full-charge capacity divided by design capacity from the latest Windows battery report.

The interface provides separate SSD, HDD, and battery health pages, full device-detail cards, animated live indicators, and automatic refresh every 60 seconds while a health page is open. It starts full-screen without window controls; use Alt+F4 to close. Driver help links to Windows Update optional drivers; it never silently installs a driver. Creator and publisher credit: Rick Caperiña.

GitHub publishing is opt-in: source changes are not uploaded automatically. After this folder is pushed to a GitHub repository, choose **Actions → Build and publish DriveWell release → Run workflow**, enter a version such as `v1.0.1`, and confirm. The workflow builds the app and creates the release only when manually run.
