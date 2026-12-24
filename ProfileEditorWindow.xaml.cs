using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using TdpOverlay.Models;
using TdpOverlay.Services;

namespace TdpOverlay
{
    public partial class ProfileEditorWindow : Window
    {
        private readonly ParameterPicker _tdpPicker;
        private readonly ParameterPicker _cpuPicker;
        private readonly ParameterPicker _gpuPicker;
        private TdpProfile? _existing;

        public ProfileEditorWindow()
        {
            InitializeComponent();
            _tdpPicker = new ParameterPicker(TdpCombo, TdpCustomBox, ParameterOptions.Tdp(), 1, 999, "watts");
            _cpuPicker = new ParameterPicker(CpuCombo, CpuCustomBox, ParameterOptions.Cpu(), 1, 10000, "MHz");
            _gpuPicker = new ParameterPicker(GpuCombo, GpuCustomBox, ParameterOptions.Gpu(), 200, 3000, "MHz");
        }

        /// <summary>
        /// Prepares the "save current settings" variant: the values read off the machine are prefilled
        /// for the given app and an existing profile of that app can be picked to overwrite.
        /// </summary>
        public void PrepareFromCurrent(string appName, string appPath, int tdpWatts, int cpuMegahertz, int gpuMegahertz, List<TdpProfile> appProfiles)
        {
            _existing = null;
            HeadingText.Text = "Save current settings as a profile";
            AppNameBox.Text = appName ?? string.Empty;
            AppPathBox.Text = appPath ?? string.Empty;
            ProfileNameBox.Text = string.Empty;
            _tdpPicker.SetValue(tdpWatts);
            _cpuPicker.SetValue(cpuMegahertz);
            _gpuPicker.SetValue(gpuMegahertz);

            List<ProfileChoice> choices = new List<ProfileChoice>();
            ProfileChoice fresh = new ProfileChoice();
            fresh.Id = string.Empty;
            fresh.Label = "New profile...";
            choices.Add(fresh);
            foreach (TdpProfile profile in appProfiles)
            {
                ProfileChoice choice = new ProfileChoice();
                choice.Id = profile.Id;
                choice.Label = profile.Name + "  (currently " + profile.Summary + ")";
                choices.Add(choice);
            }
            OverwriteCombo.ItemsSource = choices;
            OverwriteCombo.SelectedIndex = 0;
            OverwritePanel.Visibility = Visibility.Visible;
            // The values are already live on the machine here, so this saves without applying.
            SaveButton.Content = "Save profile";
            ProfileNameBox.Focus();
        }

        private void OverwriteCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (OverwriteCombo.SelectedItem == null)
            {
                return;
            }
            ProfileChoice? choice = OverwriteCombo.SelectedItem as ProfileChoice;
            if (choice == null)
            {
                return;
            }
            if (choice.Id.Length == 0)
            {
                _existing = null;
                ProfileNameBox.Text = string.Empty;
                ProfileNameBox.Focus();
                return;
            }
            TdpProfile? profile = App.Instance.Profiles.Find(choice.Id);
            if (profile == null)
            {
                return;
            }
            // Keeping _existing makes the save overwrite that profile (same Id) and lets the name box
            // rename it; the values stay the ones just read from the machine.
            _existing = profile;
            ProfileNameBox.Text = profile.Name;
            ProfileNameBox.Focus();
            ProfileNameBox.SelectAll();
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
                _tdpPicker.SetValue(existing.TdpWatts);
                _cpuPicker.SetValue(existing.CpuMHz);
                _gpuPicker.SetValue(existing.GpuMHz);
                return;
            }

            HeadingText.Text = "New profile";
            AppNameBox.Text = appName ?? string.Empty;
            AppPathBox.Text = appPath ?? string.Empty;
            ProfileNameBox.Text = string.Empty;
            _tdpPicker.SetValue(15);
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
            string tdpError;
            if (!_tdpPicker.TryReadValue(out tdpWatts, out tdpError))
            {
                ErrorText.Text = "TDP: " + tdpError;
                if (_tdpPicker.IsCustomSelected)
                {
                    TdpCustomBox.Focus();
                }
                else
                {
                    TdpCombo.Focus();
                }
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

    }
}
