using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using TdpOverlay.Models;

namespace TdpOverlay.Services
{
    /// <summary>
    /// Reads what the machine currently has applied:
    /// the four ryzenadj power limits, the powercfg maximum processor frequency for AC and DC
    /// of the active scheme, and the static GPU clock the toolkit remembered.
    /// RyzenAdj is only spawned on an explicit refresh, never on a timer by itself.
    /// </summary>
    public sealed class HardwareStatusService
    {
        private readonly ToolkitPaths _paths;

        public HardwareStatusService(ToolkitPaths paths)
        {
            _paths = paths;
        }

        public HardwareStatus Read()
        {
            HardwareStatus status = new HardwareStatus();
            status.SampledAt = DateTime.Now;
            status.RyzenAvailable = File.Exists(_paths.RyzenAdj);

            if (status.RyzenAvailable)
            {
                List<string> arguments = new List<string> { "-i" };
                ProcessResult result = ProcessRunner.Run(_paths.RyzenAdj, arguments, _paths.Root, 8000);
                if (result.Started && !result.TimedOut && result.ExitCode == 0)
                {
                    // ParseRyzenLimits already normalizes milliwatt output to watts, so these are
                    // the watt values the firmware reports back.
                    Dictionary<string, double> limits = TdpApplyService.ParseRyzenLimits(result.Output);
                    double value = 0;
                    if (limits.TryGetValue("STAPM LIMIT", out value))
                    {
                        status.StapmWatts = value;
                    }
                    if (limits.TryGetValue("PPT LIMIT FAST", out value))
                    {
                        status.FastWatts = value;
                    }
                    if (limits.TryGetValue("PPT LIMIT SLOW", out value))
                    {
                        status.SlowWatts = value;
                    }
                    if (limits.TryGetValue("PPT LIMIT APU", out value))
                    {
                        status.ApuSlowWatts = value;
                    }
                    if (!status.StapmWatts.HasValue)
                    {
                        AppLog.Warn("ryzenadj -i printed no STAPM LIMIT row: " + result.Output);
                    }
                }
                else
                {
                    AppLog.Warn("ryzenadj -i could not be read: exit " + result.ExitCode + " " + result.Output);
                }
            }

            status.SavedCpuMaxMHz = ReadSavedCpuMax();
            ReadCpuMaximum(status);
            ReadGpuState(status);
            return status;
        }

        private void ReadCpuMaximum(HardwareStatus status)
        {
            // The registry is the authoritative, locale-independent copy of what powercfg wrote, and
            // reading it needs no helper process. powercfg is only the fallback.
            if (ReadCpuMaximumFromRegistry(status))
            {
                return;
            }
            ReadCpuMaximumFromPowerCfg(status);
            if (!status.CpuMaxAcMHz.HasValue && !status.CpuMaxDcMHz.HasValue)
            {
                AppLog.Warn("The maximum processor frequency could not be read from the registry or from powercfg.");
            }
        }

        private const string ProcessorSubgroupGuid = "54533251-82be-4824-96c1-47b60b740d00";

        private const string MaxFrequencySettingGuid = "75b0ae3f-bce0-45a7-8c89-c9611c25e100";

        private bool ReadCpuMaximumFromRegistry(HardwareStatus status)
        {
            try
            {
                using (RegistryKey? schemes = Registry.LocalMachine.OpenSubKey(
                           @"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes"))
                {
                    if (schemes == null)
                    {
                        return false;
                    }
                    string? active = schemes.GetValue("ActivePowerScheme") as string;
                    if (string.IsNullOrEmpty(active))
                    {
                        return false;
                    }
                    string settingPath = active + "\\" + ProcessorSubgroupGuid + "\\" + MaxFrequencySettingGuid;
                    using (RegistryKey? setting = schemes.OpenSubKey(settingPath))
                    {
                        if (setting == null)
                        {
                            return false;
                        }
                        object? ac = setting.GetValue("ACSettingIndex");
                        object? dc = setting.GetValue("DCSettingIndex");
                        if (ac == null && dc == null)
                        {
                            return false;
                        }
                        status.CpuMaxAcMHz = ReadDword(ac);
                        status.CpuMaxDcMHz = ReadDword(dc);
                        return true;
                    }
                }
            }
            catch (Exception exception)
            {
                AppLog.Warn("The active power scheme could not be read from the registry: " + exception.Message);
                return false;
            }
        }

        private static int? ReadDword(object? value)
        {
            if (value == null)
            {
                return null;
            }
            try
            {
                return Convert.ToInt32(value, CultureInfo.InvariantCulture);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private void ReadCpuMaximumFromPowerCfg(HardwareStatus status)
        {
            ProcessResult query = ProcessRunner.Run("powercfg.exe",
                new List<string> { "/q", "scheme_current", "SUB_PROCESSOR", "PROCFREQMAX" }, _paths.Root, 8000);
            if (!query.Started || query.ExitCode != 0)
            {
                AppLog.Warn("powercfg /q failed: exit " + query.ExitCode + " " + query.Output);
                return;
            }
            // The listing ends with "... (AC) 0x00000a8c" and "... (DC) 0x00000a8c".
            MatchCollection matches = Regex.Matches(query.Output, @"0x[0-9a-fA-F]{8}");
            if (matches.Count < 2)
            {
                return;
            }
            int ac = ParseHex(matches[matches.Count - 2].Value);
            int dc = ParseHex(matches[matches.Count - 1].Value);
            if (ac >= 0)
            {
                status.CpuMaxAcMHz = ac;
            }
            if (dc >= 0)
            {
                status.CpuMaxDcMHz = dc;
            }
        }

        private int? ReadSavedCpuMax()
        {
            try
            {
                if (!File.Exists(_paths.AmdClockBat))
                {
                    return null;
                }
                string text = File.ReadAllText(_paths.AmdClockBat);
                Match match = Regex.Match(text, @"(?im)^\s*set\s+""?procfreqmaxac=(\d+)");
                int value = 0;
                if (match.Success && int.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
                {
                    return value;
                }
            }
            catch (Exception exception)
            {
                AppLog.Warn("_amdclock.bat could not be read: " + exception.Message);
            }
            return null;
        }

        private void ReadGpuState(HardwareStatus status)
        {
            try
            {
                if (!File.Exists(_paths.GpuStateBat))
                {
                    return;
                }
                string text = File.ReadAllText(_paths.GpuStateBat);
                Match enabled = Regex.Match(text, @"(?im)^\s*set\s+""?gpuamdfxclockenabled=(\d+)");
                if (enabled.Success)
                {
                    status.GpuStaticEnabled = enabled.Groups[1].Value == "1";
                }
                Match clock = Regex.Match(text, @"(?im)^\s*set\s+""?gpudfxclock=(\d+)");
                int value = 0;
                if (clock.Success && int.TryParse(clock.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
                {
                    status.GpuStaticMHz = value;
                }
            }
            catch (Exception exception)
            {
                AppLog.Warn("_gpu_state1.bat could not be read: " + exception.Message);
            }
        }

        private static int ParseHex(string text)
        {
            if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                text = text.Substring(2);
            }
            int value = 0;
            if (int.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value))
            {
                return value;
            }
            return -1;
        }
    }
}
