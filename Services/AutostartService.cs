using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace TdpOverlay.Services
{
    /// <summary>
    /// "Start on login" for an app that needs an elevated token: a logon scheduled task with
    /// highest privileges instead of the Run key, which would show a UAC prompt at every logon.
    /// The task starts the executable with no arguments and the app's own saved "start in tray"
    /// setting decides whether a window appears, so the logon entry and the checkbox cannot
    /// disagree.
    /// The task is registered through the ScheduledTasks module rather than schtasks.exe, because
    /// schtasks cannot express the settings a logon app needs: by default Windows would tag it
    /// "start only if the computer is on AC power" and "stop the task if it runs longer than three
    /// days", which is exactly wrong for something that has to run all day on a laptop.
    /// </summary>
    public sealed class AutostartService
    {
        private const string TaskName = "TDP Overlay";
        private const int SchtasksTimeoutMilliseconds = 20000;
        private const int RegistrationTimeoutMilliseconds = 30000;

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

            string script = BuildRegistrationScript(executable);
            // -EncodedCommand takes UTF-16LE base64, which keeps every quote, space and backslash in
            // the paths out of the command line entirely.
            string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
            ProcessResult result = ProcessRunner.Run("powershell.exe", new List<string>
            {
                "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-EncodedCommand", encoded
            }, string.Empty, RegistrationTimeoutMilliseconds);

            if (result.Started && !result.TimedOut && result.ExitCode == 0)
            {
                message = "Registered the logon task '" + TaskName + "' (elevated, starts on battery, no time limit).";
                AppLog.Info(message + " " + executable);
                return true;
            }
            message = "The logon task could not be registered (exit " + result.ExitCode + "): " + result.Output;
            AppLog.Warn(message);
            return false;
        }

        /// <summary>
        /// The registration script. Settings that matter: AllowStartIfOnBatteries and
        /// DontStopIfGoingOnBatteries clear "start only on AC power" and "stop on battery", and
        /// ExecutionTimeLimit Zero clears "stop the task if it runs longer than".
        /// </summary>
        private static string BuildRegistrationScript(string executable)
        {
            string directory = Path.GetDirectoryName(executable) ?? string.Empty;
            StringBuilder script = new StringBuilder();
            script.Append("$ErrorActionPreference='Stop';");
            script.Append("$user=\"$env:USERDOMAIN\\$env:USERNAME\";");
            script.Append("$action=New-ScheduledTaskAction -Execute '");
            script.Append(EscapeQuotes(executable));
            script.Append("' -WorkingDirectory '");
            script.Append(EscapeQuotes(directory));
            script.Append("';");
            script.Append("$trigger=New-ScheduledTaskTrigger -AtLogOn -User $user;");
            script.Append("$principal=New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Highest;");
            script.Append("$settings=New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries ");
            script.Append("-ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew;");
            script.Append("Register-ScheduledTask -TaskName '");
            script.Append(TaskName);
            script.Append("' -Action $action -Trigger $trigger -Principal $principal -Settings $settings ");
            script.Append("-Description 'TDP Overlay - TDP/CPU/GPU profile overlay for the AMD TDP toolkit' -Force | Out-Null;");
            return script.ToString();
        }

        private static string EscapeQuotes(string value)
        {
            // Inside a PowerShell single-quoted string only the single quote needs doubling.
            return (value ?? string.Empty).Replace("'", "''");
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
