using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using TdpOverlay.Models;
using TdpOverlay.Services;

namespace TdpOverlay
{
    public partial class MainWindow : Window
    {
        private bool _forceClose;
        private bool _rebuilding;

        public MainWindow()
        {
            InitializeComponent();
            App.Instance.StatusUpdated += OnStatusUpdated;
            App.Instance.ApplyCompleted += OnApplyCompleted;
            App.Instance.ProfilesChanged += OnProfilesChanged;
            App.Instance.SettingsChanged += OnSettingsChanged;
            App.Instance.ForegroundChanged += OnForegroundChanged;
            Closing += OnClosing;
            Loaded += OnLoaded;
        }

        /// <summary>Closes without the close-to-tray behaviour (used by the shared exit path).</summary>
        public void ForceClose()
        {
            _forceClose = true;
            Close();
        }

        private void OnLoaded(object? sender, RoutedEventArgs e)
        {
            RefreshHeader();
            RefreshStatusLabels();
            RefreshProfileList();
            if (App.Instance.Profiles.Notice.Length > 0)
            {
                SetStatus(App.Instance.Profiles.Notice, true);
            }
            App.Instance.RefreshStatusAsync();
        }

        private void OnClosing(object? sender, CancelEventArgs e)
        {
            if (_forceClose || App.Instance.IsExiting)
            {
                return;
            }
            if (App.Instance.Settings.CloseToTray)
            {
                e.Cancel = true;
                Hide();
                App.Instance.Tray.ShowBalloon("TDP Overlay", "Still running in the notification area. Use the tray icon to bring the window back.");
                return;
            }
            // A real close must not tear the tray down from inside the Closing handler.
            e.Cancel = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(delegate
            {
                App.Instance.ShutdownApplication();
            }));
        }

        protected override void OnClosed(EventArgs e)
        {
            App.Instance.StatusUpdated -= OnStatusUpdated;
            App.Instance.ApplyCompleted -= OnApplyCompleted;
            App.Instance.ProfilesChanged -= OnProfilesChanged;
            App.Instance.SettingsChanged -= OnSettingsChanged;
            App.Instance.ForegroundChanged -= OnForegroundChanged;
            base.OnClosed(e);
        }

        private void OnStatusUpdated()
        {
            RefreshHeader();
            RefreshStatusLabels();
            SetStatus(App.Instance.StatusText, App.Instance.StatusIsError);
        }

        private void OnApplyCompleted()
        {
            RefreshStatusLabels();
        }

        private void OnProfilesChanged()
        {
            RefreshProfileList();
        }

        private void OnSettingsChanged()
        {
            RefreshHeader();
        }

        private void OnForegroundChanged()
        {
            // Nothing visible changes here, but the labels stay honest about the focused app.
            RefreshStatusLabels();
        }

        private void RefreshHeader()
        {
            ToolkitPathText.Text = App.Instance.Paths.IsValid
                ? "Toolkit: " + App.Instance.Paths.Root
                : "Toolkit NOT usable (ryzenadj.exe missing): " + App.Instance.Paths.Root;
            HotkeyText.Text = App.Instance.HotkeyStatus +
                              "   ·   auto switching " + (App.Instance.Settings.AutoSwitchProfiles ? "on" : "off");
            OverlayButton.Content = "Open overlay (" + HotkeyService.Describe(App.Instance.Settings.OverlayHotkey) + ")";
        }

        private void RefreshStatusLabels()
        {
            HardwareStatus status = App.Instance.LastStatus;
            TdpValueText.Text = status.TdpText;
            CpuValueText.Text = status.CpuText;
            GpuValueText.Text = status.GpuText;

            if (status.SampledAt == DateTime.MinValue)
            {
                TdpDetailText.Text = "not read yet";
                CpuDetailText.Text = string.Empty;
                GpuDetailText.Text = string.Empty;
                return;
            }

            TdpDetailText.Text = "read back at " + status.SampledAt.ToString("HH:mm:ss");
            CpuDetailText.Text = status.SavedCpuMaxMHz.HasValue
                ? "toolkit remembered " + status.SavedCpuMaxMHz.Value + " MHz"
                : string.Empty;
            ForegroundApp? app = App.Instance.Monitor == null ? null : App.Instance.Monitor.Current;
            if (app != null)
            {
                GpuDetailText.Text = "focused: " + app.DisplayName + (app.IsFullscreen ? " (fullscreen)" : string.Empty);
            }
            else
            {
                GpuDetailText.Text = string.Empty;
            }
        }

        private void SetStatus(string text, bool isError)
        {
            StatusText.Text = text;
            StatusText.Foreground = isError
                ? (System.Windows.Media.Brush)FindResource("ErrorBrush")
                : (System.Windows.Media.Brush)FindResource("TextBrush");
        }

        private void RefreshProfileList()
        {
            string selectedId = string.Empty;
            ProfileRow? selected = ProfilesList.SelectedItem as ProfileRow;
            if (selected != null)
            {
                selectedId = selected.Id;
            }

            _rebuilding = true;
            List<ProfileRow> rows = new List<ProfileRow>();
            foreach (TdpProfile profile in App.Instance.Profiles.All())
            {
                rows.Add(new ProfileRow(profile, BuildFlags(profile)));
            }
            ProfilesList.ItemsSource = rows;
            _rebuilding = false;

            if (selectedId.Length > 0)
            {
                foreach (ProfileRow row in rows)
                {
                    if (string.Equals(row.Id, selectedId, StringComparison.OrdinalIgnoreCase))
                    {
                        ProfilesList.SelectedItem = row;
                        break;
                    }
                }
            }
        }

        private static string BuildFlags(TdpProfile profile)
        {
            string flags = string.Empty;
            string appDefaultId = App.Instance.ResolveAppDefaultProfileId(profile.AppKey);
            if (string.Equals(appDefaultId, profile.Id, StringComparison.OrdinalIgnoreCase))
            {
                flags = "app default";
            }
            if (string.Equals(App.Instance.Settings.DefaultProfileId, profile.Id, StringComparison.OrdinalIgnoreCase))
            {
                flags = flags.Length > 0 ? flags + " · machine default" : "machine default";
            }
            return flags;
        }

        private ProfileRow? SelectedRow
        {
            get { return ProfilesList.SelectedItem as ProfileRow; }
        }

        // ── Handlers ──────────────────────────────────────────────────────────

        private void ProfilesList_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            if (_rebuilding)
            {
                return;
            }
        }

        private void ProfilesList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            ApplySelectedProfile();
        }

        private void RefreshButton_Click(object sender, RoutedEventArgs e)
        {
            App.Instance.RefreshStatusAsync();
        }

        private void OverlayButton_Click(object sender, RoutedEventArgs e)
        {
            App.Instance.ShowOverlay();
        }

        private void ToolkitMenuButton_Click(object sender, RoutedEventArgs e)
        {
            App.Instance.LaunchToolkitMenu();
        }

        private void SettingsButton_Click(object sender, RoutedEventArgs e)
        {
            App.Instance.ShowSettings();
        }

        private async void ManualApplyButton_Click(object sender, RoutedEventArgs e)
        {
            int tdpWatts = 0;
            int cpuMegahertz = 0;
            int gpuMegahertz = 0;
            if (!TryReadNumber(ManualTdpBox.Text, 1, 999, out tdpWatts))
            {
                SetStatus("TDP must be a whole number of watts between 1 and 999.", true);
                return;
            }
            if (!TryReadNumber(ManualCpuBox.Text, 0, 10000, out cpuMegahertz))
            {
                SetStatus("CPU maximum frequency must be 0 (no cap) or a whole number of MHz up to 10000.", true);
                return;
            }
            if (!TryReadNumber(ManualGpuBox.Text, 0, 3000, out gpuMegahertz))
            {
                SetStatus("GPU frequency must be 0 (disabled) or a whole number of MHz up to 3000.", true);
                return;
            }
            if (gpuMegahertz > 0 && gpuMegahertz < 200)
            {
                SetStatus("GPU frequency must be 0 or at least 200 MHz.", true);
                return;
            }
            await App.Instance.ApplyManualAsync(tdpWatts, cpuMegahertz, gpuMegahertz, false);
        }

        private async void ApplyProfileButton_Click(object sender, RoutedEventArgs e)
        {
            await ApplySelectedProfile();
        }

        private async System.Threading.Tasks.Task ApplySelectedProfile()
        {
            ProfileRow? row = SelectedRow;
            if (row == null)
            {
                SetStatus("Select a profile in the list first.", true);
                return;
            }
            await App.Instance.ApplyProfileAsync(row.Profile, "profile list", false);
        }

        private void NewProfileButton_Click(object sender, RoutedEventArgs e)
        {
            ForegroundApp? focused = App.Instance.Monitor.Current;
            ProfileRow? row = SelectedRow;
            string appName = string.Empty;
            string appPath = string.Empty;
            if (row != null)
            {
                appName = row.Profile.AppName;
                appPath = row.Profile.AppPath;
            }
            else if (focused != null)
            {
                appName = focused.AppName;
                appPath = focused.AppPath;
            }
            EditProfile(null, appName, appPath);
        }

        private void EditProfileButton_Click(object sender, RoutedEventArgs e)
        {
            ProfileRow? row = SelectedRow;
            if (row == null)
            {
                SetStatus("Select a profile in the list first.", true);
                return;
            }
            EditProfile(row.Profile, row.Profile.AppName, row.Profile.AppPath);
        }

        private void DeleteProfileButton_Click(object sender, RoutedEventArgs e)
        {
            ProfileRow? row = SelectedRow;
            if (row == null)
            {
                SetStatus("Select a profile in the list first.", true);
                return;
            }
            MessageBoxResult answer = MessageBox.Show(
                "Delete the profile '" + row.Profile.Name + "' for " + row.AppName + "?",
                "TDP Overlay", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes)
            {
                return;
            }
            try
            {
                App.Instance.Profiles.Remove(row.Id);
                RemoveDanglingDefaults(row.Id);
                App.Instance.ReloadProfiles();
                SetStatus("Deleted '" + row.Profile.Name + "'.", false);
            }
            catch (Exception exception)
            {
                AppLog.Error("The profile could not be deleted.", exception);
                SetStatus("The profile could not be deleted: " + exception.Message, true);
            }
        }

        private void SetAppDefaultButton_Click(object sender, RoutedEventArgs e)
        {
            ProfileRow? row = SelectedRow;
            if (row == null)
            {
                SetStatus("Select a profile in the list first.", true);
                return;
            }
            string current = App.Instance.ResolveAppDefaultProfileId(row.Profile.AppKey);
            bool alreadyDefault = string.Equals(current, row.Id, StringComparison.OrdinalIgnoreCase);
            App.Instance.SetAppDefaultProfile(row.Profile.AppKey, alreadyDefault ? string.Empty : row.Id);
            RefreshProfileList();
            SetStatus(alreadyDefault
                ? "Cleared the default profile for " + row.AppName + "."
                : "Profiles for " + row.AppName + " now default to '" + row.Profile.Name + "' when that app is in front.", false);
        }

        private void SetMachineDefaultButton_Click(object sender, RoutedEventArgs e)
        {
            ProfileRow? row = SelectedRow;
            if (row == null)
            {
                SetStatus("Select a profile in the list first.", true);
                return;
            }
            AppSettings updated = CloneSettings(App.Instance.Settings);
            updated.DefaultProfileId = string.Equals(updated.DefaultProfileId, row.Id, StringComparison.OrdinalIgnoreCase)
                ? string.Empty
                : row.Id;
            App.Instance.SaveSettings(updated, false);
            RefreshProfileList();
            SetStatus(updated.DefaultProfileId.Length == 0
                ? "No machine-wide default profile is set any more."
                : "'" + row.Profile.Name + "' is the machine-wide default (used when a fullscreen app closes).", false);
        }

        private void EditProfile(TdpProfile? existing, string appName, string appPath)
        {
            ProfileEditorWindow editor = new ProfileEditorWindow();
            editor.Owner = this;
            editor.Prepare(existing, appName, appPath);
            bool? accepted = editor.ShowDialog();
            if (accepted != true || editor.Result == null)
            {
                return;
            }
            TdpProfile profile = editor.Result;
            try
            {
                App.Instance.Profiles.AddOrUpdate(profile);
                App.Instance.ReloadProfiles();
                SetStatus("Saved '" + profile.Name + "' for " + profile.AppName + ".", false);
            }
            catch (Exception exception)
            {
                AppLog.Error("The profile could not be saved.", exception);
                SetStatus("The profile could not be saved: " + exception.Message, true);
            }
        }

        private void RemoveDanglingDefaults(string profileId)
        {
            AppSettings settings = CloneSettings(App.Instance.Settings);
            bool changed = false;
            if (string.Equals(settings.DefaultProfileId, profileId, StringComparison.OrdinalIgnoreCase))
            {
                settings.DefaultProfileId = string.Empty;
                changed = true;
            }
            List<string> staleKeys = new List<string>();
            foreach (KeyValuePair<string, string> pair in settings.AppDefaultProfileIds)
            {
                if (string.Equals(pair.Value, profileId, StringComparison.OrdinalIgnoreCase))
                {
                    staleKeys.Add(pair.Key);
                }
            }
            foreach (string key in staleKeys)
            {
                settings.AppDefaultProfileIds.Remove(key);
                changed = true;
            }
            if (changed)
            {
                App.Instance.SaveSettings(settings, false);
            }
        }

        private static AppSettings CloneSettings(AppSettings source)
        {
            AppSettings copy = new AppSettings();
            copy.Version = source.Version;
            copy.ToolkitRoot = source.ToolkitRoot;
            copy.OverlayHotkey = source.OverlayHotkey.Copy();
            copy.StartWithWindows = source.StartWithWindows;
            copy.StartInTray = source.StartInTray;
            copy.CloseToTray = source.CloseToTray;
            copy.AutoSwitchProfiles = source.AutoSwitchProfiles;
            copy.SetPickedProfileAsAppDefault = source.SetPickedProfileAsAppDefault;
            copy.DefaultProfileId = source.DefaultProfileId;
            foreach (KeyValuePair<string, string> pair in source.AppDefaultProfileIds)
            {
                copy.AppDefaultProfileIds[pair.Key] = pair.Value;
            }
            return copy;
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
