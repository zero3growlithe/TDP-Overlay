using System;

namespace TdpOverlay.Models
{
    /// <summary>One saved profile, stored inside the toolkit's TDP_APP_PROFILES.json.</summary>
    public sealed class TdpProfile
    {
        public string Id { get; set; } = string.Empty;

        public string AppName { get; set; } = string.Empty;

        public string AppPath { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        public int TdpWatts { get; set; }

        /// <summary>0 means "no CPU cap" (the toolkit's Default option).</summary>
        public int CpuMHz { get; set; }

        /// <summary>0 means "static GPU clock disabled" (the toolkit's menu A option).</summary>
        public int GpuMHz { get; set; }

        public string AppKey
        {
            get { return AppKeys.For(AppName, AppPath); }
        }

        public string CpuText
        {
            get { return CpuMHz <= 0 ? "CPU default" : CpuMHz + " MHz"; }
        }

        public string GpuText
        {
            get { return GpuMHz <= 0 ? "GPU auto" : GpuMHz + " MHz static"; }
        }

        public string Summary
        {
            get { return "TDP " + TdpWatts + " W · " + CpuText + " · " + GpuText; }
        }

        public TdpProfile Copy()
        {
            return new TdpProfile
            {
                Id = Id,
                AppName = AppName,
                AppPath = AppPath,
                Name = Name,
                TdpWatts = TdpWatts,
                CpuMHz = CpuMHz,
                GpuMHz = GpuMHz
            };
        }
    }

    public static class AppKeys
    {
        /// <summary>Identity of an application: executable name plus full path, case folded.</summary>
        public static string For(string appName, string appPath)
        {
            string name = (appName ?? string.Empty).Trim().ToLowerInvariant();
            string path = (appPath ?? string.Empty).Trim().ToLowerInvariant();
            return name + "|" + path;
        }

        public static string DisplayName(string appKey)
        {
            int separator = appKey.IndexOf('|');
            string name = separator < 0 ? appKey : appKey.Substring(0, separator);
            return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name : name + ".exe";
        }

        public static string DisplayPath(string appKey)
        {
            int separator = appKey.IndexOf('|');
            return separator < 0 ? string.Empty : appKey.Substring(separator + 1);
        }

        public static bool Matches(TdpProfile profile, string appName, string appPath)
        {
            if (!string.Equals(profile.AppName, appName, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            // Profiles imported from the legacy CSV have no path: match those by name only.
            return string.IsNullOrEmpty(profile.AppPath) ||
                   string.Equals(profile.AppPath, appPath, StringComparison.OrdinalIgnoreCase);
        }
    }
}
