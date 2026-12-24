using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using TdpOverlay.Models;
using TdpOverlay.Services;

namespace TdpOverlay
{
    public partial class App : Application
    {
        private const string InstanceMutexName = @"Local\TdpOverlaySingleInstance";
        private const string ShowEventName = @"Local\TdpOverlayShow";

        private readonly SettingsStore _settingsStore = new SettingsStore();
        private readonly SemaphoreSlim _applyGate = new SemaphoreSlim(1, 1);
        private Mutex? _instanceMutex;
        private EventWaitHandle? _showEvent;
        private Thread? _showListener;
        private MainWindow? _mainWindow;
        private OverlayWindow? _overlayWindow;
        private DispatcherTimer? _statusTimer;
        private bool _statusRefreshing;
        private bool _exiting;
        /// <summary>Application the settings currently in effect were applied for (empty = machine default or manual only).</summary>
        private string _appliedProfileAppKey = string.Empty;

        private int _appliedProfileProcessId;
        private string _busyReason = string.Empty;

        public static App Instance
        {
            get { return (App)Current; }
        }

        public AppSettings Settings { get; private set; } = new AppSettings();

        public ToolkitPaths Paths { get; private set; } = new ToolkitPaths(string.Empty);

        public ProfileStore Profiles { get; private set; } = null!;

        public TdpApplyService Applier { get; private set; } = null!;

        public HardwareStatusService HardwareStatusReader { get; private set; } = null!;

        public ForegroundMonitor Monitor { get; private set; } = null!;

        public HotkeyService Hotkeys { get; private set; } = null!;

        public TrayService Tray { get; private set; } = null!;

        public AutostartService Autostart { get; } = new AutostartService();

        public HardwareStatus LastStatus { get; private set; } = new HardwareStatus();

        public ApplyOutcome? LastOutcome { get; private set; }

        public string HotkeyStatus { get; private set; } = string.Empty;

        public string StatusText { get; private set; } = "Ready.";

        public bool StatusIsError { get; private set; }

        public bool IsBusy
        {
            get { return _busyReason.Length > 0; }
        }

        public bool IsExiting
        {
            get { return _exiting; }
        }

        /// <summary>Raised after the read-back values were refreshed.</summary>
        public event Action? StatusUpdated;

        /// <summary>Raised when an apply run finished (LastOutcome holds the result).</summary>
        public event Action? ApplyCompleted;

        /// <summary>Raised when the profile database was (re)loaded or changed.</summary>
        public event Action? ProfilesChanged;

        public event Action? SettingsChanged;

        public event Action? ForegroundChanged;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            AppLog.Rotate();

            bool forceShow = false;
            bool forceTray = false;
            string[] arguments = e.Args ?? new string[0];
            foreach (string argument in arguments)
            {
                if (string.Equals(argument, "--show", StringComparison.OrdinalIgnoreCase))
                {
                    forceShow = true;
                }
                if (string.Equals(argument, "--tray", StringComparison.OrdinalIgnoreCase))
                {
                    forceTray = true;
                }
            }

            if (!TakeSingleInstance())
            {
                Shutdown();
                return;
            }

            Settings = _settingsStore.Load();
            BuildServices();

            // The decision is named after what it does: --show wins, otherwise the saved setting
            // (and a legacy --tray switch) keeps the window hidden.
            bool startHidden = forceTray || (Settings.StartInTray && !forceShow);
            if (forceShow)
            {
                startHidden = false;
            }
            AppLog.Info("Started. Toolkit folder: " + Paths.Root + "; started hidden: " + startHidden +
                        " (setting " + Settings.StartInTray + ", --tray " + forceTray + ", --show " + forceShow + ")");

            Hotkeys = new HotkeyService();
            Hotkeys.Pressed += OnHotkeyPressed;
            ApplyHotkey();

            Tray = new TrayService();
            Tray.ShowWindowRequested += delegate { Dispatcher.BeginInvoke(new Action(ShowMainWindow)); };
            Tray.ShowOverlayRequested += delegate { Dispatcher.BeginInvoke(new Action(ShowOverlay)); };
            Tray.ApplyDefaultProfileRequested += delegate { Dispatcher.BeginInvoke(new Action(ApplyDefaultProfileFromTray)); };
            Tray.LaunchMenuRequested += delegate { Dispatcher.BeginInvoke(new Action(LaunchToolkitMenu)); };
            Tray.SettingsRequested += delegate { Dispatcher.BeginInvoke(new Action(ShowSettings)); };
            Tray.ExitRequested += delegate { Dispatcher.BeginInvoke(new Action(ShutdownApplication)); };

            Monitor = new ForegroundMonitor();
            Monitor.ForegroundChanged += OnForegroundChanged;
            Monitor.ApplicationClosed += OnApplicationClosed;
            Monitor.Start();

            _statusTimer = new DispatcherTimer();
            _statusTimer.Interval = TimeSpan.FromSeconds(5);
            _statusTimer.Tick += OnStatusTimerTick;
            _statusTimer.Start();

            bool startWithWindows = Settings.StartWithWindows;
            Task.Run(delegate
            {
                Autostart.Apply(startWithWindows, out string message);
                if (!string.IsNullOrEmpty(message))
                {
                    AppLog.Info("Autostart: " + message);
                }
            });

            if (!startHidden)
            {
                ShowMainWindow();
            }
            RefreshStatusAsync();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            _exiting = true;
            try
            {
                _statusTimer?.Stop();
                _showEvent?.Dispose();
                _instanceMutex?.ReleaseMutex();
                _instanceMutex?.Dispose();
            }
            catch (Exception exception)
            {
                AppLog.Error("Shutdown cleanup reported a problem.", exception);
            }
            base.OnExit(e);
        }

        private bool TakeSingleInstance()
        {
            try
            {
                bool createdNew;
                _instanceMutex = new Mutex(true, InstanceMutexName, out createdNew);
                if (!createdNew)
                {
                    try
                    {
                        using (EventWaitHandle existing = EventWaitHandle.OpenExisting(ShowEventName))
                        {
                            existing.Set();
                        }
                    }
                    catch (Exception exception)
                    {
                        AppLog.Warn("The running instance could not be asked to show its window: " + exception.Message);
                    }
                    return false;
                }
                _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
                _showListener = new Thread(ListenForShowRequests);
                _showListener.IsBackground = true;
                _showListener.Name = "TdpOverlayShowListener";
                _showListener.Start();
                return true;
            }
            catch (Exception exception)
            {
                AppLog.Error("The single-instance check failed; continuing without it.", exception);
                return true;
            }
        }

        private void ListenForShowRequests()
        {
            while (!_exiting)
            {
                try
                {
                    EventWaitHandle? handle = _showEvent;
                    if (handle == null)
                    {
                        return;
                    }
                    if (handle.WaitOne(500))
                    {
                        Dispatcher.BeginInvoke(new Action(ShowMainWindow));
                    }
                }
                catch (Exception)
                {
                    return;
                }
            }
        }

        private void BuildServices()
        {
            string root = ToolkitPaths.Detect(Settings.ToolkitRoot);
            Paths = new ToolkitPaths(root);
            Profiles = new ProfileStore(Paths);
            Profiles.Load();
            Applier = new TdpApplyService(Paths, Profiles);
            HardwareStatusReader = new HardwareStatusService(Paths);
            AppLog.Info("Profile database: " + Profiles.Snapshot().Count + " profile(s) from " + Paths.ProfileStore);
            if (Profiles.Notice.Length > 0)
            {
                AppLog.Warn(Profiles.Notice);
            }
            if (!Paths.IsValid)
            {
                AppLog.Warn("The toolkit folder is not usable (ryzenadj.exe missing): " + Paths.Root);
            }
        }

        public void ReloadProfiles()
        {
            Profiles.Load();
            ProfilesChanged?.Invoke();
        }

        public void ReloadToolkit()
        {
            BuildServices();
            ProfilesChanged?.Invoke();
            RefreshStatusAsync();
        }

        public void ApplyHotkey()
        {
            string error;
            if (Hotkeys.Register(Settings.OverlayHotkey.Modifiers, Settings.OverlayHotkey.VirtualKey, out error))
            {
                HotkeyStatus = "Overlay shortcut: " + HotkeyService.Describe(Settings.OverlayHotkey);
            }
            else
            {
                HotkeyStatus = "Overlay shortcut unavailable: " + error;
            }
            SettingsChanged?.Invoke();
        }

        /// <summary>
        /// Records that the "still running in the notification area" balloon has been shown and writes
        /// it to disk right away, so it stays shown-once across closing and relaunching the app.
        /// Deliberately does not go through SaveSettings: nothing about the hotkey or the logon task
        /// changes here, and re-registering those would spawn a schtasks call for a boolean.
        /// </summary>
        public void MarkTrayBalloonShown()
        {
            if (Settings.TrayBalloonShown)
            {
                return;
            }
            Settings.TrayBalloonShown = true;
            try
            {
                _settingsStore.Save(Settings);
            }
            catch (Exception exception)
            {
                AppLog.Error("The notification tip flag could not be saved.", exception);
            }
        }

        public void SaveSettings(AppSettings updated, bool updateAutostart)
        {
            string previousRoot = Settings.ToolkitRoot;
            Settings = SettingsStore.Sanitize(updated);
            try
            {
                _settingsStore.Save(Settings);
            }
            catch (Exception exception)
            {
                AppLog.Error("The settings file could not be saved.", exception);
                PublishStatus("The settings file could not be saved: " + exception.Message, true);
            }

            ApplyHotkey();

            if (updateAutostart)
            {
                bool startWithWindows = Settings.StartWithWindows;
                Task.Run(delegate
                {
                    Autostart.Apply(startWithWindows, out string message);
                    Dispatcher.BeginInvoke(new Action(delegate { PublishStatus(message, false); }));
                });
            }

            if (!string.Equals(previousRoot, Settings.ToolkitRoot, StringComparison.OrdinalIgnoreCase))
            {
                ReloadToolkit();
            }
            SettingsChanged?.Invoke();
        }

        public void PublishStatus(string text, bool isError)
        {
            StatusText = text;
            StatusIsError = isError;
            AppLog.Info((isError ? "Status (error): " : "Status: ") + text);
            StatusUpdated?.Invoke();
        }

        private void SetBusy(string reason)
        {
            _busyReason = reason;
            if (reason.Length > 0)
            {
                PublishStatus(reason, false);
            }
        }

        // ── Windows ──────────────────────────────────────────────────────────────

        public void ShowMainWindow()
        {
            if (_mainWindow == null || !_mainWindow.IsLoaded)
            {
                _mainWindow = new MainWindow();
                MainWindow = _mainWindow;
            }
            _mainWindow.Show();
            if (_mainWindow.WindowState == WindowState.Minimized)
            {
                _mainWindow.WindowState = WindowState.Normal;
            }
            _mainWindow.Activate();
            RefreshStatusAsync();
        }

        public void ShowOverlay()
        {
            OverlayWindow? existing = _overlayWindow;
            if (existing != null && existing.IsLoaded)
            {
                existing.RefreshSlots();
                existing.Activate();
                return;
            }
            OverlayWindow overlay = new OverlayWindow();
            _overlayWindow = overlay;
            overlay.Closed += delegate { _overlayWindow = null; };
            overlay.Show();
        }

        public void ShowSettings()
        {
            try
            {
                SettingsWindow window = new SettingsWindow();
                window.Owner = _mainWindow != null && _mainWindow.IsLoaded ? _mainWindow : null;
                window.ShowDialog();
            }
            catch (Exception exception)
            {
                AppLog.Error("The settings window could not be opened.", exception);
                MessageBox.Show("The settings window could not be opened: " + exception.Message, "TDP Overlay");
            }
        }

        public void LaunchToolkitMenu()
        {
            try
            {
                if (!System.IO.File.Exists(Paths.UvMenuBat))
                {
                    PublishStatus("TDP_UV_MENU_FAST.bat was not found in " + Paths.Root, true);
                    return;
                }
                System.Diagnostics.ProcessStartInfo info = new System.Diagnostics.ProcessStartInfo();
                info.FileName = Paths.UvMenuBat;
                info.WorkingDirectory = Paths.Root;
                info.UseShellExecute = true;
                System.Diagnostics.Process.Start(info);
                PublishStatus("Opened TDP_UV_MENU_FAST.bat.", false);
            }
            catch (Exception exception)
            {
                AppLog.Error("TDP_UV_MENU_FAST.bat could not be started.", exception);
                PublishStatus("TDP_UV_MENU_FAST.bat could not be started: " + exception.Message, true);
            }
        }

        public void ShutdownApplication()
        {
            if (_exiting)
            {
                return;
            }
            _exiting = true;
            AppLog.Info("Exit requested.");
            try
            {
                _statusTimer?.Stop();
                Monitor.Stop();
                Monitor.Dispose();
                Hotkeys.Dispose();
                Tray.Dispose();
                _mainWindow?.ForceClose();
                _overlayWindow?.ForceClose();
            }
            catch (Exception exception)
            {
                AppLog.Error("Stopping background services reported a problem.", exception);
            }
            Shutdown();
        }

        // ── Applying ─────────────────────────────────────────────────────────────

        /// <summary>
        /// Applies a profile. <paramref name="targetApp"/> is the application the profile is being
        /// applied for (auto switching and overlay picks know it); pass null for a machine default so
        /// the "app whose settings are in effect" state is cleared.
        /// </summary>
        public async Task<ApplyOutcome?> ApplyProfileAsync(TdpProfile profile, string reason, bool notify, ForegroundApp? targetApp)
        {
            // Recorded before the apply runs: the app can exit while the helpers are still working,
            // and the exit handler has to know that these settings belonged to it.
            MarkAppliedApp(targetApp);
            await _applyGate.WaitAsync();
            try
            {
                SetBusy("Applying " + profile.Name + " (" + reason + ")...");
                TdpProfile working = profile.Copy();
                ApplyOutcome outcome = await Task.Run(delegate { return Applier.ApplyProfile(working); });
                return FinishApply(outcome, reason, notify);
            }
            catch (Exception exception)
            {
                AppLog.Error("The profile could not be applied.", exception);
                PublishStatus("Apply failed: " + exception.Message, true);
                return null;
            }
            finally
            {
                _busyReason = string.Empty;
                _applyGate.Release();
            }
        }

        public async Task<ApplyOutcome?> ApplyManualAsync(int tdpWatts, int cpuMegahertz, int gpuMegahertz, bool notify)
        {
            // Manual values are not a profile, but they are still tuned for whatever app is in front,
            // so closing that app goes back to the focused app's profile or the machine default.
            MarkAppliedApp(Monitor == null ? null : Monitor.Current);
            await _applyGate.WaitAsync();
            try
            {
                SetBusy("Applying manual values: " + tdpWatts + " W / " + cpuMegahertz + " MHz / " + gpuMegahertz + " MHz...");
                ApplyOutcome outcome = await Task.Run(delegate
                {
                    return Applier.ApplyValues(tdpWatts, cpuMegahertz, gpuMegahertz);
                });
                return FinishApply(outcome, "manual", notify);
            }
            catch (Exception exception)
            {
                AppLog.Error("The manual values could not be applied.", exception);
                PublishStatus("Apply failed: " + exception.Message, true);
                return null;
            }
            finally
            {
                _busyReason = string.Empty;
                _applyGate.Release();
            }
        }

        private ApplyOutcome FinishApply(ApplyOutcome outcome, string reason, bool notify)
        {
            LastOutcome = outcome;
            AppLog.Info("Apply (" + reason + "): " + outcome.Summary + " " + outcome.Detail);
            string status = outcome.Summary;
            if (!outcome.Success && outcome.Detail.Length > 0)
            {
                status += " " + outcome.Detail;
            }
            PublishStatus(status, !outcome.Success);
            if (notify)
            {
                Tray.ShowBalloon(outcome.Success ? "TDP Overlay" : "TDP Overlay - apply failed", outcome.Summary);
            }
            ApplyCompleted?.Invoke();
            RefreshStatusAsync();
            return outcome;
        }

        public void RefreshStatusAsync()
        {
            if (_statusRefreshing)
            {
                return;
            }
            _statusRefreshing = true;
            Task.Run(delegate
            {
                HardwareStatus status;
                try
                {
                    status = HardwareStatusReader.Read();
                }
                catch (Exception exception)
                {
                    AppLog.Error("The current settings could not be read back.", exception);
                    _statusRefreshing = false;
                    return;
                }
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    LastStatus = status;
                    _statusRefreshing = false;
                    StatusUpdated?.Invoke();
                }));
            });
        }

        /// <summary>
        /// Reads what the machine has applied right now instead of waiting for the periodic refresh.
        /// Used by "save current settings as a profile", which must not save a stale reading.
        /// </summary>
        public async Task<HardwareStatus> ReadStatusNowAsync()
        {
            HardwareStatus status = await Task.Run(delegate { return HardwareStatusReader.Read(); });
            LastStatus = status;
            StatusUpdated?.Invoke();
            return status;
        }

        private void OnStatusTimerTick(object? sender, EventArgs e)
        {
            if (_exiting || IsBusy)
            {
                return;
            }
            bool anyVisible = (_mainWindow != null && _mainWindow.IsVisible) ||
                              (_overlayWindow != null && _overlayWindow.IsVisible);
            if (anyVisible)
            {
                RefreshStatusAsync();
            }
        }

        // ── Foreground monitoring and automatic switching ─────────────────────────

        private void OnHotkeyPressed()
        {
            Dispatcher.BeginInvoke(new Action(ShowOverlay));
        }

        private void OnForegroundChanged(ForegroundApp app)
        {
            ForegroundChanged?.Invoke();

            if (!Settings.AutoSwitchProfiles)
            {
                return;
            }
            // Already in effect for this app - no need to apply the same profile again. Note that an
            // app without a default profile deliberately leaves the state alone: the settings stay
            // whatever they were, and closing that app later is what restores the machine default.
            if (string.Equals(_appliedProfileAppKey, app.AppKey, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            string profileId = ResolveAppDefaultProfileId(app.AppKey);
            if (profileId.Length == 0)
            {
                return;
            }
            TdpProfile? profile = Profiles.Find(profileId);
            if (profile == null)
            {
                return;
            }
            _ = ApplyProfileAsync(profile, "auto for " + app.DisplayName, false, app);
        }

        /// <summary>
        /// A watched application's process has exited. If that was the app the current settings were
        /// applied for, hand the machine back to the app that now has the foreground - its own default
        /// profile if it has one, otherwise the machine default.
        /// </summary>
        private void OnApplicationClosed(ForegroundApp closed)
        {
            ForegroundChanged?.Invoke();

            if (!string.Equals(_appliedProfileAppKey, closed.AppKey, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            if (_appliedProfileProcessId != 0 && closed.ProcessId != 0 && _appliedProfileProcessId != closed.ProcessId)
            {
                return;
            }
            ClearAppliedApp();

            if (!Settings.AutoSwitchProfiles)
            {
                return;
            }
            ForegroundApp? current = Monitor.Current;
            if (current != null && ResolveAppDefaultProfileId(current.AppKey).Length > 0)
            {
                // Whatever took the foreground has its own default profile and the foreground handler
                // applies it; applying the machine default here as well would fight with that.
                return;
            }
            ApplyMachineDefault("default after " + closed.DisplayName + " closed");
        }

        /// <summary>Applies the machine default profile when one is stored. Nothing happens without one.</summary>
        private void ApplyMachineDefault(string reason)
        {
            if (string.IsNullOrEmpty(Settings.DefaultProfileId))
            {
                return;
            }
            TdpProfile? profile = Profiles.Find(Settings.DefaultProfileId);
            if (profile == null)
            {
                return;
            }
            _ = ApplyProfileAsync(profile, reason, false, null);
        }

        /// <summary>Remembers which application the settings in effect belong to and watches it for exit.</summary>
        private void MarkAppliedApp(ForegroundApp? app)
        {
            if (app == null || app.ProcessId <= 0 || string.IsNullOrEmpty(app.AppKey))
            {
                ClearAppliedApp();
                return;
            }
            _appliedProfileAppKey = app.AppKey;
            _appliedProfileProcessId = app.ProcessId;
            Monitor.WatchApplication(app);
        }

        private void ClearAppliedApp()
        {
            _appliedProfileAppKey = string.Empty;
            _appliedProfileProcessId = 0;
        }

        public string ResolveAppDefaultProfileId(string appKey)
        {
            string? id = LookupAppDefaultProfileId(appKey);
            if (id != null)
            {
                return id;
            }
            // A profile stored without a path matches by executable name only, so an app whose
            // default was recorded that way still resolves when we only know name plus path.
            int separator = appKey.IndexOf('|');
            string nameOnlyKey = separator < 0 ? appKey : appKey.Substring(0, separator) + "|";
            id = LookupAppDefaultProfileId(nameOnlyKey);
            return id ?? string.Empty;
        }

        private string? LookupAppDefaultProfileId(string appKey)
        {
            string? id;
            if (!Settings.AppDefaultProfileIds.TryGetValue(appKey, out id))
            {
                return null;
            }
            if (string.IsNullOrEmpty(id))
            {
                return null;
            }
            return Profiles.Find(id) == null ? null : id;
        }

        public void SetAppDefaultProfile(string appKey, string profileId)
        {
            if (string.IsNullOrEmpty(appKey))
            {
                return;
            }
            if (string.IsNullOrEmpty(profileId))
            {
                Settings.AppDefaultProfileIds.Remove(appKey);
            }
            else
            {
                Settings.AppDefaultProfileIds[appKey] = profileId;
            }
            SaveSettings(Settings, false);
        }

        private void ApplyDefaultProfileFromTray()
        {
            if (string.IsNullOrEmpty(Settings.DefaultProfileId))
            {
                PublishStatus("No default profile is set. Pick one in Settings.", true);
                return;
            }
            TdpProfile? profile = Profiles.Find(Settings.DefaultProfileId);
            if (profile == null)
            {
                PublishStatus("The default profile no longer exists.", true);
                return;
            }
            _ = ApplyProfileAsync(profile, "default profile from the tray menu", true, null);
        }
    }
}
