using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using TdpOverlay.Models;
using TdpOverlay.Services;

namespace TdpOverlay
{
    /// <summary>
    /// The overlay: an always-on-top sheet over the whole monitor of the focused window.
    /// Profiles are picked with 1-9 and 0; N creates one for the focused app, M opens the manual
    /// TDP/CPU/GPU fields, B opens the toolkit menu, S opens the settings, Esc closes.
    /// </summary>
    public partial class OverlayWindow : Window
    {
        private readonly List<ProfileSlot> _slots = new List<ProfileSlot>();
        private readonly IntPtr _previousForeground;
        private readonly ParameterPicker _tdpPicker;
        private readonly ParameterPicker _cpuPicker;
        private readonly ParameterPicker _gpuPicker;
        private ForegroundApp? _targetApp;
        private bool _manualVisible;
        private bool _forceClose;

        public OverlayWindow()
        {
            InitializeComponent();
            _tdpPicker = new ParameterPicker(OverlayTdpCombo, OverlayTdpCustomBox, ParameterOptions.Tdp(), 1, 999, "watts");
            _cpuPicker = new ParameterPicker(OverlayCpuCombo, OverlayCpuCustomBox, ParameterOptions.Cpu(), 1, 10000, "MHz");
            _gpuPicker = new ParameterPicker(OverlayGpuCombo, OverlayGpuCustomBox, ParameterOptions.Gpu(), 200, 3000, "MHz");
            // Captured before this window exists: it is the window we hand the keyboard back to.
            _previousForeground = NativeMethods.GetForegroundWindow();
            PreviewKeyDown += OnPreviewKeyDown;
            Loaded += OnLoaded;
            Closed += OnClosed;
        }

        /// <summary>Closes without handing the foreground back (used by the shared exit path).</summary>
        public void ForceClose()
        {
            _forceClose = true;
            Close();
        }

        private void OnLoaded(object? sender, RoutedEventArgs e)
        {
            PositionOnTargetMonitor();
            RefreshSlots();
            Activate();
            Backdrop.Focus();
            Keyboard.Focus(Backdrop);
            App.Instance.RefreshStatusAsync();
        }

        private void OnClosed(object? sender, EventArgs e)
        {
            PreviewKeyDown -= OnPreviewKeyDown;
            if (!_forceClose && _previousForeground != IntPtr.Zero)
            {
                NativeMethods.SetForegroundWindow(_previousForeground);
            }
        }

        private void PositionOnTargetMonitor()
        {
            try
            {
                IntPtr handle = new WindowInteropHelper(this).Handle;
                IntPtr reference = _previousForeground == IntPtr.Zero ? handle : _previousForeground;
                IntPtr monitor = NativeMethods.MonitorFromWindow(reference, NativeMethods.MonitorDefaultToNearest);
                if (monitor == IntPtr.Zero)
                {
                    return;
                }
                NativeMonitorInfo info = new NativeMonitorInfo();
                info.Size = Marshal.SizeOf(typeof(NativeMonitorInfo));
                if (!NativeMethods.GetMonitorInfo(monitor, ref info))
                {
                    return;
                }
                NativeMethods.SetWindowPos(handle, NativeMethods.HwndTopmost,
                    info.Monitor.Left, info.Monitor.Top, info.Monitor.Width, info.Monitor.Height,
                    NativeMethods.SwpShowWindow);
            }
            catch (Exception exception)
            {
                AppLog.Error("The overlay could not be positioned over the focused monitor.", exception);
            }
        }

        public void RefreshSlots()
        {
            AppSettings settings = App.Instance.Settings;
            _targetApp = App.Instance.Monitor == null ? null : App.Instance.Monitor.Current;

            List<ProfileSlot> slots = new List<ProfileSlot>();
            HashSet<string> usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string appDefaultId = _targetApp == null
                ? string.Empty
                : App.Instance.ResolveAppDefaultProfileId(_targetApp.AppKey);

            if (_targetApp != null)
            {
                foreach (TdpProfile profile in App.Instance.Profiles.ForApp(_targetApp.AppName, _targetApp.AppPath, appDefaultId))
                {
                    if (slots.Count >= 10)
                    {
                        break;
                    }
                    bool isDefault = string.Equals(profile.Id, appDefaultId, StringComparison.OrdinalIgnoreCase);
                    AddSlot(slots, profile, isDefault ? "app default" : string.Empty, usedIds);
                }
            }

            foreach (TdpProfile recent in App.Instance.Profiles.RecentProfiles(10))
            {
                if (slots.Count >= 10)
                {
                    break;
                }
                AddSlot(slots, recent, "recent", usedIds);
            }

            _slots.Clear();
            _slots.AddRange(slots);
            SlotsList.ItemsSource = null;
            SlotsList.ItemsSource = _slots;
            EmptyText.Visibility = _slots.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            if (_targetApp != null)
            {
                AppNameText.Text = _targetApp.DisplayName + (_targetApp.IsFullscreen ? "  ·  fullscreen" : string.Empty);
                AppPathText.Text = string.IsNullOrEmpty(_targetApp.AppPath)
                    ? "(executable path unavailable)"
                    : _targetApp.AppPath;
            }
            else
            {
                AppNameText.Text = "No application in front";
                AppPathText.Text = "Focus the game or application you want to profile, then use the shortcut again.";
            }

            HardwareStatus status = App.Instance.LastStatus;
            CurrentValuesText.Text = "TDP " + status.TdpText + "  ·  CPU " + status.CpuText + "  ·  GPU " + status.GpuText;
            HintText.Text = BuildHint(settings, appDefaultId);
            StatusText.Text = string.Empty;

            _manualVisible = false;
            ManualPanel.Visibility = Visibility.Collapsed;
        }

        private string BuildHint(AppSettings settings, string appDefaultId)
        {
            if (_targetApp == null)
            {
                return "Numbered entries are your most recently used profiles.";
            }
            if (!settings.AutoSwitchProfiles)
            {
                return "Automatic profile switching is off. The first entry is the stored default profile for " +
                       _targetApp.DisplayName + ".";
            }
            if (settings.SetPickedProfileAsAppDefault)
            {
                return "Picking a profile also stores it as the default for " + _targetApp.DisplayName +
                       ", so it is applied whenever that app comes to the front.";
            }
            return "Picking a profile applies it now only - storing app defaults from the overlay is switched off in Settings.";
        }

        private static void AddSlot(List<ProfileSlot> slots, TdpProfile profile, string badge, HashSet<string> usedIds)
        {
            if (!usedIds.Add(profile.Id))
            {
                return;
            }
            ProfileSlot slot = new ProfileSlot();
            slot.Index = slots.Count;
            slot.KeyLabel = slots.Count == 9 ? "0" : (slots.Count + 1).ToString(CultureInfo.InvariantCulture);
            slot.Title = profile.Name + "  —  " + AppKeys.DisplayName(profile.AppKey);
            slot.Details = profile.Summary;
            slot.Badge = badge;
            slot.Profile = profile;
            slots.Add(slot);
        }

        // ── Keyboard ──────────────────────────────────────────────────────────

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            bool textFocused = IsInputElement(Keyboard.FocusedElement);

            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                if (textFocused || _manualVisible)
                {
                    LeaveManualPanel();
                    return;
                }
                Close();
                return;
            }

            if (textFocused)
            {
                // Never steal digits from the manual fields or the dropdowns.
                return;
            }

            int slotIndex = SlotIndexForKey(e.Key);
            if (slotIndex >= 0)
            {
                e.Handled = true;
                ApplySlotAt(slotIndex);
                return;
            }

            switch (e.Key)
            {
                case Key.N:
                    e.Handled = true;
                    NewProfile();
                    break;
                case Key.C:
                    e.Handled = true;
                    SaveCurrentProfile();
                    break;
                case Key.M:
                    e.Handled = true;
                    ToggleManualPanel();
                    break;
                case Key.B:
                    e.Handled = true;
                    App.Instance.LaunchToolkitMenu();
                    Close();
                    break;
                case Key.S:
                    e.Handled = true;
                    OpenSettings();
                    break;
            }
        }

        /// <summary>True for anything that takes typed input, so the number keys belong to it and not to the slot list.</summary>
        private static bool IsInputElement(IInputElement? element)
        {
            return element is TextBox || element is ComboBox || element is ComboBoxItem || element is PasswordBox;
        }

        private static int SlotIndexForKey(Key key)
        {
            if (key >= Key.D1 && key <= Key.D9)
            {
                return (int)key - (int)Key.D1;
            }
            if (key == Key.D0)
            {
                return 9;
            }
            if (key >= Key.NumPad1 && key <= Key.NumPad9)
            {
                return (int)key - (int)Key.NumPad1;
            }
            if (key == Key.NumPad0)
            {
                return 9;
            }
            return -1;
        }

        private void OpenSettings()
        {
            // Close the overlay first: it is topmost, so leaving it up lets it fight the settings
            // dialog for focus, and the dialog would come back behind it.
            Close();
            App.Instance.ShowSettings();
        }

        // ── Applying ──────────────────────────────────────────────────────────

        private void SlotButton_Click(object sender, RoutedEventArgs e)
        {
            Button? button = sender as Button;
            ProfileSlot? slot = button == null ? null : button.DataContext as ProfileSlot;
            if (slot != null)
            {
                ApplySlot(slot);
            }
        }

        private void ApplySlotAt(int index)
        {
            if (index < 0 || index >= _slots.Count)
            {
                StatusText.Text = "No profile is assigned to that key.";
                return;
            }
            ApplySlot(_slots[index]);
        }

        private async void ApplySlot(ProfileSlot slot)
        {
            TdpProfile? profile = slot.Profile;
            if (profile == null)
            {
                return;
            }
            ForegroundApp? target = _targetApp;
            if (App.Instance.Settings.SetPickedProfileAsAppDefault && target != null)
            {
                App.Instance.SetAppDefaultProfile(target.AppKey, profile.Id);
            }
            Close();
            await App.Instance.ApplyProfileAsync(profile, "overlay pick", true, target);
        }

        private void NewProfile()
        {
            ProfileEditorWindow editor = new ProfileEditorWindow();
            editor.Owner = this;
            editor.Prepare(null,
                _targetApp == null ? string.Empty : _targetApp.AppName,
                _targetApp == null ? string.Empty : _targetApp.AppPath);
            bool? accepted = editor.ShowDialog();
            if (accepted != true || editor.Result == null)
            {
                RefreshSlots();
                return;
            }

            TdpProfile profile = editor.Result;
            try
            {
                App.Instance.Profiles.AddOrUpdate(profile);
                App.Instance.ReloadProfiles();
            }
            catch (Exception exception)
            {
                AppLog.Error("The new profile could not be saved.", exception);
                StatusText.Text = "The profile could not be saved: " + exception.Message;
                return;
            }

            if (App.Instance.Settings.SetPickedProfileAsAppDefault)
            {
                string key = string.IsNullOrEmpty(profile.AppPath) && _targetApp != null
                    ? _targetApp.AppKey
                    : profile.AppKey;
                App.Instance.SetAppDefaultProfile(key, profile.Id);
            }

            Close();
            _ = App.Instance.ApplyProfileAsync(profile, "overlay new profile", true, _targetApp);
        }

        /// <summary>
        /// Saves the settings that are on the machine right now as a profile for the focused app,
        /// offering the app's existing profiles to overwrite.
        /// </summary>
        private async void SaveCurrentProfile()
        {
            ForegroundApp? target = _targetApp;
            if (target == null)
            {
                StatusText.Text = "No application is in front, so there is nothing to save a profile for.";
                return;
            }
            StatusText.Text = "Reading the current settings...";
            HardwareStatus status;
            try
            {
                status = await App.Instance.ReadStatusNowAsync();
            }
            catch (Exception exception)
            {
                AppLog.Error("The current settings could not be read.", exception);
                StatusText.Text = "The current settings could not be read: " + exception.Message;
                return;
            }
            if (!status.StapmWatts.HasValue)
            {
                StatusText.Text = "RyzenAdj did not report a TDP value, so there is nothing to save.";
                return;
            }

            List<TdpProfile> appProfiles = App.Instance.Profiles.ForApp(
                target.AppName, target.AppPath, App.Instance.ResolveAppDefaultProfileId(target.AppKey));

            ProfileEditorWindow editor = new ProfileEditorWindow();
            editor.Owner = this;
            editor.PrepareFromCurrent(
                target.AppName,
                target.AppPath,
                (int)Math.Round(status.StapmWatts.Value),
                status.CpuMaxAcMHz ?? 0,
                status.GpuStaticEnabled && status.GpuStaticMHz.HasValue ? status.GpuStaticMHz.Value : 0,
                appProfiles);
            bool? accepted = editor.ShowDialog();
            if (accepted != true || editor.Result == null)
            {
                RefreshSlots();
                Activate();
                Backdrop.Focus();
                return;
            }

            TdpProfile profile = editor.Result;
            try
            {
                App.Instance.Profiles.AddOrUpdate(profile);
                App.Instance.ReloadProfiles();
            }
            catch (Exception exception)
            {
                AppLog.Error("The profile could not be saved.", exception);
                StatusText.Text = "The profile could not be saved: " + exception.Message;
                return;
            }

            if (App.Instance.Settings.SetPickedProfileAsAppDefault)
            {
                string key = string.IsNullOrEmpty(profile.AppPath) && _targetApp != null
                    ? _targetApp.AppKey
                    : profile.AppKey;
                App.Instance.SetAppDefaultProfile(key, profile.Id);
            }

            App.Instance.PublishStatus("Saved \"" + profile.Name + "\" for " + target.DisplayName + " from the current settings.", false);
            Close();
        }

        // ── Manual panel ──────────────────────────────────────────────────────

        private void ToggleManualPanel()
        {
            _manualVisible = !_manualVisible;
            ManualPanel.Visibility = _manualVisible ? Visibility.Visible : Visibility.Collapsed;
            if (!_manualVisible)
            {
                Backdrop.Focus();
                return;
            }
            HardwareStatus status = App.Instance.LastStatus;
            int currentTdp = status.StapmWatts.HasValue ? (int)Math.Round(status.StapmWatts.Value) : 15;
            _tdpPicker.SetValue(currentTdp);
            _cpuPicker.SetValue(status.CpuMaxAcMHz ?? 0);
            _gpuPicker.SetValue(status.GpuStaticEnabled && status.GpuStaticMHz.HasValue ? status.GpuStaticMHz.Value : 0);
            OverlayTdpCombo.Focus();
        }

        private void LeaveManualPanel()
        {
            _manualVisible = false;
            ManualPanel.Visibility = Visibility.Collapsed;
            Backdrop.Focus();
            Keyboard.Focus(Backdrop);
        }

        private void ManualBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                ApplyManual();
            }
            else if (e.Key == Key.Escape)
            {
                e.Handled = true;
                LeaveManualPanel();
            }
        }

        private void ManualApplyButton_Click(object sender, RoutedEventArgs e)
        {
            ApplyManual();
        }

        private async void ApplyManual()
        {
            int tdpWatts;
            int cpuMegahertz;
            int gpuMegahertz;
            string tdpError;
            if (!_tdpPicker.TryReadValue(out tdpWatts, out tdpError))
            {
                StatusText.Text = "TDP: " + tdpError;
                return;
            }
            string cpuError;
            if (!_cpuPicker.TryReadValue(out cpuMegahertz, out cpuError))
            {
                StatusText.Text = "CPU maximum frequency: " + cpuError;
                return;
            }
            string gpuError;
            if (!_gpuPicker.TryReadValue(out gpuMegahertz, out gpuError))
            {
                StatusText.Text = "Static GPU clock: " + gpuError;
                return;
            }

            LeaveManualPanel();
            Close();
            await App.Instance.ApplyManualAsync(tdpWatts, cpuMegahertz, gpuMegahertz, true);
        }

    }
}
