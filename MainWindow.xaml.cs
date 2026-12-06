using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace DriveWell;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<DriveRow> _drives = [];
    private List<DriveRow> _allDrives = [];
    private string _page = "Overview";
    private string? _batteryReportPath;
    private readonly DispatcherTimer _liveTimer = new() { Interval = TimeSpan.FromSeconds(60) };
    private bool _isScanning;
    private bool _isCheckingForUpdates;
    private bool _isInstallingUpdate;

    public MainWindow()
    {
        InitializeComponent();
        DrivesList.ItemsSource = _drives;
        _liveTimer.Tick += LiveTimer_Tick;
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        StartPulse(StoragePulse);
        StartPulse(BatteryPulse);
        _ = CheckForUpdatesAsync(askToInstall: true, showUpToDateMessage: false);
        await ScanAsync();
        _liveTimer.Start();
    }

    private async void CheckForUpdatesButton_Click(object sender, RoutedEventArgs e)
        => await CheckForUpdatesAsync(askToInstall: true, showUpToDateMessage: true);

    private async Task CheckForUpdatesAsync(bool askToInstall, bool showUpToDateMessage)
    {
        if (_isCheckingForUpdates || _isInstallingUpdate) return;
        _isCheckingForUpdates = true;
        UpdateButton.IsEnabled = false;
        UpdateButton.Content = "Checking…";
        UpdateStatusLabel.Text = "Checking for updates…";
        try
        {
            var release = await DriveWellUpdater.GetNewerReleaseAsync();
            if (release is null)
            {
                UpdateProgressBar.Visibility = Visibility.Collapsed;
                UpdateStatusLabel.Text = $"Up to date · v{System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(2)}";
                if (showUpToDateMessage)
                    MessageBox.Show(this, "You already have the latest DriveWell version.", "No update available", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            UpdateStatusLabel.Text = $"Update available · {release.VersionText}";
            var answer = askToInstall
                ? MessageBox.Show(this,
                    $"DriveWell {release.VersionText} is available. Download and install it now? The app will close and reopen when the update is complete.",
                    "DriveWell update available", MessageBoxButton.YesNo, MessageBoxImage.Information)
                : MessageBoxResult.No;
            if (answer != MessageBoxResult.Yes) return;

            _isInstallingUpdate = true;
            UpdateButton.Content = "Downloading…";
            UpdateProgressBar.Visibility = Visibility.Visible;
            UpdateProgressBar.IsIndeterminate = true;
            UpdateStatusLabel.Text = $"Downloading DriveWell {release.VersionText}…";
            var progress = new Progress<UpdateDownloadProgress>(state =>
            {
                if (state.Stage != "Downloading")
                {
                    UpdateStatusLabel.Text = $"{state.Stage}…";
                    UpdateProgressBar.IsIndeterminate = true;
                    return;
                }
                if (state.TotalBytes is > 0)
                {
                    UpdateProgressBar.IsIndeterminate = false;
                    UpdateProgressBar.Value = Math.Clamp(state.DownloadedBytes * 100d / state.TotalBytes.Value, 0, 100);
                    UpdateStatusLabel.Text = $"Downloading update · {UpdateProgressBar.Value:0}%";
                }
                else UpdateStatusLabel.Text = "Downloading update…";
            });

            UpdateStatusLabel.Text = "Downloading update…";
            await DriveWellUpdater.DownloadVerifyAndLaunchInstallerAsync(release, progress);
            UpdateStatusLabel.Text = "Installing update · restarting…";
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            UpdateProgressBar.Visibility = Visibility.Collapsed;
            UpdateStatusLabel.Text = "Update failed · try again";
            Debug.WriteLine($"DriveWell update check failed: {ex}");
            MessageBox.Show(this, $"DriveWell could not complete the update. Your current installation was left in place.\n\n{ex.Message}", "Update failed", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _isCheckingForUpdates = false;
            if (!_isInstallingUpdate)
            {
                UpdateButton.IsEnabled = true;
                UpdateButton.Content = "Check for updates";
            }
        }
    }

    private void MinimizeWindow_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void ToggleMaximize_Click(object sender, RoutedEventArgs e) => ToggleMaximize();
    private void CloseWindow_Click(object sender, RoutedEventArgs e) => Close();
    private void ToggleMaximize() => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void Window_StateChanged(object? sender, EventArgs e)
    {
        var isMaximized = WindowState == WindowState.Maximized;
        MaximizeGlyph.Visibility = isMaximized ? Visibility.Collapsed : Visibility.Visible;
        RestoreGlyph.Visibility = isMaximized ? Visibility.Visible : Visibility.Collapsed;
        MaximizeButton.ToolTip = isMaximized ? "Restore" : "Maximize";
    }
    private async void ScanButton_Click(object sender, RoutedEventArgs e) => await ScanAsync();
    private async void LiveTimer_Tick(object? sender, EventArgs e)
    {
        if (_page is "SSD" or "HDD" or "Battery") await ScanAsync();
    }
    private void OverviewNav_Click(object sender, RoutedEventArgs e) => ShowPage("Overview", OverviewNavButton);
    private void SsdNav_Click(object sender, RoutedEventArgs e) => ShowPage("SSD", SsdNavButton);
    private void HddNav_Click(object sender, RoutedEventArgs e) => ShowPage("HDD", HddNavButton);
    private void BatteryNav_Click(object sender, RoutedEventArgs e) => ShowPage("Battery", BatteryNavButton);
    private void ShowPage(string page, Button active, bool refreshing = false)
    {
        _page = page; SetActiveNav(active);
        PageTitleLabel.Text = page == "Overview" ? "Overview" : page == "Battery" ? "Battery health" : $"{page} health";
        StorageTitleLabel.Text = page is "SSD" or "HDD" ? $"{page} health" : "Storage health";
        OverviewSection.Visibility = page == "Overview" ? Visibility.Visible : Visibility.Collapsed;
        StorageSection.Visibility = page == "Battery" ? Visibility.Collapsed : Visibility.Visible;
        BatterySection.Visibility = page == "Battery" ? Visibility.Visible : Visibility.Collapsed;
        StorageInfoNote.Visibility = page == "Battery" ? Visibility.Collapsed : Visibility.Visible;
        BatteryInfoNote.Visibility = page == "Battery" ? Visibility.Visible : Visibility.Collapsed;
        var filtered = page switch
        {
            "SSD" => _allDrives.Where(d => d.Data.MediaType?.Contains("SSD", StringComparison.OrdinalIgnoreCase) == true || d.Data.MediaType?.Contains("NVMe", StringComparison.OrdinalIgnoreCase) == true),
            "HDD" => _allDrives.Where(d => d.Data.MediaType?.Contains("HDD", StringComparison.OrdinalIgnoreCase) == true || d.Data.MediaType?.Contains("Hard", StringComparison.OrdinalIgnoreCase) == true),
            _ => _allDrives
        };
        _drives.Clear(); foreach (var drive in filtered) _drives.Add(drive);
        if (page == "Battery") EmptyDrivesPanel.Visibility = Visibility.Collapsed;
        else if (page != "Overview") { EmptyDrivesPanel.Visibility = _drives.Count == 0 ? Visibility.Visible : Visibility.Collapsed; EmptyDrivesTitle.Text = $"No {page} devices found"; EmptyDrivesHint.Text = "Check the device connection or run Scan again."; }
        if (!refreshing)
        {
            MainScrollViewer.ScrollToVerticalOffset(0);
            MainScrollViewer.BeginAnimation(OpacityProperty, new DoubleAnimation(0.5, 1, TimeSpan.FromMilliseconds(280)));
        }
    }
    private static void StartPulse(System.Windows.Shapes.Ellipse pulse)
    {
        pulse.BeginAnimation(OpacityProperty, new DoubleAnimation(0.35, 1, TimeSpan.FromSeconds(1))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever
        });
    }
    private void DriverHelp_Click(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show(this, "Storage drivers are normally supplied by Windows Update or your PC manufacturer. USB readers may not expose SMART even with a driver. Open Windows Update optional drivers?", "Driver help", MessageBoxButton.YesNo, MessageBoxImage.Information);
        if (answer == MessageBoxResult.Yes) Process.Start(new ProcessStartInfo("ms-settings:windowsupdate-optionalupdates") { UseShellExecute = true });
    }
    private void OpenBatteryReport_Click(object sender, RoutedEventArgs e)
    {
        if (_batteryReportPath is null || !File.Exists(_batteryReportPath)) return;
        try { Process.Start(new ProcessStartInfo(_batteryReportPath) { UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show(this, $"Could not open the battery report.\n\n{ex.Message}", "DriveWell", MessageBoxButton.OK, MessageBoxImage.Information); }
    }

    private void SetActiveNav(Button active)
    {
        foreach (var button in new[] { OverviewNavButton, SsdNavButton, HddNavButton, BatteryNavButton })
        {
            var selected = button == active;
            button.Background = selected ? new SolidColorBrush(Color.FromRgb(32, 47, 72)) : Brushes.Transparent;
            button.Foreground = selected ? Brushes.White : new SolidColorBrush(Color.FromRgb(185, 195, 209));
        }
    }

    private void ScrollToSection(FrameworkElement section)
    {
        var position = section.TransformToAncestor(MainScrollViewer).Transform(new Point(0, 0));
        MainScrollViewer.ScrollToVerticalOffset(MainScrollViewer.VerticalOffset + position.Y - 16);
    }

    private async Task ScanAsync()
    {
        if (_isScanning) return;
        _isScanning = true;
        ScanButton.IsEnabled = false;
        ScanButton.Content = "Scanningâ€¦";
        SystemLabel.Text = "  Reading SMART and battery telemetry";
        EmptyDrivesPanel.Visibility = Visibility.Visible;
        EmptyDrivesTitle.Text = "Scanning connected devicesâ€¦";
        EmptyDrivesHint.Text = "This usually takes a few seconds.";

        try
        {
            var payload = await Task.Run(ReadHardware);
            _drives.Clear();
            _allDrives = (payload.Drives ?? []).Select(DriveRow.From).ToList();
            foreach (var disk in _allDrives) _drives.Add(disk);
            EmptyDrivesPanel.Visibility = _drives.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            EmptyDrivesTitle.Text = _drives.Count == 0 ? "No storage devices found" : "Ready when you are";
            EmptyDrivesHint.Text = _drives.Count == 0 ? "Windows didnâ€™t return any physical drives." : "Run a scan to discover storage devices and health data.";

            var limited = _allDrives.Count(d => d.IsLimited);
            DriveCountLabel.Text = _allDrives.Count.ToString();
            AttentionLabel.Text = limited.ToString();
            StorageMetaLabel.Text = _allDrives.Count == 0 ? "No devices returned" : $"{_allDrives.Count} device{(_allDrives.Count == 1 ? "" : "s")} found";
            UpdateBattery(payload.Battery);
            if (_page == "Overview") ShowPage("Overview", OverviewNavButton, refreshing: true);
            if (_page != "Overview") ShowPage(_page, _page == "SSD" ? SsdNavButton : _page == "HDD" ? HddNavButton : BatteryNavButton, refreshing: true);
            var refreshed = DateTime.Now.ToString("h:mm:ss tt");
            if (_page is "SSD" or "HDD") StorageMetaLabel.Text = $"{_page} · Live · Updated {refreshed}";
            if (_page == "Battery") BatteryLiveLabel.Text = $"Live · Updated {refreshed}";

            var time = DateTime.Now;
            LastScanLabel.Text = time.ToString("MMM d, h:mm tt");
            SystemLabel.Text = "  Scan complete";
            FooterStatus.Text = payload.Error is null
                ? "DriveWell reads SMART and Windows battery data only. It does not write to or repair your drives."
                : $"Some Windows device information could not be read: {payload.Error}";
        }
        catch (Exception ex)
        {
            EmptyDrivesPanel.Visibility = Visibility.Visible;
            EmptyDrivesTitle.Text = "Couldnâ€™t read device information";
            EmptyDrivesHint.Text = ex.Message;
            SystemLabel.Text = "  Scan unavailable";
            FooterStatus.Text = "Close and reopen DriveWell, then try scanning again.";
        }
        finally
        {
            _isScanning = false;
            ScanButton.IsEnabled = true;
            ScanButton.Content = "âŸ³   Scan again";
        }
    }

    private static HardwarePayload ReadHardware()
    {
        var script = Path.Combine(AppContext.BaseDirectory, "Hardware", "Collect-Hardware.ps1");
        if (!File.Exists(script)) throw new FileNotFoundException("The hardware reader script is missing from the app folder.", script);
        var start = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe"),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = AppContext.BaseDirectory
        };
        start.ArgumentList.Add("-NoLogo");
        start.ArgumentList.Add("-NoProfile");
        start.ArgumentList.Add("-NonInteractive");
        start.ArgumentList.Add("-ExecutionPolicy");
        start.ArgumentList.Add("Bypass");
        start.ArgumentList.Add("-File");
        start.ArgumentList.Add(script);

        using var process = Process.Start(start) ?? throw new InvalidOperationException("Windows PowerShell could not be started.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(45_000))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("Windows took too long to return device information. Try scanning again.");
        }
        Task.WaitAll(stdout, stderr);
        if (process.ExitCode != 0) throw new InvalidOperationException(string.IsNullOrWhiteSpace(stderr.Result) ? "The hardware reader exited unexpectedly." : stderr.Result.Trim());
        return JsonSerializer.Deserialize<HardwarePayload>(stdout.Result, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidOperationException("Windows returned an empty hardware report.");
    }

    private void UpdateBattery(BatteryData? battery)
    {
        if (battery is null)
        {
            _batteryReportPath = null;
            BatteryReportButton.IsEnabled = false;
            BatteryNameLabel.Text = "No battery reported by Windows";
            BatteryStateLabel.Text = "Battery data is commonly unavailable on desktops.";
            BatteryHealthLabel.Text = "Unavailable";
            BatteryCapacityLabel.Text = "Unavailable";
            BatteryChargeLabel.Text = "Unavailable";
            BatteryCyclesLabel.Text = "Unavailable";
            BatteryReportPathLabel.Text = "Battery report: unavailable";
            return;
        }

        _batteryReportPath = string.IsNullOrWhiteSpace(battery.ReportPath) ? null : battery.ReportPath;
        BatteryReportButton.IsEnabled = _batteryReportPath is not null && File.Exists(_batteryReportPath);
        BatteryNameLabel.Text = string.IsNullOrWhiteSpace(battery.Name) ? "Laptop battery" : battery.Name;
        BatteryStateLabel.Text = string.IsNullOrWhiteSpace(battery.State) ? "Battery detected by Windows." : battery.State;
        if (battery.HealthPercent is >= 0)
        {
            BatteryHealthLabel.Text = $"{battery.HealthPercent:0.0}% of design";
        }
        else
        {
            BatteryHealthLabel.Text = "Capacity unavailable";
        }
        BatteryCapacityLabel.Text = battery.FullCapacityWh is not null && battery.DesignCapacityWh is not null
            ? $"{battery.FullCapacityWh:0.0} / {battery.DesignCapacityWh:0.0} Wh"
            : "Unavailable";
        BatteryChargeLabel.Text = battery.ChargePercent is >= 0 and <= 100 ? $"{battery.ChargePercent:0}%" : "Unavailable";
        BatteryCyclesLabel.Text = battery.CycleCount is >= 0 ? battery.CycleCount.Value.ToString("N0") : "Unavailable";
        BatteryReportPathLabel.Text = string.IsNullOrWhiteSpace(battery.ReportPath)
            ? "Windows battery report: unavailable"
            : $"Windows battery report: {battery.ReportPath}";
    }
}

public sealed class HardwarePayload
{
    public List<DriveData>? Drives { get; set; }
    public BatteryData? Battery { get; set; }
    public string? Error { get; set; }
}

public sealed class DriveData
{
    public string? Name { get; set; }
    public string? Model { get; set; }
    public string? SerialNumber { get; set; }
    public string? MediaType { get; set; }
    public string? BusType { get; set; }
    public string? SizeText { get; set; }
    public string? HealthStatus { get; set; }
    public bool SmartAvailable { get; set; }
    public bool? SmartHealthPassed { get; set; }
    public double? HealthPercent { get; set; }
    public string? HealthPercentSource { get; set; }
    public double? TemperatureCelsius { get; set; }
    public double? PowerOnHours { get; set; }
    public double? Wear { get; set; }
    public bool? ReliabilityAvailable { get; set; }
}

public sealed class BatteryData
{
    public string? Name { get; set; }
    public string? State { get; set; }
    public double? HealthPercent { get; set; }
    public double? DesignCapacityWh { get; set; }
    public double? FullCapacityWh { get; set; }
    public double? ChargePercent { get; set; }
    public int? CycleCount { get; set; }
    public string? ReportPath { get; set; }
}

public sealed class DriveRow
{
    public string Name { get; init; } = "Disk";
    public string Details { get; init; } = "";
    public string Health { get; init; } = "Unavailable";
    public string HealthDetail { get; init; } = "";
    public double? HealthPercent { get; init; }
    public Visibility HealthBarVisibility => HealthPercent is >= 0 and <= 100 ? Visibility.Visible : Visibility.Collapsed;
    public Brush HealthColor { get; init; } = new SolidColorBrush(Color.FromRgb(128, 139, 154));
    public string TemperatureText { get; init; } = "Unavailable";
    public string PowerOnText { get; init; } = "Unavailable";
    public string FullDetails { get; init; } = "";
    public bool IsLimited { get; init; }
    public DriveData Data { get; init; } = new();

    public static DriveRow From(DriveData drive)
    {
        var bridge = string.Equals(drive.BusType, "USB", StringComparison.OrdinalIgnoreCase);
        var status = drive.HealthStatus?.Trim();
        var healthPercent = drive.HealthPercent;
        if (healthPercent is null && drive.Wear is >= 0 and <= 100 && drive.ReliabilityAvailable == true)
            healthPercent = Math.Clamp(100 - drive.Wear.Value, 0, 100);

        string health;
        string healthDetail;
        Color color;
        bool limited;
        if (drive.SmartHealthPassed == false || status?.Equals("Unhealthy", StringComparison.OrdinalIgnoreCase) == true)
        {
            health = "SMART warning";
            healthDetail = "Back up important data";
            color = Color.FromRgb(210, 85, 67);
            limited = true;
        }
        else if (healthPercent is >= 0 and <= 100)
        {
            health = $"{healthPercent:0}%";
            healthDetail = drive.HealthPercentSource?.Contains("ID 209", StringComparison.OrdinalIgnoreCase) == true
                ? "remaining life (SMART ID 209)"
                : drive.HealthPercentSource?.Contains("SMART", StringComparison.OrdinalIgnoreCase) == true
                    ? "estimated endurance remaining"
                    : "estimated life remaining";
            color = healthPercent < 30 ? Color.FromRgb(210, 85, 67) : healthPercent < 70 ? Color.FromRgb(214, 139, 48) : Color.FromRgb(42, 163, 116);
            limited = healthPercent < 30;
        }
        else if (drive.SmartHealthPassed == true)
        {
            health = "SMART passed";
            healthDetail = "No standard life % for this drive";
            color = Color.FromRgb(42, 163, 116);
            limited = false;
        }
        else if (drive.SmartAvailable)
        {
            health = "SMART data found";
            healthDetail = "Drive did not report a life %";
            color = Color.FromRgb(214, 139, 48);
            limited = true;
        }
        else if (status?.Equals("Warning", StringComparison.OrdinalIgnoreCase) == true)
        {
            health = "Windows warning";
            healthDetail = "SMART data unavailable";
            color = Color.FromRgb(214, 139, 48);
            limited = true;
        }
        else if (status?.Equals("Healthy", StringComparison.OrdinalIgnoreCase) == true)
        {
            health = "Windows OK";
            healthDetail = "Detailed SMART data unavailable";
            color = Color.FromRgb(42, 163, 116);
            limited = true;
        }
        else
        {
            health = "Unavailable";
            healthDetail = bridge ? "USB bridge did not pass through SMART" : "Drive did not expose health data";
            color = Color.FromRgb(128, 139, 154);
            limited = true;
        }

        var title = string.IsNullOrWhiteSpace(drive.Name) ? drive.Model ?? "Storage device" : drive.Name;
        var details = string.Join("  Â·  ", new[] { drive.MediaType, drive.BusType, drive.SizeText, drive.Model }
            .Where(value => !string.IsNullOrWhiteSpace(value)).Distinct());
        return new DriveRow
        {
            Name = title!, Details = details, Health = health, HealthDetail = healthDetail, Data = drive,
            FullDetails = $"Model: {drive.Model ?? "Unavailable"}   •   Serial: {drive.SerialNumber ?? "Unavailable"}   •   Media: {drive.MediaType ?? "Unknown"}   •   Bus: {drive.BusType ?? "Unknown"}   •   Capacity: {drive.SizeText ?? "Unavailable"}   •   SMART: {(drive.SmartHealthPassed.HasValue ? (drive.SmartHealthPassed.Value ? "Passed" : "Warning") : drive.SmartAvailable ? "Data available" : "Unavailable")}   •   Health source: {drive.HealthPercentSource ?? "No life percentage reported"}   •   Reliability counters: {(drive.ReliabilityAvailable == true ? "Available" : "Unavailable")}",
            HealthPercent = healthPercent,
            HealthColor = new SolidColorBrush(color), IsLimited = limited,
            TemperatureText = drive.TemperatureCelsius is > 0 and < 150 ? $"{drive.TemperatureCelsius:0} \u00B0C" : "Unavailable",
            PowerOnText = drive.PowerOnHours is >= 0 ? FormatHours(drive.PowerOnHours.Value) : "Unavailable"
        };
    }

    private static string FormatHours(double hours) => hours >= 24
        ? $"{hours / 24:0} days"
        : $"{hours:0} hrs";
}



