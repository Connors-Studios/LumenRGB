using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Linq;

namespace LumenRGB.UI.Avalonia.Desktop
{
    public static class UpdateChecker
    {
        private static readonly HttpClient _http = new();

        // Optional callback used to report status text to the UI (e.g. the splash screen).
        // The caller is responsible for marshalling to the UI thread.
        public static Action<string>? StatusReporter { get; set; }

        private static void Report(string text) => StatusReporter?.Invoke(text);

        // Report "Up to date" and pause briefly so the message is visible before the app continues.
        private static async Task ReportUpToDateAsync()
        {
            Report("Up to date");
            await Task.Delay(750);
        }

        static UpdateChecker()
        {
            // Add a User-Agent header to avoid being blocked by some servers (e.g., GitHub)
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("LumenRGB-Updater/1.1");
        }

        // URL to the update manifest JSON file
        private const string ManifestUrl = "https://github.com/Connors-Studios/LumenRGB/releases/latest/download/update.json";

        // Check for updates asynchronously
        public static async Task CheckForUpdatesAsync()
        {
            try
            {
                // Fetch the update manifest
                Report("Checking for updates…");
                var json = await _http.GetStringAsync(ManifestUrl);

                // Deserialize the manifest
                var manifest = JsonSerializer.Deserialize<UpdateManifest>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

                // If manifest is null, exit
                if (manifest == null)
                    return;

                // Compare versions to see if an update is needed
                Report("Checking version…");
                if (!IsNewer(manifest.Version))
                {
                    await ReportUpToDateAsync();
                    return;
                }

                // Select the correct file for the current platform
                var file = SelectFileForPlatform(manifest);
                if (file == null)
                {
                    await ReportUpToDateAsync();
                    return;
                }

                // Perform the update based on the platform
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                    await UpdateWindowsAsync(file.Url);
                else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                    await UpdateLinuxAsync(file.Url);
            }
            catch
            {
                // Silent fail
            }
        }

        // Compare versions to determine if the remote version is newer.
        // Compares the numeric parts (major.minor.patch.build), then — for the same
        // numeric version — the channel: alpha < beta < release (no suffix).
        // e.g. 0.1.5-alpha < 0.1.5-beta < 0.1.5, and 0.1.10 > 0.1.9.
        private static bool IsNewer(string remote)
        {
            try
            {
                // Local version from the InformationalVersion (keeps the -alpha/-beta suffix),
                // falling back to the numeric AssemblyVersion.
                var local = typeof(UpdateChecker).Assembly
                    .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                    ?? typeof(UpdateChecker).Assembly.GetName().Version?.ToString()
                    ?? "0.0.0";

                return CompareVersions(remote, local) > 0;
            }
            catch
            {
                // In case of error, assume not newer
                return false;
            }
        }

        // Returns > 0 if a is newer than b, < 0 if older, 0 if equal.
        private static int CompareVersions(string a, string b)
        {
            var (aNum, aPre) = SplitVersion(a);
            var (bNum, bPre) = SplitVersion(b);

            // 1) Numeric parts (major.minor.patch.build)
            for (int i = 0; i < 4; i++)
            {
                if (aNum[i] != bNum[i])
                    return aNum[i] > bNum[i] ? 1 : -1;
            }

            // 2) Same numeric version → compare the channel (alpha < beta < release)
            int ca = ChannelRank(aPre);
            int cb = ChannelRank(bPre);
            return ca == cb ? 0 : (ca > cb ? 1 : -1);
        }

        // Split "v0.1.5-beta+build" into ([0,1,5,0], "beta").
        private static (int[] num, string pre) SplitVersion(string v)
        {
            v = (v ?? string.Empty).Trim().TrimStart('v');
            string pre = string.Empty;
            int dash = v.IndexOf('-');
            if (dash >= 0)
            {
                pre = v.Substring(dash + 1);
                v = v.Substring(0, dash);
            }
            int plus = v.IndexOf('+');
            if (plus >= 0) v = v.Substring(0, plus);

            var parts = v.Split('.');
            var num = new int[4];
            for (int i = 0; i < parts.Length && i < 4; i++)
                int.TryParse(parts[i], out num[i]);
            return (num, pre);
        }

        // Channel rank (higher = newer): alpha < beta < release (empty).
        private static int ChannelRank(string pre)
        {
            if (string.IsNullOrEmpty(pre)) return 2; // release (stable)
            pre = pre.ToLowerInvariant();
            if (pre.StartsWith("alpha")) return 0;
            if (pre.StartsWith("beta")) return 1;
            return 1; // any other pre-release → treat as beta
        }

        // Select the correct update file for the current platform
        private static UpdateFile? SelectFileForPlatform(UpdateManifest manifest)
        {
            // Windows: installer-exe
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                return manifest.Files.FirstOrDefault(f => f.Type == "installer-exe");

            // Linux: appimage
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                return manifest.Files.FirstOrDefault(f => f.Type == "appimage");

            // Unsupported platform
            return null;
        }

        // Update process for Windows
        private static async Task UpdateWindowsAsync(string url)
        {
            try
            {
                // Download the installer to a temporary location (with progress)
                var temp = Path.Combine(Path.GetTempPath(), "LumenRGB-Update.exe");
                await DownloadWithProgress(url, temp);

                // Start the installer with silent and relaunch arguments
                Report("Installing update…");
                var proc = Process.Start(new ProcessStartInfo
                {
                    FileName = temp,
                    Arguments = "/S /L",
                    UseShellExecute = true
                });

                // Exit current application
                Environment.Exit(0);
            }
            catch
            {
                // Silent fail
            }
        }

        // Update process for Linux
        private static async Task UpdateLinuxAsync(string url)
        {
            try
            {
                // Get the current executable and add .old suffix 
                var exe = Environment.ProcessPath!;
                var dir = Path.GetDirectoryName(exe)!;
                var old = exe + ".old";
                var newFile = Path.Combine(dir, Path.GetFileName(exe));

                // Move current executable to .old
                File.Move(exe, old, true);

                // Download the new AppImage (with progress)
                await DownloadWithProgress(url, newFile);

                // Make the new file executable
                Process.Start(new ProcessStartInfo
                {
                    FileName = "chmod",
                    ArgumentList = { "+x", newFile }
                })?.WaitForExit();

                // Start the new executable
                Report("Installing update…");
                Process.Start(newFile);

                // Exit current application
                Environment.Exit(0);
            }
            catch
            {
                // Silent fail
            }
        }

        // Download a URL to a file, reporting progress like "Downloading update… 50 MB / 100 MB (50%)".
        private static async Task DownloadWithProgress(string url, string destPath)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();

            long? total = response.Content.Headers.ContentLength;
            long downloaded = 0;
            long lastReportedMb = -1;

            using var stream = await response.Content.ReadAsStreamAsync();
            using var file = File.Create(destPath);

            var buffer = new byte[81920]; // 80 KB
            int read;
            while ((read = await stream.ReadAsync(buffer.AsMemory())) > 0)
            {
                await file.WriteAsync(buffer.AsMemory(0, read));
                downloaded += read;

                // Throttle UI updates to roughly once per megabyte.
                long mb = downloaded / 1_000_000;
                if (mb != lastReportedMb)
                {
                    lastReportedMb = mb;
                    Report(FormatProgress(downloaded, total));
                }
            }

            // Ensure the final (100%) state is shown.
            Report(FormatProgress(downloaded, total));
        }

        // Format a download progress string, e.g. "Downloading update… 50 MB / 100 MB (50%)".
        private static string FormatProgress(long downloaded, long? total)
        {
            double mb = downloaded / 1_000_000.0;
            if (total is null or <= 0)
                return $"Downloading update… {mb:0.##} MB";
            double pct = Math.Min(100, downloaded * 100.0 / total.Value);
            return $"Downloading update… {mb:0.##} MB / {total.Value / 1_000_000.0:0.##} MB ({pct:0}%)";
        }
    }

    // Update manifest structure
    public class UpdateManifest
    {
        public required string Version { get; set; }
        public required string Name { get; set; }
        public required string Notes { get; set; }
        public required List<UpdateFile> Files { get; set; }
    }

    // Update file structure
    public class UpdateFile
    {
        public required string Type { get; set; }
        public required string Url { get; set; }
    }
}
