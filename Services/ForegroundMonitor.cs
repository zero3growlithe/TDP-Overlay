using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Windows.Threading;
using TdpOverlay.Models;

namespace TdpOverlay.Services
{
    /// <summary>
    /// Watches the foreground window once per second: which application owns it, whether it
    /// covers its monitor (a fullscreen app) and when a watched application has exited.
    /// Watched applications are every fullscreen app that comes to the front plus any app the
    /// user applied a profile for (see WatchApplication), so closing a game - or any tuned app -
    /// is noticed even if focus had already moved elsewhere.
    /// The most recent foreground application that is not this process is kept in Current, so
    /// the overlay still knows the game after the user opens this app's own window.
    /// </summary>
    public sealed class ForegroundMonitor : IDisposable
    {
        private readonly DispatcherTimer _timer;
        private readonly uint _ownProcessId;
        private readonly Dictionary<int, ForegroundApp> _watched = new Dictionary<int, ForegroundApp>();

        public ForegroundMonitor()
        {
            _ownProcessId = (uint)Process.GetCurrentProcess().Id;
            _timer = new DispatcherTimer();
            _timer.Interval = TimeSpan.FromSeconds(1);
            _timer.Tick += OnTick;
        }

        /// <summary>Most recent foreground application that is not this app.</summary>
        public ForegroundApp? Current { get; private set; }

        public event Action<ForegroundApp>? ForegroundChanged;

        /// <summary>Raised once when a watched application's process has exited.</summary>
        public event Action<ForegroundApp>? ApplicationClosed;

        /// <summary>
        /// Starts watching an application so that its exit is reported. Fullscreen apps are watched
        /// automatically; everything else is watched once a profile has been applied for it.
        /// </summary>
        public void WatchApplication(ForegroundApp? app)
        {
            if (app == null || app.ProcessId <= 0 || string.IsNullOrEmpty(app.AppKey))
            {
                return;
            }
            ForegroundApp? existing;
            if (_watched.TryGetValue(app.ProcessId, out existing) && existing != null)
            {
                existing.IsFullscreen = existing.IsFullscreen || app.IsFullscreen;
                existing.WindowTitle = app.WindowTitle;
                return;
            }
            ForegroundApp copy = new ForegroundApp();
            copy.AppName = app.AppName;
            copy.AppPath = app.AppPath;
            copy.ProcessId = app.ProcessId;
            copy.WindowTitle = app.WindowTitle;
            copy.IsFullscreen = app.IsFullscreen;
            _watched[app.ProcessId] = copy;
        }

        public void Start()
        {
            _timer.Start();
            Poll();
        }

        public void Stop()
        {
            _timer.Stop();
        }

        public void Dispose()
        {
            _timer.Stop();
            _timer.Tick -= OnTick;
        }

        private void OnTick(object? sender, EventArgs e)
        {
            Poll();
        }

        private void Poll()
        {
            try
            {
                IntPtr window = NativeMethods.GetForegroundWindow();
                if (window != IntPtr.Zero)
                {
                    InspectForegroundWindow(window);
                }
                CheckWatchedApplications();
            }
            catch (Exception exception)
            {
                AppLog.Error("The foreground window could not be inspected.", exception);
            }
        }

        private void InspectForegroundWindow(IntPtr window)
        {
            uint processId = 0;
            NativeMethods.GetWindowThreadProcessId(window, out processId);
            if (processId == 0 || processId == _ownProcessId)
            {
                return;
            }

            if (IsDesktopShellWindow(window))
            {
                return;
            }

            string processName = string.Empty;
            string processPath = string.Empty;
            string windowTitle = string.Empty;
            try
            {
                using (Process process = Process.GetProcessById((int)processId))
                {
                    processName = process.ProcessName;
                    windowTitle = process.MainWindowTitle ?? string.Empty;
                    try
                    {
                        processPath = process.MainModule == null ? string.Empty : (process.MainModule.FileName ?? string.Empty);
                    }
                    catch (Exception)
                    {
                        processPath = string.Empty;
                    }
                }
            }
            catch (Exception)
            {
                // A process that exited between the two calls, or one we may not open.
                return;
            }

            if (string.IsNullOrEmpty(processName))
            {
                return;
            }

            bool fullscreen = IsFullscreenWindow(window);
            string key = AppKeys.For(processName, processPath);

            ForegroundApp? current = Current;
            if (current == null || !string.Equals(current.AppKey, key, StringComparison.OrdinalIgnoreCase))
            {
                ForegroundApp detected = new ForegroundApp();
                detected.AppName = processName;
                detected.AppPath = processPath;
                detected.ProcessId = (int)processId;
                detected.WindowTitle = windowTitle;
                detected.IsFullscreen = fullscreen;
                Current = detected;
                if (fullscreen)
                {
                    WatchApplication(detected);
                }
                ForegroundChanged?.Invoke(detected);
                return;
            }

            current.IsFullscreen = fullscreen;
            current.WindowTitle = windowTitle;
            if (fullscreen)
            {
                WatchApplication(current);
            }
        }

        private void CheckWatchedApplications()
        {
            if (_watched.Count == 0)
            {
                return;
            }
            List<ForegroundApp> exited = new List<ForegroundApp>();
            foreach (KeyValuePair<int, ForegroundApp> pair in _watched)
            {
                if (!IsProcessAlive(pair.Key))
                {
                    exited.Add(pair.Value);
                }
            }
            foreach (ForegroundApp closed in exited)
            {
                _watched.Remove(closed.ProcessId);
                if (Current != null && string.Equals(Current.AppKey, closed.AppKey, StringComparison.OrdinalIgnoreCase))
                {
                    Current = null;
                }
                ApplicationClosed?.Invoke(closed);
            }
        }

        private static bool IsProcessAlive(int processId)
        {
            if (processId <= 0)
            {
                return false;
            }
            try
            {
                using (Process process = Process.GetProcessById(processId))
                {
                    return !process.HasExited;
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool IsDesktopShellWindow(IntPtr window)
        {
            StringBuilder className = new StringBuilder(256);
            int length = NativeMethods.GetClassName(window, className, className.Capacity);
            if (length <= 0)
            {
                return false;
            }
            string name = className.ToString();
            return string.Equals(name, "Progman", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(name, "WorkerW", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(name, "Shell_TrayWnd", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(name, "Windows.UI.Core.CoreWindow", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsFullscreenWindow(IntPtr window)
        {
            if (!NativeMethods.IsWindowVisible(window))
            {
                return false;
            }
            NativeRect windowRect;
            if (!NativeMethods.GetWindowRect(window, out windowRect))
            {
                return false;
            }
            IntPtr monitor = NativeMethods.MonitorFromWindow(window, NativeMethods.MonitorDefaultToNearest);
            if (monitor == IntPtr.Zero)
            {
                return false;
            }
            NativeMonitorInfo info = new NativeMonitorInfo();
            info.Size = System.Runtime.InteropServices.Marshal.SizeOf(typeof(NativeMonitorInfo));
            if (!NativeMethods.GetMonitorInfo(monitor, ref info))
            {
                return false;
            }
            const int tolerance = 2;
            bool coversMonitor = Math.Abs(windowRect.Left - info.Monitor.Left) <= tolerance &&
                                 Math.Abs(windowRect.Top - info.Monitor.Top) <= tolerance &&
                                 Math.Abs(windowRect.Right - info.Monitor.Right) <= tolerance &&
                                 Math.Abs(windowRect.Bottom - info.Monitor.Bottom) <= tolerance;
            return coversMonitor;
        }
    }
}
