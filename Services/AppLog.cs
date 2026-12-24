using System;
using System.IO;

namespace TdpOverlay.Services
{
    /// <summary>Small append-only log in %LocalAppData%\TdpOverlay\app.log.</summary>
    public static class AppLog
    {
        private static readonly object Sync = new object();
        private static string _filePath = string.Empty;

        public static string FilePath
        {
            get
            {
                if (string.IsNullOrEmpty(_filePath))
                {
                    string folder = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "TdpOverlay");
                    _filePath = Path.Combine(folder, "app.log");
                }
                return _filePath;
            }
        }

        public static void Rotate()
        {
            lock (Sync)
            {
                try
                {
                    FileInfo info = new FileInfo(FilePath);
                    if (info.Exists && info.Length > 1024 * 1024)
                    {
                        string previous = FilePath + ".old";
                        if (File.Exists(previous))
                        {
                            File.Delete(previous);
                        }
                        File.Move(FilePath, previous);
                    }
                }
                catch (Exception)
                {
                    // A log that cannot be rotated must never stop the app.
                }
            }
        }

        public static void Info(string message)
        {
            Write("INFO", message);
        }

        public static void Warn(string message)
        {
            Write("WARN", message);
        }

        public static void Error(string message, Exception? exception)
        {
            string text = message;
            if (exception != null)
            {
                text += Environment.NewLine + exception;
            }
            Write("ERROR", text);
        }

        private static void Write(string level, string message)
        {
            lock (Sync)
            {
                try
                {
                    string folder = Path.GetDirectoryName(FilePath) ?? string.Empty;
                    if (!string.IsNullOrEmpty(folder) && !Directory.Exists(folder))
                    {
                        Directory.CreateDirectory(folder);
                    }
                    string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " [" + level + "] " + message;
                    File.AppendAllText(FilePath, line + Environment.NewLine);
                }
                catch (Exception)
                {
                    // Never let logging break a hardware apply.
                }
            }
        }
    }
}
