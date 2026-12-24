using System;
using System.Windows.Interop;
using TdpOverlay.Models;

namespace TdpOverlay.Services
{
    /// <summary>
    /// Global hotkey on a message-only window. A message-only window still receives posted
    /// messages, which is what WM_HOTKEY is, so no real window has to exist for the shortcut
    /// to work while the app sits in the tray.
    /// </summary>
    public sealed class HotkeyService : IDisposable
    {
        private const int WmHotkey = 0x0312;
        private const int HotkeyIdentifier = 0x5450;

        private HwndSource? _source;
        private bool _registered;

        public event Action? Pressed;

        public bool Register(uint modifiers, int virtualKey, out string error)
        {
            error = string.Empty;
            Unregister();

            try
            {
                if (_source == null)
                {
                    HwndSourceParameters parameters = new HwndSourceParameters("TdpOverlayHotkeyWindow");
                    parameters.ParentWindow = NativeMethods.HwndMessage;
                    parameters.Width = 0;
                    parameters.Height = 0;
                    parameters.WindowStyle = 0;
                    _source = new HwndSource(parameters);
                    _source.AddHook(WindowProcedure);
                }

                bool registered = NativeMethods.RegisterHotKey(_source.Handle, HotkeyIdentifier, modifiers | 0x4000, (uint)virtualKey);
                if (!registered)
                {
                    error = "RegisterHotKey was refused (the combination is most likely already taken by another program).";
                    AppLog.Warn("Global hotkey could not be registered: " + error);
                    return false;
                }
                _registered = true;
                AppLog.Info("Global hotkey registered: modifiers=" + modifiers + " key=0x" + virtualKey.ToString("X2"));
                return true;
            }
            catch (Exception exception)
            {
                error = exception.Message;
                AppLog.Error("The global hotkey could not be created.", exception);
                return false;
            }
        }

        public void Unregister()
        {
            if (_registered && _source != null)
            {
                NativeMethods.UnregisterHotKey(_source.Handle, HotkeyIdentifier);
                _registered = false;
            }
        }

        public void Dispose()
        {
            Unregister();
            if (_source != null)
            {
                _source.RemoveHook(WindowProcedure);
                _source.Dispose();
                _source = null;
            }
        }

        private IntPtr WindowProcedure(IntPtr window, int message, IntPtr wordParameter, IntPtr longParameter, ref bool handled)
        {
            if (message == WmHotkey && wordParameter.ToInt32() == HotkeyIdentifier)
            {
                handled = true;
                Pressed?.Invoke();
            }
            return IntPtr.Zero;
        }

        public static string Describe(HotkeyBinding binding)
        {
            string text = string.Empty;
            if ((binding.Modifiers & HotkeyModifiers.Control) != 0)
            {
                text += "Ctrl+";
            }
            if ((binding.Modifiers & HotkeyModifiers.Alt) != 0)
            {
                text += "Alt+";
            }
            if ((binding.Modifiers & HotkeyModifiers.Shift) != 0)
            {
                text += "Shift+";
            }
            if ((binding.Modifiers & HotkeyModifiers.Windows) != 0)
            {
                text += "Win+";
            }
            text += KeyName(binding.VirtualKey);
            return text;
        }

        public static string KeyName(int virtualKey)
        {
            if (virtualKey >= 0x30 && virtualKey <= 0x39)
            {
                return ((char)virtualKey).ToString();
            }
            if (virtualKey >= 0x41 && virtualKey <= 0x5A)
            {
                return ((char)virtualKey).ToString();
            }
            if (virtualKey >= 0x70 && virtualKey <= 0x87)
            {
                return "F" + (virtualKey - 0x6F);
            }
            switch (virtualKey)
            {
                case 0x20:
                    return "Space";
                case 0x09:
                    return "Tab";
                case 0x0D:
                    return "Enter";
                case 0xC0:
                    return "`";
                case 0xBD:
                    return "-";
                case 0xBB:
                    return "=";
                case 0xDB:
                    return "[";
                case 0xDD:
                    return "]";
                case 0xBA:
                    return ";";
                case 0xDE:
                    return "'";
                case 0xBC:
                    return ",";
                case 0xBE:
                    return ".";
                case 0xBF:
                    return "/";
                case 0xDC:
                    return "\\";
            }
            return "0x" + virtualKey.ToString("X2");
        }
    }
}
