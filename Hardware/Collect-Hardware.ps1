$ErrorActionPreference = 'SilentlyContinue'
$drives = [System.Collections.Generic.List[object]]::new()
$physical = @(Get-PhysicalDisk -ErrorAction SilentlyContinue)

foreach ($disk in $physical) {
    $counter = $null
    $available = $false
    try {
        $counter = Get-StorageReliabilityCounter -PhysicalDisk $disk -ErrorAction Stop
        $available = $null -ne $counter -and (
            $null -ne $counter.Temperature -or
            $null -ne $counter.PowerOnHours -or
            $null -ne $counter.Wear
        )
    } catch { }

    $sizeText = if ($disk.Size -gt 0) { '{0:0.##} GB' -f ($disk.Size / 1GB) } else { $null }
    $drives.Add([pscustomobject]@{
        Name = if ($disk.FriendlyName) { [string]$disk.FriendlyName } else { [string]$disk.Model }
        Model = [string]$disk.Model
        SerialNumber = if ($disk.SerialNumber) { ([string]$disk.SerialNumber).Trim() } else { $null }
        MediaType = [string]$disk.MediaType
        BusType = [string]$disk.BusType
        SizeText = $sizeText
        HealthStatus = [string]$disk.HealthStatus
        SmartAvailable = $false
        SmartHealthPassed = $null
        HealthPercent = $null
        HealthPercentSource = $null
        TemperatureCelsius = if ($counter -and $counter.Temperature) { [double]$counter.Temperature } else { $null }
        PowerOnHours = if ($counter -and $null -ne $counter.PowerOnHours) { [double]$counter.PowerOnHours } else { $null }
        Wear = if ($counter -and $null -ne $counter.Wear) { [double]$counter.Wear } else { $null }
        ReliabilityAvailable = $available
    })
}

# Win32_DiskDrive catches USB/UASP enclosures omitted by the Windows Storage provider.
foreach ($disk in @(Get-CimInstance -ClassName Win32_DiskDrive -ErrorAction SilentlyContinue)) {
    $alreadyFound = $false
    $serial = if ($disk.SerialNumber) { ([string]$disk.SerialNumber).Trim() } else { $null }
    if ($serial) {
        $alreadyFound = @($drives | Where-Object { $_.SerialNumber -and $_.SerialNumber -eq $serial }).Count -gt 0
    } else {
        $matchingModels = @($drives | Where-Object { $_.Model -and $_.Model -eq $disk.Model -and $_.SizeText -and [math]::Abs(($disk.Size / 1GB) - [double]($_.SizeText -replace '[^0-9.]')) -lt 0.1 })
        if ($matchingModels.Count -eq 1) { $alreadyFound = $true }
    }

    if (-not $alreadyFound) {
        $bus = if ($disk.InterfaceType -eq 'USB') { 'USB' } else { [string]$disk.InterfaceType }
        $sizeText = if ($disk.Size -gt 0) { '{0:0.##} GB' -f ($disk.Size / 1GB) } else { $null }
        $drives.Add([pscustomobject]@{
            Name = [string]$disk.Model; Model = [string]$disk.Model; SerialNumber = $serial
            MediaType = 'Unknown'; BusType = $bus; SizeText = $sizeText
            HealthStatus = $null; SmartAvailable = $false; SmartHealthPassed = $null
            HealthPercent = $null; TemperatureCelsius = $null; PowerOnHours = $null
            Wear = $null; ReliabilityAvailable = $false
        })
    }
}

# smartmontools provides device-native ATA/SATA, SCSI and NVMe SMART data.
$smartctl = if ([Environment]::Is64BitProcess) {
    Join-Path $PSScriptRoot '..\Tools\smartmontools\smartctl.exe'
} else {
    Join-Path $PSScriptRoot '..\Tools\smartmontools\x86\smartctl.exe'
}
$driveDb = Join-Path $PSScriptRoot '..\Tools\smartmontools\drivedb.h'
if (Test-Path -LiteralPath $smartctl) {
    $scanText = (& $smartctl --scan-open -j 2>$null | Out-String)
    try { $scan = $scanText | ConvertFrom-Json } catch { $scan = $null }
    foreach ($device in @($scan.devices)) {
        if (-not $device.name) { continue }
        $arguments = @('-j', '-H', '-A', '-i', '-B', $driveDb)
        if ($device.type) { $arguments += @('-d', [string]$device.type) }
        $arguments += [string]$device.name
        $smartText = (& $smartctl @arguments 2>$null | Out-String)
        try { $smart = $smartText | ConvertFrom-Json } catch { continue }
        if ($null -eq $smart) { continue }

        $smartSerial = if ($smart.serial_number) { ([string]$smart.serial_number).Trim() } else { $null }
        $smartModel = if ($smart.model_name) { [string]$smart.model_name } else { [string]$smart.device.model_name }
        $used = $null
        if ($null -ne $smart.endurance_used -and $null -ne $smart.endurance_used.current_percent) {
            $used = [double]$smart.endurance_used.current_percent
        } elseif ($null -ne $smart.nvme_smart_health_information_log -and $null -ne $smart.nvme_smart_health_information_log.percentage_used) {
            $used = [double]$smart.nvme_smart_health_information_log.percentage_used
        }
        $attributeHealth = $null
        $attributeHealthName = $null
        foreach ($attribute in @($smart.ata_smart_attributes.table)) {
            if ($null -eq $attribute.value -or -not $attribute.name) { continue }
            $attributeName = ([string]$attribute.name).ToLowerInvariant() -replace '[^a-z0-9]+', '_'
            $attributeValue = [double]$attribute.value
            if ($attributeValue -ge 0 -and $attributeValue -le 100 -and ($attribute.id -eq 209 -or $attributeName -match '(media_wearout_indicator|wear_leveling_count|ssd_life.*(left|remain)|percent.*life.*(left|remain)|life.*(left|remain)|remaining.*(life|lifetime)|endurance.*remain)')) {
                $attributeHealth = $attributeValue
                $attributeHealthName = if ($attribute.id -eq 209) { 'ID 209 Remaining Drive Life' } else { [string]$attribute.name }
                break
            }
            if ($null -eq $used -and $attributeValue -ge 0 -and $attributeValue -le 255 -and $attributeName -match '(percentage_used|percent_used|percent_life_used|lifetime_used|endurance_used)') {
                $used = $attributeValue
            }
        }
        $smartTemperature = if ($smart.temperature -and $null -ne $smart.temperature.current) { [double]$smart.temperature.current } elseif ($smart.nvme_smart_health_information_log -and $null -ne $smart.nvme_smart_health_information_log.temperature) { [double]$smart.nvme_smart_health_information_log.temperature } else { $null }
        $smartHours = if ($smart.power_on_time -and $null -ne $smart.power_on_time.hours) { [double]$smart.power_on_time.hours } elseif ($smart.nvme_smart_health_information_log -and $null -ne $smart.nvme_smart_health_information_log.power_on_hours) { [double]$smart.nvme_smart_health_information_log.power_on_hours } else { $null }
        $healthPassed = if ($null -ne $smart.smart_status -and $null -ne $smart.smart_status.passed) { [bool]$smart.smart_status.passed } else { $null }
        $hasSmartHealth = $null -ne $healthPassed -or $null -ne $used -or $null -ne $attributeHealth -or $null -ne $smartTemperature -or $null -ne $smartHours
        $matches = @()
        if ($smartSerial) { $matches = @($drives | Where-Object { $_.SerialNumber -and $_.SerialNumber -eq $smartSerial }) }
        if ($matches.Count -eq 0 -and $smartModel) {
            $modelKey = ($smartModel -replace '\s+(SCSI|ATA)\s+Disk Device$', '').Trim()
            $matches = @($drives | Where-Object {
                $candidate = ([string]$_.Model -replace '\s+(SCSI|ATA)\s+Disk Device$', '').Trim()
                $candidate -and ($candidate -eq $modelKey -or ([string]$_.Name -replace '\s+(SCSI|ATA)\s+Disk Device$', '').Trim() -eq $modelKey)
            })
        }

        $drive = if ($matches.Count -gt 0) { $matches[0] } else { $null }
        if ($null -eq $drive -and -not $smartModel -and -not $smartSerial -and -not $hasSmartHealth) { continue }
        if ($null -eq $drive) {
            $protocol = if ($smart.device.protocol) { [string]$smart.device.protocol } else { [string]$device.protocol }
            $drives.Add([pscustomobject]@{
                Name = if ($smartModel) { $smartModel } else { [string]$device.name }
                Model = $smartModel; SerialNumber = $smartSerial; MediaType = 'Unknown'
                BusType = $protocol; SizeText = $null; HealthStatus = $null
                SmartAvailable = $false; SmartHealthPassed = $null; HealthPercent = $null; HealthPercentSource = $null
                TemperatureCelsius = $null; PowerOnHours = $null; Wear = $null; ReliabilityAvailable = $false
            })
            $drive = $drives[$drives.Count - 1]
        }

        $drive.SmartAvailable = $hasSmartHealth
        $drive.ReliabilityAvailable = $drive.ReliabilityAvailable -or $hasSmartHealth
        if ($null -ne $healthPassed) { $drive.SmartHealthPassed = $healthPassed }
        if ($smartModel) { $drive.Model = $smartModel; $drive.Name = $smartModel }
        if ($smart.nvme_smart_health_information_log -or $null -ne $attributeHealth) { $drive.MediaType = 'SSD' }
        if ($null -eq $used -and $null -ne $drive.Wear) {
            $used = [double]$drive.Wear
        }
        if ($null -ne $attributeHealth) {
            # Keep explicit vendor life-remaining data; the generic counter may round sub-1% wear down to 0%.
            $drive.HealthPercent = $attributeHealth
            $drive.HealthPercentSource = "SMART: $attributeHealthName"
            $drive.Wear = 100 - $attributeHealth
        } elseif ($null -ne $used) {
            $drive.Wear = $used
            $drive.HealthPercent = [math]::Max(0, [math]::Min(100, 100 - $used))
            $drive.HealthPercentSource = 'SMART endurance used'
        } elseif ($null -ne $drive.Wear -and $drive.ReliabilityAvailable) {
            $drive.HealthPercent = [math]::Max(0, [math]::Min(100, 100 - [double]$drive.Wear))
            $drive.HealthPercentSource = 'Windows reliability counter'
        }
        if ($null -ne $smartTemperature) { $drive.TemperatureCelsius = $smartTemperature }
        if ($null -ne $smartHours) { $drive.PowerOnHours = $smartHours }
        if ($drive.SmartHealthPassed -eq $true) { $drive.HealthStatus = 'SMART passed' }
        elseif ($drive.SmartHealthPassed -eq $false) { $drive.HealthStatus = 'SMART failed' }
    }
}

$battery = $null
$batteryReportPath = $null
$static = @(Get-CimInstance -Namespace root\wmi -ClassName BatteryStaticData -ErrorAction SilentlyContinue | Select-Object -First 1)
$full = @(Get-CimInstance -Namespace root\wmi -ClassName BatteryFullChargedCapacity -ErrorAction SilentlyContinue | Select-Object -First 1)
$state = @(Get-CimInstance -Namespace root\wmi -ClassName BatteryStatus -ErrorAction SilentlyContinue | Select-Object -First 1)
$cycleInfo = @(Get-CimInstance -Namespace root\wmi -ClassName BatteryCycleCount -ErrorAction SilentlyContinue | Select-Object -First 1)
$legacy = Get-CimInstance -ClassName Win32_Battery -ErrorAction SilentlyContinue | Select-Object -First 1

if ($static.Count -gt 0 -or $legacy -or $full.Count -gt 0) {
    $design = if ($static.Count -gt 0 -and $static[0].DesignedCapacity -gt 0) { [double]$static[0].DesignedCapacity } elseif ($legacy -and $legacy.DesignCapacity -gt 0) { [double]$legacy.DesignCapacity } else { $null }
    $fullValue = if ($full.Count -gt 0 -and $full[0].FullChargedCapacity -gt 0) { [double]$full[0].FullChargedCapacity } elseif ($legacy -and $legacy.FullChargeCapacity -gt 0) { [double]$legacy.FullChargeCapacity } else { $null }
    $current = if ($state.Count -gt 0 -and $state[0].Capacity -ge 0) { [double]$state[0].Capacity } else { $null }
    $cycleCount = if ($cycleInfo.Count -gt 0 -and $cycleInfo[0].CycleCount -gt 0) { [int]$cycleInfo[0].CycleCount } else { $null }

    # Save the latest official Windows report for the user and use it when WMI omits battery capacity fields.
    try {
        $documents = [System.Environment]::GetFolderPath([System.Environment+SpecialFolder]::MyDocuments)
        if (-not $documents) { $documents = Join-Path $env:USERPROFILE 'Documents' }
        $reportDirectory = Join-Path $documents 'DriveWell'
        New-Item -ItemType Directory -Path $reportDirectory -Force | Out-Null
        $batteryReportPath = Join-Path $reportDirectory 'battery-report.html'
        $powercfg = Join-Path $env:SystemRoot 'System32\powercfg.exe'
        & $powercfg /batteryreport /output $batteryReportPath 2>$null | Out-Null
        if (Test-Path -LiteralPath $batteryReportPath) {
            $report = Get-Content -LiteralPath $batteryReportPath -Raw
            foreach ($entry in @(@('DESIGN CAPACITY', 'design'), @('FULL CHARGE CAPACITY', 'full'), @('CYCLE COUNT', 'cycles'))) {
                $pattern = '(?is)<span\s+class="label">\s*' + [regex]::Escape($entry[0]) + '\s*</span>\s*</td>\s*<td>\s*(?<value>[\d,]+)\s*(?:mWh)?'
                $found = [regex]::Match($report, $pattern)
                if ($found.Success) {
                    $number = [double]::Parse(($found.Groups['value'].Value -replace ',', ''), [System.Globalization.CultureInfo]::InvariantCulture)
                    # Prefer the freshly generated Windows report so the displayed health uses
                    # the same design/full-charge values Windows reports to the user.
                    if ($entry[1] -eq 'design') { $design = $number }
                    elseif ($entry[1] -eq 'full') { $fullValue = $number }
                    elseif ($entry[1] -eq 'cycles') { $cycleCount = [int]$number }
                }
            }
        } else { $batteryReportPath = $null }
    } catch { $batteryReportPath = $null }

    $health = if ($design -gt 0 -and $fullValue -gt 0) { [math]::Round(($fullValue / $design) * 100, 1) } else { $null }
    $charge = if ($legacy -and $null -ne $legacy.EstimatedChargeRemaining) { [double]$legacy.EstimatedChargeRemaining } elseif ($null -ne $current -and $fullValue -gt 0) { [math]::Round(($current / $fullValue) * 100, 0) } else { $null }
    $stateText = if ($legacy -and $legacy.BatteryStatus -eq 2) { 'Charging' } elseif ($legacy -and $legacy.BatteryStatus -eq 1) { 'On battery power' } elseif ($state.Count -gt 0 -and $state[0].PowerOnline) { 'Plugged in' } else { 'Battery detected by Windows' }
    $battery = [pscustomobject]@{
        Name = if ($static.Count -gt 0 -and $static[0].DeviceName) { [string]$static[0].DeviceName } elseif ($legacy) { [string]$legacy.Name } else { 'Laptop battery' }
        State = $stateText
        HealthPercent = $health
        DesignCapacityWh = if ($design -gt 0) { [math]::Round($design / 1000, 2) } else { $null }
        FullCapacityWh = if ($fullValue -gt 0) { [math]::Round($fullValue / 1000, 2) } else { $null }
        ChargePercent = $charge
        CycleCount = $cycleCount
        ReportPath = $batteryReportPath
    }
}

[pscustomobject]@{ Drives = @($drives.ToArray()); Battery = $battery; Error = $null } | ConvertTo-Json -Depth 8 -Compress
