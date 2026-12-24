using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using WpfApplication = System.Windows.Application;

namespace TdpOverlay.Services
{
    /// <summary>
    /// Tray icon. A WinForms NotifyIcon needs a real WinForms message pump, so it lives on its
    /// own STA thread with its own ApplicationContext; the WPF side only raises requests.
    /// </summary>
    public sealed class TrayService : IDisposable
    {
        private readonly ManualResetEventSlim _ready = new ManualResetEventSlim(false);
        private readonly Thread _thread;
        private NotifyIcon? _icon;
        private ContextMenuStrip? _menu;
        private System.Windows.Forms.Timer? _exitTimer;
        private volatile bool _exitRequested;
        private volatile bool _balloonPending;
        private string _balloonTitle = string.Empty;
        private string _balloonText = string.Empty;
        private bool _disposed;

        public TrayService()
        {
            _thread = new Thread(RunTrayThread);
            _thread.IsBackground = true;
            _thread.Name = "TdpOverlayTray";
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
            if (!_ready.Wait(TimeSpan.FromSeconds(5)))
            {
                AppLog.Warn("The tray icon thread did not report readiness within five seconds.");
            }
        }

        public event Action? ShowWindowRequested;

        public event Action? ShowOverlayRequested;

        public event Action? ApplyDefaultProfileRequested;

        public event Action? LaunchMenuRequested;

        public event Action? SettingsRequested;

        public event Action? ExitRequested;

        private void RunTrayThread()
        {
            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                _menu = new ContextMenuStrip();
                _menu.BackColor = Color.FromArgb(0x1B, 0x20, 0x29);
                _menu.ForeColor = Color.FromArgb(0xE8, 0xEC, 0xF2);
                _menu.Renderer = new ToolStripProfessionalRenderer(new DarkColorTable());
                _menu.ShowImageMargin = false;

                _menu.Items.Add(BuildItem("Open TDP Overlay", delegate { ShowOverlayRequested?.Invoke(); }));
                _menu.Items.Add(BuildItem("Show window", delegate { ShowWindowRequested?.Invoke(); }));
                _menu.Items.Add(BuildItem("Apply default profile", delegate { ApplyDefaultProfileRequested?.Invoke(); }));
                _menu.Items.Add(BuildItem("Open TDP_UV_MENU_FAST.bat", delegate { LaunchMenuRequested?.Invoke(); }));
                _menu.Items.Add(new ToolStripSeparator());
                _menu.Items.Add(BuildItem("Settings...", delegate { SettingsRequested?.Invoke(); }));
                _menu.Items.Add(BuildItem("Exit", delegate { ExitRequested?.Invoke(); }));

                _icon = new NotifyIcon();
                _icon.Icon = LoadIcon();
                _icon.Text = "TDP Overlay";
                _icon.ContextMenuStrip = _menu;
                _icon.Visible = true;
                _icon.DoubleClick += delegate { ShowWindowRequested?.Invoke(); };
                AppLog.Info("Tray icon created and visible.");

                _exitTimer = new System.Windows.Forms.Timer();
                _exitTimer.Interval = 100;
                _exitTimer.Tick += OnExitTimerTick;
                _exitTimer.Start();

                _ready.Set();
                Application.Run(new ApplicationContext());
            }
            catch (Exception exception)
            {
                AppLog.Error("The tray icon thread stopped unexpectedly.", exception);
                _ready.Set();
            }
        }

        private ToolStripMenuItem BuildItem(string text, EventHandler handler)
        {
            ToolStripMenuItem item = new ToolStripMenuItem(text);
            item.BackColor = Color.FromArgb(0x1B, 0x20, 0x29);
            item.ForeColor = Color.FromArgb(0xE8, 0xEC, 0xF2);
            item.Click += handler;
            return item;
        }

        private void OnExitTimerTick(object? sender, EventArgs e)
        {
            if (_balloonPending)
            {
                _balloonPending = false;
                try
                {
                    _icon?.ShowBalloonTip(4000, _balloonTitle, _balloonText, ToolTipIcon.Info);
                }
                catch (Exception exception)
                {
                    AppLog.Error("The tray balloon could not be shown.", exception);
                }
            }
            if (!_exitRequested)
            {
                return;
            }
            _exitTimer?.Stop();
            try
            {
                if (_icon != null)
                {
                    _icon.Visible = false;
                    _icon.Dispose();
                    _icon = null;
                }
                _menu?.Dispose();
                _menu = null;
            }
            catch (Exception exception)
            {
                AppLog.Error("The tray icon could not be removed cleanly.", exception);
            }
            Application.ExitThread();
        }

        private static Icon LoadIcon()
        {
            try
            {
                System.Windows.Resources.StreamResourceInfo? resource =
                    WpfApplication.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico", UriKind.Absolute));
                if (resource != null && resource.Stream != null)
                {
                    using (Stream stream = resource.Stream)
                    using (Icon original = new Icon(stream))
                    {
                        // Icon has no copy constructor; this overload makes an independent copy
                        // that survives the stream being disposed.
                        return new Icon(original, original.Width, original.Height);
                    }
                }
            }
            catch (Exception exception)
            {
                AppLog.Error("The embedded tray icon could not be loaded.", exception);
            }
            try
            {
                string? executable = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(executable))
                {
                    Icon? associated = Icon.ExtractAssociatedIcon(executable);
                    if (associated != null)
                    {
                        return associated;
                    }
                }
            }
            catch (Exception exception)
            {
                AppLog.Error("The executable icon could not be read.", exception);
            }
            return SystemIcons.Application;
        }

        public void ShowBalloon(string title, string text)
        {
            _balloonTitle = title;
            _balloonText = text;
            _balloonPending = true;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            _exitRequested = true;
            if (!_thread.Join(3000))
            {
                AppLog.Warn("The tray thread did not stop within three seconds.");
            }
        }

        private sealed class DarkColorTable : ProfessionalColorTable
        {
            public override Color MenuItemSelected
            {
                get { return Color.FromArgb(0x27, 0x31, 0x42); }
            }

            public override Color MenuItemBorder
            {
                get { return Color.FromArgb(0x4C, 0x9A, 0xFF); }
            }

            public override Color ToolStripDropDownBackground
            {
                get { return Color.FromArgb(0x1B, 0x20, 0x29); }
            }

            public override Color ImageMarginGradientBegin
            {
                get { return Color.FromArgb(0x1B, 0x20, 0x29); }
            }

            public override Color ImageMarginGradientMiddle
            {
                get { return Color.FromArgb(0x1B, 0x20, 0x29); }
            }

            public override Color ImageMarginGradientEnd
            {
                get { return Color.FromArgb(0x1B, 0x20, 0x29); }
            }

            public override Color MenuBorder
            {
                get { return Color.FromArgb(0x39, 0x42, 0x4F); }
            }

            public override Color SeparatorDark
            {
                get { return Color.FromArgb(0x39, 0x42, 0x4F); }
            }

            public override Color SeparatorLight
            {
                get { return Color.FromArgb(0x39, 0x42, 0x4F); }
            }
        }
    }
}
