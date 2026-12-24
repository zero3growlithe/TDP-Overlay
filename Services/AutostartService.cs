using System;
using System.Collections.Generic;

namespace TdpOverlay.Services
{
    /// <summary>
    /// "Start on login" for an app that needs an elevated token: a logon scheduled task with
    /// highest privileges instead of the Run key, which would show a UAC prompt at every logon.
    /// The task starts the executable with no arguments and the app's own saved "start in tray"
    /// setting decides whether a window appears, so the logon entry and the checkbox cannot
    /// disagree.
    /// </summary>
    public sealed class AutostartService
    {
        private const string TaskName = "TDP Overlay";
        private const int SchtasksTimeoutMilliseconds = 20000;

        public string ModeText
        {
            get { return "Scheduled task (runs elevated, no UAC prompt at logon)"; }
        }

        public bool IsEnabled(out string message)
        {
            ProcessResult result = ProcessRunner.Run("schtasks.exe",
                new List<string> { "/Query", "/TN", TaskName }, string.Empty, SchtasksTimeoutMilliseconds);
            bool exists = result.Started && !result.TimedOut && result.ExitCode == 0;
            message = exists ? "The logon task '" + TaskName + "' exists." : string.Empty;
            return exists;
        }

        public bool Enable(out string message)
        {
            string? executable = Environment.ProcessPath;
            if (string.IsNullOrEmpty(executable))
            {
                message = "The executable path could not be resolved.";
                return false;
            }

            string command = "\"" + executable + "\"";
            ProcessResult result = ProcessRunner.Run("schtasks.exe", new List<string>
            {
                "/Create", "/TN", TaskName, "/TR", command, "/SC", "ONLOGON", "/RL", "HIGHEST", "/F"
            }, string.Empty, SchtasksTimeoutMilliseconds);

            if (result.Started && !result.TimedOut && result.ExitCode == 0)
            {
                message = "Registered the logon task '" + TaskName + "'.";
                AppLog.Info(message + " " + command);
                return true;
            }
            message = "schtasks refused the logon task (exit " + result.ExitCode + "): " + result.Output;
            AppLog.Warn(message);
            return false;
        }

        public bool Disable(out string message)
        {
            ProcessResult result = ProcessRunner.Run("schtasks.exe",
                new List<string> { "/Delete", "/TN", TaskName, "/F" }, string.Empty, SchtasksTimeoutMilliseconds);
            if (result.Started && !result.TimedOut && result.ExitCode == 0)
            {
                message = "Removed the logon task '" + TaskName + "'.";
                AppLog.Info(message);
                return true;
            }
            message = "schtasks could not remove the logon task (exit " + result.ExitCode + "): " + result.Output;
            AppLog.Warn(message);
            return false;
        }

        /// <summary>Single writer: writes the task to match the setting and reports what is live.</summary>
        public bool Apply(bool startWithWindows, out string message)
        {
            if (!startWithWindows)
            {
                if (!IsEnabled(out string _))
                {
                    message = "Start on login is off.";
                    return true;
                }
                return Disable(out message);
            }
            return Enable(out message);
        }
    }
}
