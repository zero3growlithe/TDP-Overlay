using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;
using TdpOverlay.Models;

namespace TdpOverlay.Services
{
    /// <summary>
    /// Applies TDP / CPU / GPU settings with the same commands, order, delays and readback
    /// verification the toolkit's TDP_APP_PROFILES.ps1 uses:
    ///   ryzenadj (-i, four TDP limits, verified within 0.1 W) ->
    ///   powercfg minimum processor state fixes -> two second pause ->
    ///   powercfg PROCFREQMAX for AC and DC across every scheme ->
    ///   ryzenadj --gfx-clk -> _sleep_fix.bat -> overlay refresh -> remembered toolkit values.
    /// A profile is only treated as applied when the readback confirms it.
    /// </summary>
    public sealed class TdpApplyService
    {
        private const int RyzenTimeoutMilliseconds = 60000;
        private const int PowerCfgTimeoutMilliseconds = 20000;
        private const int CpuRoutinePauseMilliseconds = 2000;

        private static readonly string[] TdpLimitNames = new string[]
        {
            "STAPM LIMIT", "PPT LIMIT FAST", "PPT LIMIT SLOW", "PPT LIMIT APU"
        };

        private static readonly string[] CpuPowerProfiles = new string[]
        {
            "PROFILE_GAMEMODE", "PROFILE_SUSTAINEDPERF", "PROFILE_MULTIMEDIA", "PROFILE_LOWLATENCY",
            "PROFILE_ECO", "PROFILE_ENTRYLEVELPERF", "PROFILE_BACKGROUND", "PROFILE_CONSTRAINED"
        };

        private static readonly string[] MinimumStatePowerProfiles = new string[]
        {
            "PROFILE_SUSTAINEDPERF", "PROFILE_LOWLATENCY", "PROFILE_GAMEMODE"
        };

        private readonly ToolkitPaths _paths;
        private readonly ProfileStore _store;
        private readonly object _applyLock = new object();

        public TdpApplyService(ToolkitPaths paths, ProfileStore store)
        {
            _paths = paths;
            _store = store;
        }

        /// <summary>Applies a saved profile and records it as recently used on success.</summary>
        public ApplyOutcome ApplyProfile(TdpProfile profile)
        {
            ApplyOutcome outcome = ApplyValues(profile.TdpWatts, profile.CpuMHz, profile.GpuMHz);
            outcome.Summary = profile.Name + ": " + outcome.Summary;
            if (outcome.Success)
            {
                try
                {
                    _store.RecordUse(profile.Id);
                }
                catch (Exception exception)
                {
                    AppLog.Error("Settings were applied, but recent-profile history could not be saved.", exception);
                }
            }
            return outcome;
        }

        /// <summary>Applies raw values the user typed in the manual controls.</summary>
        public ApplyOutcome ApplyValues(int tdpWatts, int cpuMegahertz, int gpuMegahertz)
        {
            lock (_applyLock)
            {
                ApplyOutcome outcome = new ApplyOutcome();
                if (!_paths.IsValid)
                {
                    outcome.Summary = "ryzenadj.exe was not found in the toolkit folder (" + _paths.Root + ").";
                    return outcome;
                }

                string tdpDetail = ApplyTdpLimits(tdpWatts, outcome);
                if (!outcome.TdpApplied)
                {
                    outcome.Detail = tdpDetail;
                    outcome.Success = false;
                    return outcome;
                }
                outcome.Detail = tdpDetail;

                ApplyCpuLimit(cpuMegahertz, outcome);
                ApplyGpuClock(gpuMegahertz, outcome);
                RunSleepFix(outcome);
                RefreshPowerOverlays(outcome);
                RunPowerCfg(new List<string> { "-S", "scheme_current" }, false, outcome);

                outcome.Success = outcome.TdpApplied && outcome.CpuApplied && outcome.GpuApplied;
                if (outcome.Success)
                {
                    WriteRememberedToolkitValues(cpuMegahertz, gpuMegahertz);
                    UpdateToolkitResume(tdpWatts, gpuMegahertz);
                }

                string text = "TDP " + tdpWatts + " W";
                text += ", CPU " + (cpuMegahertz <= 0 ? "no cap" : cpuMegahertz + " MHz");
                text += ", GPU " + (gpuMegahertz <= 0 ? "auto" : gpuMegahertz + " MHz static");
                if (outcome.Success)
                {
                    text += " applied and read back.";
                }
                else
                {
                    text += " FAILED - see the detail below.";
                }
                if (outcome.OptionalFailures > 0)
                {
                    text += " (" + outcome.OptionalFailures + " optional CPU profile/overlay settings were rejected.)";
                }
                outcome.Summary = text;
                return outcome;
            }
        }

        private string ApplyTdpLimits(int tdpWatts, ApplyOutcome outcome)
        {
            int milliwatts = tdpWatts * 1000;
            List<string> arguments = new List<string>
            {
                "-i",
                "--stapm-limit=" + milliwatts.ToString(CultureInfo.InvariantCulture),
                "--fast-limit=" + milliwatts.ToString(CultureInfo.InvariantCulture),
                "--slow-limit=" + milliwatts.ToString(CultureInfo.InvariantCulture),
                "--apu-slow-limit=" + milliwatts.ToString(CultureInfo.InvariantCulture)
            };

            ProcessResult result = ProcessRunner.Run(_paths.RyzenAdj, arguments, _paths.Root, RyzenTimeoutMilliseconds);
            if (!result.Started || result.TimedOut || result.ExitCode != 0)
            {
                string reason = DescribeRyzenFailure(result, arguments);
                WriteApplyLog("RyzenAdj failed", _paths.RyzenAdj, arguments, result.ExitCode, result.Output);
                AppLog.Warn("TDP command failed: " + reason);
                outcome.Detail = "TDP command failed (" + reason + "). CPU and GPU commands were not sent. " +
                                 "RyzenAdj may have partially applied the TDP limits.";
                return outcome.Detail;
            }

            Dictionary<string, double> limits = ParseRyzenLimits(result.Output);
            bool verified = true;
            foreach (string name in TdpLimitNames)
            {
                double value = 0;
                if (!limits.TryGetValue(name, out value) || Math.Abs(value - tdpWatts) > 0.1)
                {
                    verified = false;
                }
            }
            if (!verified)
            {
                WriteApplyLog("TDP readback did not confirm " + tdpWatts + " W", _paths.RyzenAdj, arguments, result.ExitCode, result.Output);
                outcome.Detail = "RyzenAdj returned success, but the four TDP limits did not read back as " + tdpWatts +
                                 " W. CPU and GPU commands were not sent.";
                return outcome.Detail;
            }

            outcome.TdpApplied = true;
            return "All four TDP limits read back as " + tdpWatts + " W.";
        }

        private void ApplyCpuLimit(int cpuMegahertz, ApplyOutcome outcome)
        {
            bool ok = true;
            List<string> schemes = GetPowerSchemes();

            foreach (string scheme in schemes)
            {
                foreach (string resetMode in GetMinimumResetModes(scheme, cpuMegahertz))
                {
                    List<string> arguments = new List<string>
                    {
                        "-set" + resetMode + "valueindex", scheme, "SUB_PROCESSOR", "PROCTHROTTLEMIN", "5"
                    };
                    if (!RunPowerCfg(arguments, false, outcome))
                    {
                        ok = false;
                    }
                    foreach (string powerProfile in MinimumStatePowerProfiles)
                    {
                        RunPowerCfg(new List<string>
                        {
                            "-set" + resetMode + "profileindex", "scheme_current", powerProfile, "PROCTHROTTLEMIN", "5"
                        }, true, outcome);
                    }
                }
            }

            // The toolkit's CPU routine pauses two seconds before writing the frequency cap.
            Thread.Sleep(CpuRoutinePauseMilliseconds);

            string frequency = cpuMegahertz.ToString(CultureInfo.InvariantCulture);
            string[] modes = new string[] { "ac", "dc" };
            foreach (string mode in modes)
            {
                foreach (string scheme in schemes)
                {
                    if (!RunPowerCfg(new List<string>
                    {
                        "-set" + mode + "valueindex", scheme, "SUB_PROCESSOR", "PROCFREQMAX", frequency
                    }, false, outcome))
                    {
                        ok = false;
                    }
                    RunPowerCfg(new List<string>
                    {
                        "-set" + mode + "valueindex", scheme, "SUB_PROCESSOR", "PROCFREQMAX1", frequency
                    }, true, outcome);
                }

                foreach (string powerProfile in CpuPowerProfiles)
                {
                    RunPowerCfg(new List<string>
                    {
                        "-set" + mode + "profileindex", "scheme_current", powerProfile, "PROCFREQMAX", frequency
                    }, true, outcome);
                }

                string property = string.Equals(mode, "ac", StringComparison.OrdinalIgnoreCase)
                    ? "ActiveOverlayAcPowerScheme"
                    : "ActiveOverlayDcPowerScheme";
                string overlay = ReadOverlayScheme(property);
                if (!string.IsNullOrEmpty(overlay))
                {
                    RunPowerCfg(new List<string>
                    {
                        "-set" + mode + "valueindex", overlay, "SUB_PROCESSOR", "PROCFREQMAX", frequency
                    }, true, outcome);
                    RunPowerCfg(new List<string>
                    {
                        "-set" + mode + "valueindex", overlay, "SUB_PROCESSOR", "PROCFREQMAX1", frequency
                    }, true, outcome);
                }
            }

            if (!RunPowerCfg(new List<string> { "-S", "scheme_current" }, false, outcome))
            {
                ok = false;
            }
            outcome.CpuApplied = ok;
            if (!ok)
            {
                outcome.Detail += " A required powercfg CPU setting was rejected.";
            }
        }

        private void ApplyGpuClock(int gpuMegahertz, ApplyOutcome outcome)
        {
            if (gpuMegahertz <= 0)
            {
                // Matches the toolkit's menu A: no GPU clock command is sent at all.
                outcome.GpuApplied = true;
                outcome.Detail += " GPU: no static clock command was sent; a previously fixed clock may persist until a GPU reset.";
                return;
            }

            List<string> arguments = new List<string>
            {
                "-i", "--gfx-clk=" + gpuMegahertz.ToString(CultureInfo.InvariantCulture)
            };
            ProcessResult result = ProcessRunner.Run(_paths.RyzenAdj, arguments, _paths.Root, RyzenTimeoutMilliseconds);
            if (!result.Started || result.TimedOut || result.ExitCode != 0)
            {
                WriteApplyLog("GPU clock command failed", _paths.RyzenAdj, arguments, result.ExitCode, result.Output);
                outcome.GpuApplied = false;
                outcome.Detail += " GPU clock command failed (" + DescribeRyzenFailure(result, arguments) + ").";
                return;
            }
            outcome.GpuApplied = true;
        }

        private void RunSleepFix(ApplyOutcome outcome)
        {
            if (!File.Exists(_paths.SleepFixBat))
            {
                return;
            }
            string commandProcessor = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";
            ProcessResult result = ProcessRunner.Run(commandProcessor,
                new List<string> { "/d", "/c", "call", _paths.SleepFixBat }, _paths.Root, RyzenTimeoutMilliseconds);
            if (!result.Started || result.TimedOut || result.ExitCode != 0)
            {
                outcome.OptionalFailures++;
                AppLog.Warn("_sleep_fix.bat returned " + result.ExitCode + ": " + result.Output);
            }
        }

        private void RefreshPowerOverlays(ApplyOutcome outcome)
        {
            RunPowerCfg(new List<string> { "-OverlaySetActive", "OVERLAY_SCHEME_MAX" }, true, outcome);
            RunPowerCfg(new List<string> { "-OverlaySetActive", "OVERLAY_SCHEME_NONE" }, true, outcome);
        }

        private bool RunPowerCfg(List<string> arguments, bool optional, ApplyOutcome outcome)
        {
            ProcessResult result = ProcessRunner.Run("powercfg.exe", arguments, _paths.Root, PowerCfgTimeoutMilliseconds);
            if (!result.Started || result.TimedOut || result.ExitCode != 0)
            {
                if (optional)
                {
                    outcome.OptionalFailures++;
                }
                else
                {
                    AppLog.Warn("powercfg " + string.Join(" ", arguments) + " failed with " + result.ExitCode + ": " + result.Output);
                }
                return false;
            }
            return true;
        }

        private List<string> GetPowerSchemes()
        {
            List<string> schemes = new List<string>();
            if (!File.Exists(_paths.SchemeAllBat))
            {
                schemes.Add("scheme_current");
                return schemes;
            }

            ProcessResult list = ProcessRunner.Run("powercfg.exe", new List<string> { "/list" }, _paths.Root, PowerCfgTimeoutMilliseconds);
            if (list.Started && list.ExitCode == 0)
            {
                MatchCollection matches = Regex.Matches(list.Output, "[a-fA-F0-9]{8}-(?:[a-fA-F0-9]{4}-){3}[a-fA-F0-9]{12}");
                foreach (Match match in matches)
                {
                    string value = match.Value;
                    if (!schemes.Contains(value))
                    {
                        schemes.Add(value);
                    }
                }
            }
            if (schemes.Count == 0)
            {
                schemes.Add("scheme_current");
            }
            return schemes;
        }

        private List<string> GetMinimumResetModes(string scheme, int frequency)
        {
            List<string> resetModes = new List<string>();
            if (frequency <= 0)
            {
                return resetModes;
            }
            try
            {
                int baseFrequency = ReadBaseFrequencyMegahertz();
                if (baseFrequency <= 0)
                {
                    return resetModes;
                }
                baseFrequency = (int)(Math.Floor((baseFrequency + 50) / 100.0) * 100.0);

                ProcessResult query = ProcessRunner.Run("powercfg.exe",
                    new List<string> { "/qh", scheme, "SUB_PROCESSOR", "PROCTHROTTLEMIN" }, _paths.Root, PowerCfgTimeoutMilliseconds);
                if (!query.Started || query.ExitCode != 0)
                {
                    return resetModes;
                }

                MatchCollection matches = Regex.Matches(query.Output, "0x[0-9a-fA-F]{8}");
                if (matches.Count < 2)
                {
                    return resetModes;
                }
                string[] modes = new string[] { "ac", "dc" };
                for (int index = 0; index < 2; index++)
                {
                    string hex = matches[matches.Count - 2 + index].Value.Substring(2);
                    int minimum = Convert.ToInt32(hex, 16);
                    double floorMegahertz = (double)minimum * baseFrequency / 100.0;
                    if (floorMegahertz >= frequency)
                    {
                        resetModes.Add(modes[index]);
                    }
                }
            }
            catch (Exception exception)
            {
                AppLog.Warn("Could not inspect the minimum CPU state for " + scheme + ": " + exception.Message);
            }
            return resetModes;
        }

        private static int ReadBaseFrequencyMegahertz()
        {
            try
            {
                using (RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
                {
                    if (key == null)
                    {
                        return 0;
                    }
                    object? value = key.GetValue("~MHz");
                    if (value is int)
                    {
                        return (int)value;
                    }
                }
            }
            catch (Exception exception)
            {
                AppLog.Warn("Could not read the processor base frequency: " + exception.Message);
            }
            return 0;
        }

        private static string ReadOverlayScheme(string propertyName)
        {
            try
            {
                using (RegistryKey? key = Registry.LocalMachine.OpenSubKey(
                    @"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes"))
                {
                    if (key == null)
                    {
                        return string.Empty;
                    }
                    object? value = key.GetValue(propertyName);
                    string text = value as string ?? string.Empty;
                    if (Guid.TryParse(text, out Guid guid) && guid != Guid.Empty)
                    {
                        return text;
                    }
                }
            }
            catch (Exception exception)
            {
                AppLog.Warn("Could not read " + propertyName + ": " + exception.Message);
            }
            return string.Empty;
        }

        /// <summary>Remembered values the toolkit's own scripts read on resume.</summary>
        private void WriteRememberedToolkitValues(int cpuMegahertz, int gpuMegahertz)
        {
            try
            {
                File.WriteAllLines(_paths.AmdClockBat, new string[]
                {
                    "@echo off",
                    "set \"procfreqmaxac=" + cpuMegahertz.ToString(CultureInfo.InvariantCulture) + "\""
                });

                string enabled = gpuMegahertz > 0 ? "1" : "0";
                string clock = gpuMegahertz > 0 ? gpuMegahertz.ToString(CultureInfo.InvariantCulture) : "Default";
                File.WriteAllLines(_paths.GpuStateBat, new string[]
                {
                    "set \"GPUSAVEBLOCK=Disabled\"",
                    "set \"gpuamdfxclockenabled=" + enabled + "\"",
                    "set \"gpudfxclock=" + clock + "\""
                });
            }
            catch (Exception exception)
            {
                AppLog.Error("The toolkit's remembered CPU/GPU value files could not be written.", exception);
            }
        }

        /// <summary>Port of the toolkit's Update-ToolkitResume, keeping the file's other settings intact.</summary>
        private void UpdateToolkitResume(int tdpWatts, int gpuMegahertz)
        {
            string path = _paths.SleepBat;
            if (!File.Exists(path))
            {
                return;
            }
            try
            {
                string text = File.ReadAllText(path);
                if (!Regex.IsMatch(text, @"(?im)^\s*set\s+""?tdp1=\d+") ||
                    !Regex.IsMatch(text, @"(?i)ryzenadj\.exe"))
                {
                    AppLog.Warn("TDP_SLEEP.bat is not a recognized toolkit resume file; it was left unchanged.");
                    return;
                }

                text = Regex.Replace(text, @"(?im)^(\s*set\s+""?tdp1=)\d+",
                    "${1}" + (tdpWatts * 1000).ToString(CultureInfo.InvariantCulture));

                List<string> lines = new List<string>();
                bool gpuAdded = false;
                string[] rawLines = Regex.Split(text.TrimEnd('\r', '\n'), "\r?\n");
                foreach (string rawLine in rawLines)
                {
                    if (Regex.IsMatch(rawLine, @"(?i)ryzenadj\.exe.*--gfx-clk"))
                    {
                        continue;
                    }
                    string line = rawLine;
                    if (Regex.IsMatch(line, @"(?i)ryzenadj\.exe") &&
                        !Regex.IsMatch(line, @"(?:\s|^)(?:-i|--info)(?:\s|$)"))
                    {
                        line = Regex.Replace(line, @"(?i)(ryzenadj\.exe""?)\s+", "$1 -i ");
                    }
                    lines.Add(line);
                    if (!gpuAdded && Regex.IsMatch(line, @"(?i)ryzenadj\.exe.*--stapm-limit"))
                    {
                        if (gpuMegahertz > 0)
                        {
                            lines.Add("timeout /t 1 & \"" + _paths.RyzenAdj + "\" -i --gfx-clk=" +
                                      gpuMegahertz.ToString(CultureInfo.InvariantCulture));
                        }
                        gpuAdded = true;
                    }
                }

                string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllLines(temporary, lines, new UTF8Encoding(false));
                    File.Replace(temporary, path, path + ".app-profiles.bak", true);
                }
                finally
                {
                    if (File.Exists(temporary))
                    {
                        try
                        {
                            File.Delete(temporary);
                        }
                        catch (Exception)
                        {
                            // Leftover temp file only.
                        }
                    }
                }
            }
            catch (Exception exception)
            {
                AppLog.Error("TDP_SLEEP.bat could not be updated.", exception);
            }
        }

        public static Dictionary<string, double> ParseRyzenLimits(string output)
        {
            Dictionary<string, double> limits = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            string pattern = @"(?m)^\s*\|?\s*(STAPM LIMIT|PPT LIMIT FAST|PPT LIMIT SLOW|PPT LIMIT APU)\s*\|\s*(\d+(?:\.\d+)?)\s*(?:W\s*)?\|?";
            foreach (Match match in Regex.Matches(output ?? string.Empty, pattern))
            {
                double value = 0;
                if (!double.TryParse(match.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                {
                    continue;
                }
                // ryzenadj prints the table in watts (25.000) on current builds and in milliwatts
                // (25000) on older ones; no CPU or APU power limit is anywhere near 1000 W, so the
                // magnitude tells us which one we are looking at. Everything downstream assumes watts.
                if (value >= 1000)
                {
                    value = value / 1000.0;
                }
                limits[match.Groups[1].Value] = value;
            }
            return limits;
        }

        private static string DescribeRyzenFailure(ProcessResult result, List<string> arguments)
        {
            if (!result.Started)
            {
                return "the helper could not be started: " + result.Output;
            }
            if (result.TimedOut)
            {
                return "the helper did not finish in time";
            }
            string text = "exit code " + result.ExitCode.ToString(CultureInfo.InvariantCulture);
            if (result.ExitCode == -1073741819)
            {
                text += " (0xC0000005 access violation - the helper crashed; limits may be partly applied)";
            }
            string output = (result.Output ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
            if (output.Length > 240)
            {
                output = output.Substring(0, 240) + "...";
            }
            if (output.Length > 0)
            {
                text += ": " + output;
            }
            return text;
        }

        private void WriteApplyLog(string headline, string executable, List<string> arguments, int exitCode, string output)
        {
            try
            {
                File.AppendAllText(_paths.ApplyLog,
                    Environment.NewLine + "[" + DateTime.Now.ToString("s") + "] " + headline + Environment.NewLine +
                    "Executable: " + executable + Environment.NewLine +
                    "Working directory: " + _paths.Root + Environment.NewLine +
                    "Arguments: " + string.Join(" ", arguments) + Environment.NewLine +
                    "Exit code: " + exitCode.ToString(CultureInfo.InvariantCulture) + Environment.NewLine +
                    "Output: " + (output ?? string.Empty) + Environment.NewLine,
                    new UTF8Encoding(false));
            }
            catch (Exception exception)
            {
                AppLog.Error("The apply diagnostic log could not be written.", exception);
            }
        }
    }
}
