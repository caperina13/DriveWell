using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DriveWell;

public sealed record UpdateDownloadProgress(long DownloadedBytes, long? TotalBytes, string Stage = "Downloading");

public sealed class DriveWellRelease
{
    public required Version Version { get; init; }
    public required string VersionText { get; init; }
    public required Uri PackageUri { get; init; }
    public required string Sha256 { get; init; }
}

public static class DriveWellUpdater
{
    private const string LatestReleaseApi = "https://api.github.com/repos/caperina13/DriveWell/releases/latest";
    private static readonly HttpClient Client = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(20) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("DriveWell", "3.0"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    public static async Task<DriveWellRelease?> GetNewerReleaseAsync()
    {
        using var requestTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var response = await Client.GetAsync(LatestReleaseApi, requestTimeout.Token);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(requestTimeout.Token);
        var release = await JsonSerializer.DeserializeAsync<GitHubRelease>(stream, cancellationToken: requestTimeout.Token)
            ?? throw new InvalidDataException("GitHub returned an empty release response.");

        var versionText = release.TagName?.Trim().TrimStart('v', 'V');
        if (!Version.TryParse(versionText, out var latestVersion)) return null;
        var architecture = RuntimeInformation.ProcessArchitecture == Architecture.X86 ? "x86" : "x64";
        var packageName = $"DriveWell-win-{architecture}.zip";
        var asset = release.Assets?.FirstOrDefault(candidate => candidate.Name == packageName);
        if (asset?.BrowserDownloadUrl is null || !Uri.TryCreate(asset.BrowserDownloadUrl, UriKind.Absolute, out var packageUri)
            || packageUri.Scheme != Uri.UriSchemeHttps)
            throw new InvalidDataException($"The latest release does not include the expected {architecture} update package.");

        var digest = asset.Digest;
        const string shaPrefix = "sha256:";
        if (digest is null || !digest.StartsWith(shaPrefix, StringComparison.OrdinalIgnoreCase) || digest.Length != shaPrefix.Length + 64)
            throw new InvalidDataException("GitHub did not provide a valid SHA-256 digest for the update package.");
        var packageHash = digest[shaPrefix.Length..];

        var currentVersion = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(2, 0);
        if (latestVersion < currentVersion) return null;
        if (latestVersion == currentVersion && IsReleaseAlreadyInstalled(release.TagName!, packageHash)) return null;

        return new DriveWellRelease
        {
            Version = latestVersion,
            VersionText = release.TagName!,
            PackageUri = packageUri,
            Sha256 = packageHash
        };
    }

    private static bool IsReleaseAlreadyInstalled(string version, string sha256)
    {
        try
        {
            var markerPath = GetInstalledReleaseMarkerPath();
            if (!File.Exists(markerPath)) return false;
            var marker = JsonSerializer.Deserialize<InstalledRelease>(File.ReadAllText(markerPath));
            return marker is not null
                && string.Equals(marker.Version, version, StringComparison.OrdinalIgnoreCase)
                && string.Equals(marker.Sha256, sha256, StringComparison.OrdinalIgnoreCase);
        }
        catch (IOException) { return false; }
        catch (JsonException) { return false; }
    }

    private static string GetInstalledReleaseMarkerPath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DriveWell", "installed-release.json");

    public static async Task DownloadVerifyAndLaunchInstallerAsync(DriveWellRelease release, IProgress<UpdateDownloadProgress> progress)
    {
        var updateRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DriveWell", "Updates");
        var stageDirectory = Path.Combine(updateRoot, $"{release.VersionText}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(stageDirectory);
        var packagePath = Path.Combine(stageDirectory, "DriveWell-update.zip");

        try
        {
            using var requestTimeout = new CancellationTokenSource(TimeSpan.FromMinutes(20));
            using var response = await Client.GetAsync(release.PackageUri, HttpCompletionOption.ResponseHeadersRead, requestTimeout.Token);
            response.EnsureSuccessStatusCode();
            var totalBytes = response.Content.Headers.ContentLength;
            await using (var input = await response.Content.ReadAsStreamAsync(requestTimeout.Token))
            await using (var output = new FileStream(packagePath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buffer = new byte[81920];
                long downloaded = 0;
                int read;
                while ((read = await input.ReadAsync(buffer, requestTimeout.Token)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read), requestTimeout.Token);
                    downloaded += read;
                    progress.Report(new UpdateDownloadProgress(downloaded, totalBytes));
                }
            }

            progress.Report(new UpdateDownloadProgress(0, null, "Verifying update"));
            await using (var package = File.OpenRead(packagePath))
            {
                var actualHash = Convert.ToHexString(await SHA256.HashDataAsync(package));
                if (!CryptographicOperations.FixedTimeEquals(Convert.FromHexString(actualHash), Convert.FromHexString(release.Sha256)))
                    throw new InvalidDataException("The downloaded update did not match GitHub's SHA-256 digest.");
            }

            progress.Report(new UpdateDownloadProgress(0, null, "Installing update"));
            var installDirectory = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var installerScript = Path.Combine(stageDirectory, "apply-update.ps1");
            await File.WriteAllTextAsync(installerScript, InstallerScript);
            var powershell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");
            var start = new ProcessStartInfo(powershell)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = stageDirectory
            };
            foreach (var argument in new[]
                     {
                         "-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", installerScript,
                         "-ProcessId", Environment.ProcessId.ToString(), "-InstallDirectory", installDirectory,
                         "-PackagePath", packagePath, "-StageDirectory", stageDirectory,
                         "-InstalledReleaseMarker", GetInstalledReleaseMarkerPath(),
                         "-ReleaseVersion", release.VersionText, "-ReleaseSha256", release.Sha256
                     }) start.ArgumentList.Add(argument);

            if (Process.Start(start) is null) throw new InvalidOperationException("The update installer could not be started.");
        }
        catch
        {
            try { Directory.Delete(stageDirectory, recursive: true); } catch { }
            throw;
        }
    }

    private const string InstallerScript = """
        param([int]$ProcessId, [string]$InstallDirectory, [string]$PackagePath, [string]$StageDirectory,
              [string]$InstalledReleaseMarker, [string]$ReleaseVersion, [string]$ReleaseSha256)
        $ErrorActionPreference = 'Stop'
        while (Get-Process -Id $ProcessId -ErrorAction SilentlyContinue) { Start-Sleep -Milliseconds 500 }
        $payload = Join-Path $StageDirectory 'payload'
        Expand-Archive -LiteralPath $PackagePath -DestinationPath $payload -Force
        Get-ChildItem -LiteralPath $payload -Force | ForEach-Object {
            Copy-Item -LiteralPath $_.FullName -Destination $InstallDirectory -Recurse -Force
        }
        $app = Join-Path $InstallDirectory 'DriveWell.exe'
        if (-not (Test-Path -LiteralPath $app)) { throw 'DriveWell.exe was not found after update.' }
        $markerDirectory = Split-Path -Parent $InstalledReleaseMarker
        New-Item -ItemType Directory -Path $markerDirectory -Force | Out-Null
        @{ Version = $ReleaseVersion; Sha256 = $ReleaseSha256 } | ConvertTo-Json -Compress | Set-Content -LiteralPath $InstalledReleaseMarker -Encoding UTF8
        Start-Process -FilePath $app -WorkingDirectory $InstallDirectory
        Start-Sleep -Seconds 3
        Remove-Item -LiteralPath $StageDirectory -Recurse -Force -ErrorAction SilentlyContinue
        """;

    private sealed class GitHubRelease
    {
        [JsonPropertyName("tag_name")] public string? TagName { get; set; }
        [JsonPropertyName("assets")] public List<GitHubAsset>? Assets { get; set; }
    }

    private sealed class InstalledRelease
    {
        [JsonPropertyName("Version")] public string? Version { get; set; }
        [JsonPropertyName("Sha256")] public string? Sha256 { get; set; }
    }

    private sealed class GitHubAsset
    {
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("browser_download_url")] public string? BrowserDownloadUrl { get; set; }
        [JsonPropertyName("digest")] public string? Digest { get; set; }
    }
}
