using System;
using System.IO;

namespace TdpOverlay.Services
{
    /// <summary>
    /// Every file the app touches inside the TDP-MENU toolkit folder. Auto-detection walks up
    /// from the executable so the app can simply be dropped into the toolkit folder.
    /// </summary>
    public sealed class ToolkitPaths
    {
        public ToolkitPaths(string root)
        {
            Root = (root ?? string.Empty).TrimEnd('\\', '/');
        }

        public string Root { get; private set; }

        public string RyzenAdj
        {
            get { return Combine("_files", "_amd", "ryzenadj.exe"); }
        }

        public string UvMenuBat
        {
            get { return Combine("TDP_UV_MENU_FAST.bat"); }
        }

        public string ProfileStore
        {
            get { return Combine("TDP_APP_PROFILES.json"); }
        }

        public string ApplyLog
        {
            get { return Combine("TDP_APP_PROFILES_APPLY.log"); }
        }

        public string AmdClockBat
        {
            get { return Combine("_files", "_amdclock.bat"); }
        }

        public string GpuStateBat
        {
            get { return Combine("_files", "_gpu_state1.bat"); }
        }

        public string SleepBat
        {
            get { return Combine("TDP_SLEEP.bat"); }
        }

        public string SleepFixBat
        {
            get { return Combine("_files", "_sleep_fix.bat"); }
        }

        public string SchemeAllBat
        {
            get { return Combine("_files", "schemeall.bat"); }
        }

        public bool IsValid
        {
            get { return !string.IsNullOrEmpty(Root) && File.Exists(RyzenAdj); }
        }

        public string Combine(params string[] parts)
        {
            string result = Root;
            foreach (string part in parts)
            {
                result = Path.Combine(result, part);
            }
            return result;
        }

        /// <summary>Returns the first folder around the executable that looks like the toolkit.</summary>
        public static string Detect(string? configuredRoot)
        {
            if (IsToolkitFolder(configuredRoot))
            {
                return configuredRoot!;
            }

            string executableFolder = string.Empty;
            try
            {
                string? processPath = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(processPath))
                {
                    executableFolder = Path.GetDirectoryName(processPath) ?? string.Empty;
                }
            }
            catch (Exception exception)
            {
                AppLog.Error("Could not read the executable path.", exception);
            }

            string candidate = executableFolder;
            for (int level = 0; level < 3 && !string.IsNullOrEmpty(candidate); level++)
            {
                if (IsToolkitFolder(candidate))
                {
                    return candidate;
                }
                DirectoryInfo? parent = Directory.GetParent(candidate);
                candidate = parent == null ? string.Empty : parent.FullName;
            }

            string currentDirectory = Environment.CurrentDirectory;
            if (IsToolkitFolder(currentDirectory))
            {
                return currentDirectory;
            }

            return executableFolder;
        }

        public static bool IsToolkitFolder(string? folder)
        {
            if (string.IsNullOrEmpty(folder))
            {
                return false;
            }
            try
            {
                return File.Exists(Path.Combine(folder, "_files", "_amd", "ryzenadj.exe"));
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
