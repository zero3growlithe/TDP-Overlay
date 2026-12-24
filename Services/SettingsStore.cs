using System;
using System.IO;
using System.Text;
using System.Text.Json;
using TdpOverlay.Models;

namespace TdpOverlay.Services
{
    /// <summary>
    /// %AppData%\TdpOverlay\settings.json. Written tmp -> flush -> File.Replace so a crash
    /// during a save can never leave a truncated file, and the previous version stays as .bak.
    /// </summary>
    public sealed class SettingsStore
    {
        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };

        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        public SettingsStore()
        {
            string folder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "TdpOverlay");
            FilePath = Path.Combine(folder, "settings.json");
        }

        public string FilePath { get; private set; }

        public string Notice { get; private set; } = string.Empty;

        public AppSettings Load()
        {
            string[] candidates = new string[] { FilePath, FilePath + ".bak" };
            foreach (string candidate in candidates)
            {
                if (!File.Exists(candidate))
                {
                    continue;
                }
                try
                {
                    string text = File.ReadAllText(candidate, Encoding.UTF8);
                    AppSettings? loaded = JsonSerializer.Deserialize<AppSettings>(text, Options);
                    if (loaded != null)
                    {
                        if (!string.Equals(candidate, FilePath, StringComparison.OrdinalIgnoreCase))
                        {
                            Notice = "Settings restored from the backup copy.";
                        }
                        return Sanitize(loaded);
                    }
                }
                catch (Exception exception)
                {
                    AppLog.Error("Could not read " + candidate + ".", exception);
                    Notice = "Settings could not be read from " + Path.GetFileName(candidate) + "; defaults are in use.";
                }
            }
            return Sanitize(new AppSettings());
        }

        public void Save(AppSettings settings)
        {
            string folder = Path.GetDirectoryName(FilePath) ?? string.Empty;
            if (!string.IsNullOrEmpty(folder) && !Directory.Exists(folder))
            {
                Directory.CreateDirectory(folder);
            }

            string json = JsonSerializer.Serialize(settings, Options);
            string temporary = FilePath + ".tmp";
            using (FileStream stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                byte[] bytes = Utf8NoBom.GetBytes(json);
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(true);
            }
            if (File.Exists(FilePath))
            {
                File.Replace(temporary, FilePath, FilePath + ".bak", true);
            }
            else
            {
                File.Move(temporary, FilePath);
            }
        }

        public static AppSettings Sanitize(AppSettings settings)
        {
            if (settings.OverlayHotkey == null)
            {
                settings.OverlayHotkey = new HotkeyBinding();
            }
            if (settings.AppDefaultProfileIds == null)
            {
                settings.AppDefaultProfileIds = new System.Collections.Generic.Dictionary<string, string>();
            }
            settings.ToolkitRoot = (settings.ToolkitRoot ?? string.Empty).Trim();
            settings.DefaultProfileId = settings.DefaultProfileId ?? string.Empty;
            settings.Version = 1;

            uint modifiers = settings.OverlayHotkey.Modifiers;
            uint allowedModifiers = HotkeyModifiers.Alt | HotkeyModifiers.Control | HotkeyModifiers.Shift | HotkeyModifiers.Windows;
            modifiers &= allowedModifiers;
            int virtualKey = settings.OverlayHotkey.VirtualKey;
            if (modifiers == 0 || virtualKey < 0x20 || virtualKey > 0xFE)
            {
                modifiers = HotkeyModifiers.Control | HotkeyModifiers.Alt;
                virtualKey = 0x54;
            }
            settings.OverlayHotkey.Modifiers = modifiers;
            settings.OverlayHotkey.VirtualKey = virtualKey;
            return settings;
        }
    }
}
