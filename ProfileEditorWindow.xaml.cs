using System;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using TdpOverlay.Models;
using TdpOverlay.Services;

namespace TdpOverlay
{
    public partial class ProfileEditorWindow : Window
    {
        private readonly ParameterPicker _cpuPicker;
        private readonly ParameterPicker _gpuPicker;
        private TdpProfile? _existing;

        public ProfileEditorWindow()
        {
            InitializeComponent();
            _cpuPicker = new ParameterPicker(CpuCombo, CpuCustomBox, ParameterOptions.Cpu(), 1, 10000);
            _gpuPicker = new ParameterPicker(GpuCombo, GpuCustomBox, ParameterOptions.Gpu(), 200, 3000);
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
                _cpuPicker.SetValue(existing.CpuMHz);
                _gpuPicker.SetValue(existing.GpuMHz);
                return;
            }

            HeadingText.Text = "New profile";
            AppNameBox.Text = appName ?? string.Empty;
            AppPathBox.Text = appPath ?? string.Empty;
            ProfileNameBox.Text = string.Empty;
            TdpBox.Text = "15";
            _cpuPicker.SetValue(0);
            _gpuPicker.SetValue(0);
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
            string cpuError;
            if (!_cpuPicker.TryReadValue(out cpuMegahertz, out cpuError))
            {
                ErrorText.Text = "CPU maximum frequency: " + cpuError;
                if (_cpuPicker.IsCustomSelected)
                {
                    CpuCustomBox.Focus();
                }
                else
                {
                    CpuCombo.Focus();
                }
                return;
            }

            int gpuMegahertz;
            string gpuError;
            if (!_gpuPicker.TryReadValue(out gpuMegahertz, out gpuError))
            {
                ErrorText.Text = "Static GPU clock: " + gpuError;
                if (_gpuPicker.IsCustomSelected)
                {
                    GpuCustomBox.Focus();
                }
                else
                {
                    GpuCombo.Focus();
                }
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
