using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using TdpOverlay.Models;
using TdpOverlay.Services;

namespace TdpOverlay
{
    public partial class SettingsWindow : Window
    {
        private HotkeyBinding _hotkey = new HotkeyBinding();
        private bool _capturing;
        private string _toolkitRoot = string.Empty;

        public SettingsWindow()
        {
            InitializeComponent();
            Loaded += OnLoaded;
        }

        private void OnLoaded(object? sender, RoutedEventArgs e)
        {
            AppSettings settings = App.Instance.Settings;
            _hotkey = settings.OverlayHotkey.Copy();
            UpdateHotkeyBox();

            StartWithWindowsBox.IsChecked = settings.StartWithWindows;
            StartInTrayBox.IsChecked = settings.StartInTray;
            CloseToTrayBox.IsChecked = settings.CloseToTray;
            AutoSwitchBox.IsChecked = settings.AutoSwitchProfiles;
            SetAppDefaultBox.IsChecked = settings.SetPickedProfileAsAppDefault;

            BuildDefaultProfileList(settings.DefaultProfileId);

            _toolkitRoot = settings.ToolkitRoot;
            ToolkitRootBox.Text = App.Instance.Paths.Root;
            UpdateToolkitHint();
        }

        private void BuildDefaultProfileList(string selectedId)
        {
            List<ProfileChoice> choices = new List<ProfileChoice>();
            ProfileChoice none = new ProfileChoice();
            none.Id = string.Empty;
            none.Label = "(no default profile)";
            choices.Add(none);

            ProfileChoice? selected = none;
            foreach (TdpProfile profile in App.Instance.Profiles.All())
            {
                ProfileChoice choice = new ProfileChoice();
                choice.Id = profile.Id;
                choice.Label = profile.AppName + ".exe · " + profile.Name + " · " + profile.Summary;
                choices.Add(choice);
                if (string.Equals(profile.Id, selectedId, StringComparison.OrdinalIgnoreCase))
                {
                    selected = choice;
                }
            }
            DefaultProfileList.ItemsSource = choices;
            DefaultProfileList.SelectedItem = selected;
        }

        // ── Hotkey capture ────────────────────────────────────────────────────

        private void HotkeyBox_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _capturing = true;
            HotkeyBox.Focus();
            HotkeyBoxText.Text = "Press the shortcut now...";
            HotkeyHintText.Text = "Holding Ctrl, Alt, Shift or Win plus any other key sets the shortcut.";
        }

        private void HotkeyBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (!_capturing)
            {
                return;
            }
            e.Handled = true;
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Escape)
            {
                _capturing = false;
                UpdateHotkeyBox();
                HotkeyHintText.Text = "Capture cancelled.";
                return;
            }
            if (IsModifierKey(key))
            {
                return;
            }

            uint modifiers = 0;
            ModifierKeys current = Keyboard.Modifiers;
            if ((current & ModifierKeys.Control) != 0)
            {
                modifiers |= HotkeyModifiers.Control;
            }
            if ((current & ModifierKeys.Alt) != 0)
            {
                modifiers |= HotkeyModifiers.Alt;
            }
            if ((current & ModifierKeys.Shift) != 0)
            {
                modifiers |= HotkeyModifiers.Shift;
            }
            if ((current & ModifierKeys.Windows) != 0)
            {
                modifiers |= HotkeyModifiers.Windows;
            }
            if (modifiers == 0)
            {
                HotkeyHintText.Text = "The shortcut needs at least one modifier (Ctrl, Alt, Shift or Win).";
                return;
            }

            int virtualKey = KeyInterop.VirtualKeyFromKey(key);
            if (virtualKey <= 0)
            {
                return;
            }

            _hotkey.Modifiers = modifiers;
            _hotkey.VirtualKey = virtualKey;
            _capturing = false;
            UpdateHotkeyBox();
            HotkeyHintText.Text = "Shortcut captured. It is registered when you press Save.";
        }

        private static bool IsModifierKey(Key key)
        {
            return key == Key.LeftCtrl || key == Key.RightCtrl ||
                   key == Key.LeftAlt || key == Key.RightAlt ||
                   key == Key.LeftShift || key == Key.RightShift ||
                   key == Key.LWin || key == Key.RWin ||
                   key == Key.System || key == Key.None;
        }

        private void UpdateHotkeyBox()
        {
            HotkeyBoxText.Text = HotkeyService.Describe(_hotkey);
        }

        private void ResetHotkeyButton_Click(object sender, RoutedEventArgs e)
        {
            _capturing = false;
            _hotkey = new HotkeyBinding();
            UpdateHotkeyBox();
            HotkeyHintText.Text = "Reset to Ctrl+Alt+T.";
        }

        // ── Toolkit folder ────────────────────────────────────────────────────

        private void BrowseToolkitButton_Click(object sender, RoutedEventArgs e)
        {
            Microsoft.Win32.OpenFolderDialog dialog = new Microsoft.Win32.OpenFolderDialog();
            dialog.Title = "Select the folder that contains TDP_UV_MENU_FAST.bat";
            dialog.Multiselect = false;
            if (DirectoryExists(App.Instance.Paths.Root))
            {
                dialog.InitialDirectory = App.Instance.Paths.Root;
            }
            bool? accepted = dialog.ShowDialog(this);
            if (accepted != true)
            {
                return;
            }
            _toolkitRoot = dialog.FolderName;
            ToolkitRootBox.Text = _toolkitRoot;
            UpdateToolkitHint();
        }

        private void AutoDetectToolkitButton_Click(object sender, RoutedEventArgs e)
        {
            _toolkitRoot = string.Empty;
            ToolkitRootBox.Text = ToolkitPaths.Detect(string.Empty);
            UpdateToolkitHint();
        }

        private void UpdateToolkitHint()
        {
            string resolved = _toolkitRoot.Length == 0 ? ToolkitPaths.Detect(string.Empty) : _toolkitRoot;
            if (ToolkitPaths.IsToolkitFolder(resolved))
            {
                ToolkitHintText.Text = _toolkitRoot.Length == 0
                    ? "Auto-detected, and _files\\_amd\\ryzenadj.exe is there."
                    : "Folder accepted: _files\\_amd\\ryzenadj.exe is there.";
                return;
            }
            ToolkitHintText.Text = "That folder does not contain _files\\_amd\\ryzenadj.exe, so applying profiles would fail.";
        }

        private static bool DirectoryExists(string path)
        {
            try
            {
                return !string.IsNullOrEmpty(path) && System.IO.Directory.Exists(path);
            }
            catch (Exception)
            {
                return false;
            }
        }

        // ── Save ──────────────────────────────────────────────────────────────

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            AppSettings settings = App.Instance.Settings;
            AppSettings updated = new AppSettings();
            updated.Version = 1;
            updated.ToolkitRoot = _toolkitRoot;
            updated.OverlayHotkey = _hotkey.Copy();
            updated.StartWithWindows = StartWithWindowsBox.IsChecked == true;
            updated.StartInTray = StartInTrayBox.IsChecked == true;
            updated.CloseToTray = CloseToTrayBox.IsChecked == true;
            updated.AutoSwitchProfiles = AutoSwitchBox.IsChecked == true;
            updated.SetPickedProfileAsAppDefault = SetAppDefaultBox.IsChecked == true;
            ProfileChoice? choice = DefaultProfileList.SelectedItem as ProfileChoice;
            updated.DefaultProfileId = choice == null ? string.Empty : choice.Id;
            foreach (KeyValuePair<string, string> pair in settings.AppDefaultProfileIds)
            {
                updated.AppDefaultProfileIds[pair.Key] = pair.Value;
            }

            App.Instance.SaveSettings(updated, true);
            DialogResult = true;
        }
    }
}
