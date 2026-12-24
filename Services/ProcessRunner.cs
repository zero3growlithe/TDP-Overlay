using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;

namespace TdpOverlay.Services
{
    public sealed class ProcessResult
    {
        public bool Started { get; set; }

        public bool TimedOut { get; set; }

        public int ExitCode { get; set; }

        public string Output { get; set; } = string.Empty;
    }

    /// <summary>
    /// Runs helper executables without a shell and without a console window.
    /// Both redirected streams are drained before waiting, so a talkative helper cannot
    /// deadlock on a full pipe buffer in this windowless process.
    /// </summary>
    public static class ProcessRunner
    {
        public static ProcessResult Run(string fileName, IEnumerable<string> arguments, string workingDirectory, int timeoutMilliseconds)
        {
            ProcessResult result = new ProcessResult();
            ProcessStartInfo info = new ProcessStartInfo();
            info.FileName = fileName;
            info.WorkingDirectory = workingDirectory;
            info.UseShellExecute = false;
            info.CreateNoWindow = true;
            info.RedirectStandardOutput = true;
            info.RedirectStandardError = true;
            foreach (string argument in arguments)
            {
                info.ArgumentList.Add(argument);
            }

            using (Process process = new Process())
            {
                process.StartInfo = info;
                try
                {
                    if (!process.Start())
                    {
                        result.Output = "The process could not be started.";
                        result.ExitCode = -1;
                        return result;
                    }
                }
                catch (Exception exception)
                {
                    result.Output = exception.Message;
                    result.ExitCode = -1;
                    return result;
                }

                result.Started = true;
                Task<string> standardOutput = process.StandardOutput.ReadToEndAsync();
                Task<string> standardError = process.StandardError.ReadToEndAsync();
                bool exited = process.WaitForExit(timeoutMilliseconds);
                if (!exited)
                {
                    result.TimedOut = true;
                    try
                    {
                        process.Kill(true);
                    }
                    catch (Exception)
                    {
                        // Already gone: nothing to clean up.
                    }
                }

                string outputText = ReadSafely(standardOutput);
                string errorText = ReadSafely(standardError);
                result.Output = (outputText + "\n" + errorText).Trim();
                if (exited)
                {
                    result.ExitCode = process.ExitCode;
                }
                else
                {
                    result.ExitCode = -1;
                }
                return result;
            }
        }

        public static bool Succeeds(string fileName, IEnumerable<string> arguments, string workingDirectory, int timeoutMilliseconds, out string output)
        {
            ProcessResult result = Run(fileName, arguments, workingDirectory, timeoutMilliseconds);
            output = result.Output;
            return result.Started && !result.TimedOut && result.ExitCode == 0;
        }

        private static string ReadSafely(Task<string> task)
        {
            try
            {
                if (task.Wait(2000))
                {
                    return task.Result ?? string.Empty;
                }
            }
            catch (Exception)
            {
                // A broken pipe after a kill is expected.
            }
            return string.Empty;
        }
    }
}
