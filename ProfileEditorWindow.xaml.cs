using System;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using TdpOverlay.Models;

namespace TdpOverlay
{
    public partial class ProfileEditorWindow : Window
    {
        private TdpProfile? _existing;

        public ProfileEditorWindow()
        {
            InitializeComponent();
        }

        /// <summary>Fills the dialog. Existing = edit mode, null = new profile prefilled for the given app.</summary>
        public void Prepare(TdpProfile? existing, string appName, string appPath)
        {
            _existing = existing;
            if (existing != null)
            {
                HeadingText.Text = "Edit profile";
                AppNameBox.Text = existing.AppName;
                AppPathBox.Text = existing.AppPath;
                ProfileNameBox.Text = existing.Name;
                TdpBox.Text = existing.TdpWatts.ToString(CultureInfo.InvariantCulture);
                CpuBox.Text = existing.CpuMHz.ToString(CultureInfo.InvariantCulture);
                GpuBox.Text = existing.GpuMHz.ToString(CultureInfo.InvariantCulture);
                return;
            }

            HeadingText.Text = "New profile";
            AppNameBox.Text = appName ?? string.Empty;
            AppPathBox.Text = appPath ?? string.Empty;
            ProfileNameBox.Text = string.Empty;
            TdpBox.Text = "15";
            CpuBox.Text = "0";
            GpuBox.Text = "0";
        }

        public TdpProfile? Result { get; private set; }

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            ErrorText.Text = string.Empty;

            string appName = Regex.Replace((AppNameBox.Text ?? string.Empty).Trim(), @"(?i)\.exe$", string.Empty);
            if (appName.Length == 0)
            {
                ErrorText.Text = "Enter the application the profile belongs to.";
                AppNameBox.Focus();
                return;
            }

            string profileName = (ProfileNameBox.Text ?? string.Empty).Trim();
            if (profileName.Length == 0)
            {
                ErrorText.Text = "Enter a name for the profile.";
                ProfileNameBox.Focus();
                return;
            }

            int tdpWatts;
            if (!TryReadNumber(TdpBox.Text, 1, 999, out tdpWatts))
            {
                ErrorText.Text = "TDP must be a whole number of watts between 1 and 999.";
                TdpBox.Focus();
                return;
            }

            int cpuMegahertz;
            if (!TryReadNumber(CpuBox.Text, 0, 10000, out cpuMegahertz))
            {
                ErrorText.Text = "CPU maximum frequency must be 0 (no cap) or a whole number of MHz up to 10000.";
                CpuBox.Focus();
                return;
            }

            int gpuMegahertz;
            if (!TryReadNumber(GpuBox.Text, 0, 3000, out gpuMegahertz))
            {
                ErrorText.Text = "GPU frequency must be 0 (disabled) or a whole number of MHz up to 3000.";
                GpuBox.Focus();
                return;
            }
            if (gpuMegahertz > 0 && gpuMegahertz < 200)
            {
                ErrorText.Text = "GPU frequency must be 0 or at least 200 MHz.";
                GpuBox.Focus();
                return;
            }

            string appPath = (AppPathBox.Text ?? string.Empty).Trim();
            string exceptId = _existing == null ? string.Empty : _existing.Id;
            if (App.Instance.Profiles.NameIsTaken(appName, appPath, profileName, exceptId))
            {
                ErrorText.Text = "This application already has a profile with that name.";
                ProfileNameBox.Focus();
                return;
            }

            TdpProfile profile = new TdpProfile();
            profile.Id = _existing == null ? Guid.NewGuid().ToString() : _existing.Id;
            profile.AppName = appName;
            profile.AppPath = appPath;
            profile.Name = profileName;
            profile.TdpWatts = tdpWatts;
            profile.CpuMHz = cpuMegahertz;
            profile.GpuMHz = gpuMegahertz;

            string reason;
            if (!Services.ProfileStore.IsValid(profile, out reason))
            {
                ErrorText.Text = "The profile is not valid: " + reason;
                return;
            }

            Result = profile;
            DialogResult = true;
        }

        private static bool TryReadNumber(string text, int minimum, int maximum, out int value)
        {
            value = 0;
            string trimmed = (text ?? string.Empty).Trim();
            if (!int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            {
                return false;
            }
            return value >= minimum && value <= maximum;
        }
    }
}
