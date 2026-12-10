using CommunityToolkit.Mvvm.ComponentModel;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace LumenRGB.UI.Avalonia.Mobile.ViewModels
{
    public partial class AboutViewModel : ViewModelBase
    {
        // Version information
        [ObservableProperty]
        private string displayVersion = "Version: " + (Assembly.GetExecutingAssembly()?
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "Unknown");

        // Build date information
        [ObservableProperty]
        private string buildDate = "Build Date: " + GetBuildDate();

        // OS information
        [ObservableProperty]
        private string osInfo = "OS: " + GetOSInfo();

        // Runtime information
        [ObservableProperty]
        private string runtimeInfo = "Runtime: " + GetRuntimeInfo();

        // Helper method to get the build date and format it as dd/MM/yyyy.
        // Prefers the build date embedded at compile time (set by CI via -p:BuildDate),
        // falling back to the app folder's last write time (approximate for local/dev builds).
        private static string GetBuildDate()
        {
            // 1) Build date embedded at compile time.
            var embedded = typeof(AboutViewModel).Assembly
                .GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(a => a.Key == "BuildDate")?.Value;

            if (!string.IsNullOrWhiteSpace(embedded))
            {
                if (DateTime.TryParse(embedded, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
                    return dt.ToString("dd/MM/yyyy");
                return embedded; // not a recognized date; show the raw value rather than losing it
            }

            // 2) Fallback: last write time of the app folder.
            try
            {
                var path = AppContext.BaseDirectory;
                if (!string.IsNullOrWhiteSpace(path))
                    return Directory.GetLastWriteTime(path).ToString("dd/MM/yyyy");
            }
            catch
            {
                // fall through
            }

            return "Unknown";
        }

        // Helper method to get OS information
        private static string GetOSInfo()
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                return "Windows";
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                return "Linux";
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.Create("ANDROID")))
                return "Android";

            return "Unknown OS";
        }

        // Helper method to get runtime information
        private static string GetRuntimeInfo()
        {
            return RuntimeInformation.FrameworkDescription;
        }
    }
}
