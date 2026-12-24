using System.Collections.Generic;

namespace TdpOverlay.Models
{
    /// <summary>Modifier bits as used by RegisterHotKey (winuser.h).</summary>
    public static class HotkeyModifiers
    {
        public const uint Alt = 0x0001;
        public const uint Control = 0x0002;
        public const uint Shift = 0x0004;
        public const uint Windows = 0x0008;
    }

    public sealed class HotkeyBinding
    {
        public uint Modifiers { get; set; } = HotkeyModifiers.Control | HotkeyModifiers.Alt;

        /// <summary>Virtual key code, e.g. 0x54 for T.</summary>
        public int VirtualKey { get; set; } = 0x54;

        public HotkeyBinding Copy()
        {
            return new HotkeyBinding { Modifiers = Modifiers, VirtualKey = VirtualKey };
        }
    }

    /// <summary>
    /// Everything the app persists for itself. The TDP profiles themselves stay in the
    /// toolkit's TDP_APP_PROFILES.json so TDP_APP_PROFILES.bat keeps working beside this app.
    /// </summary>
    public sealed class AppSettings
    {
        public int Version { get; set; } = 1;

        /// <summary>Folder holding TDP_UV_MENU_FAST.bat and the _files folder. Empty = auto-detect.</summary>
        public string ToolkitRoot { get; set; } = string.Empty;

        public HotkeyBinding OverlayHotkey { get; set; } = new HotkeyBinding();

        public bool StartWithWindows { get; set; }

        public bool StartInTray { get; set; }

        public bool CloseToTray { get; set; } = true;

        /// <summary>When false no profile is applied automatically for any app.</summary>
        public bool AutoSwitchProfiles { get; set; } = true;

        /// <summary>Picking a profile in the overlay also stores it as that app's default profile.</summary>
        public bool SetPickedProfileAsAppDefault { get; set; } = true;

        /// <summary>Profile applied when a fullscreen app closes. Empty = none.</summary>
        public string DefaultProfileId { get; set; } = string.Empty;

        /// <summary>App key (see AppKeys.For) to profile id.</summary>
        public Dictionary<string, string> AppDefaultProfileIds { get; set; } = new Dictionary<string, string>();

        /// <summary>
        /// Set once the "still running in the notification area" balloon has been shown. Persisted so
        /// the tip appears exactly once per installation, not once per launch.
        /// </summary>
        public bool TrayBalloonShown { get; set; }

        public AppSettings Clone()
        {
            AppSettings copy = new AppSettings();
            copy.Version = Version;
            copy.ToolkitRoot = ToolkitRoot;
            copy.OverlayHotkey = OverlayHotkey.Copy();
            copy.StartWithWindows = StartWithWindows;
            copy.StartInTray = StartInTray;
            copy.CloseToTray = CloseToTray;
            copy.AutoSwitchProfiles = AutoSwitchProfiles;
            copy.SetPickedProfileAsAppDefault = SetPickedProfileAsAppDefault;
            copy.DefaultProfileId = DefaultProfileId;
            copy.TrayBalloonShown = TrayBalloonShown;
            foreach (KeyValuePair<string, string> pair in AppDefaultProfileIds)
            {
                copy.AppDefaultProfileIds[pair.Key] = pair.Value;
            }
            return copy;
        }
    }
}
