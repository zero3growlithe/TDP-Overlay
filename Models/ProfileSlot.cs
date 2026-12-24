using System.Windows;

namespace TdpOverlay.Models
{
    /// <summary>One numbered row of the fullscreen overlay.</summary>
    public sealed class ProfileSlot
    {
        public int Index { get; set; }

        /// <summary>Key the user presses: "1".."9" and "0" for the tenth slot.</summary>
        public string KeyLabel { get; set; } = string.Empty;

        public string Title { get; set; } = string.Empty;

        public string Details { get; set; } = string.Empty;

        public string Badge { get; set; } = string.Empty;

        public TdpProfile? Profile { get; set; }

        public Visibility BadgeVisibility
        {
            get { return string.IsNullOrEmpty(Badge) ? Visibility.Collapsed : Visibility.Visible; }
        }
    }

    /// <summary>The application that currently owns the foreground window.</summary>
    public sealed class ForegroundApp
    {
        public string AppName { get; set; } = string.Empty;

        public string AppPath { get; set; } = string.Empty;

        public int ProcessId { get; set; }

        public string WindowTitle { get; set; } = string.Empty;

        public bool IsFullscreen { get; set; }

        public string AppKey
        {
            get { return AppKeys.For(AppName, AppPath); }
        }

        public string DisplayName
        {
            get
            {
                return AppName.EndsWith(".exe", System.StringComparison.OrdinalIgnoreCase)
                    ? AppName
                    : AppName + ".exe";
            }
        }
    }

    /// <summary>Result of one apply run; the window shows Summary in its status line.</summary>
    public sealed class ApplyOutcome
    {
        public bool TdpApplied { get; set; }

        public bool CpuApplied { get; set; }

        public bool GpuApplied { get; set; }

        public bool Success { get; set; }

        public int OptionalFailures { get; set; }

        public string Summary { get; set; } = string.Empty;

        public string Detail { get; set; } = string.Empty;
    }

    /// <summary>Values read back off the machine for the "current settings" display.</summary>
    public sealed class HardwareStatus
    {
        public bool RyzenAvailable { get; set; }

        public double? StapmWatts { get; set; }

        public double? FastWatts { get; set; }

        public double? SlowWatts { get; set; }

        public double? ApuSlowWatts { get; set; }

        public int? CpuMaxAcMHz { get; set; }

        public int? CpuMaxDcMHz { get; set; }

        /// <summary>Value the toolkit remembered in _files\_amdclock.bat.</summary>
        public int? SavedCpuMaxMHz { get; set; }

        public bool GpuStaticEnabled { get; set; }

        public int? GpuStaticMHz { get; set; }

        public System.DateTime SampledAt { get; set; }

        public string TdpText
        {
            get
            {
                if (!RyzenAvailable)
                {
                    return "unavailable";
                }
                if (!StapmWatts.HasValue)
                {
                    return "unknown";
                }
                string text = StapmWatts.Value.ToString("0.#") + " W";
                if (FastWatts.HasValue && SlowWatts.HasValue && ApuSlowWatts.HasValue &&
                    (System.Math.Abs(FastWatts.Value - StapmWatts.Value) > 0.05 ||
                     System.Math.Abs(SlowWatts.Value - StapmWatts.Value) > 0.05 ||
                     System.Math.Abs(ApuSlowWatts.Value - StapmWatts.Value) > 0.05))
                {
                    text += " (fast " + FastWatts.Value.ToString("0.#") + " / slow " +
                            SlowWatts.Value.ToString("0.#") + " / apu " + ApuSlowWatts.Value.ToString("0.#") + ")";
                }
                return text;
            }
        }

        public string CpuText
        {
            get
            {
                if (!CpuMaxAcMHz.HasValue && !CpuMaxDcMHz.HasValue)
                {
                    return "unknown";
                }
                int ac = CpuMaxAcMHz ?? 0;
                int dc = CpuMaxDcMHz ?? 0;
                string text = DescribeMax(ac);
                if (dc != ac)
                {
                    text += " (battery " + DescribeMax(dc) + ")";
                }
                return text;
            }
        }

        public string GpuText
        {
            get
            {
                if (GpuStaticEnabled && GpuStaticMHz.HasValue && GpuStaticMHz.Value > 0)
                {
                    return GpuStaticMHz.Value + " MHz static";
                }
                return "auto (no static clock)";
            }
        }

        private static string DescribeMax(int megahertz)
        {
            return megahertz <= 0 ? "no cap" : megahertz + " MHz";
        }
    }
}
