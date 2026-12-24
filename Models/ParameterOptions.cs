using System.Collections.Generic;
using System.Globalization;

namespace TdpOverlay.Models
{
    /// <summary>One entry of the CPU / GPU dropdowns.</summary>
    public sealed class ParameterOption
    {
        public int Value { get; set; }

        public string Label { get; set; } = string.Empty;

        /// <summary>True for the "Custom value..." entry: the value comes from the text box beside the dropdown.</summary>
        public bool IsCustom { get; set; }

        public override string ToString()
        {
            return Label;
        }
    }

    /// <summary>
    /// The CPU and GPU value ladders TDP_APP_PROFILES.ps1 offers through Get-ParameterOptions,
    /// turned into dropdown entries. Value 0 is the script's own "no CPU cap" (key 1) and
    /// "disable the static GPU clock" (key A) entry, so the lists match the batch manager key for key.
    /// </summary>
    public static class ParameterOptions
    {
        public const int CustomValue = -1;

        /// <summary>RDNA2 static clocks the toolkit's GPU key map offers, in MHz.</summary>
        private static readonly int[] GpuClocks = new int[]
        {
            200, 400, 450, 500, 550, 600, 650, 700, 800, 900,
            1000, 1100, 1200, 1300, 1400, 1500, 1600, 1700, 1800, 1900,
            2000, 2100, 2200, 2300, 2400, 2500, 2600, 2700, 2800, 2900, 3000
        };

        /// <summary>
        /// TDP in watts: 5 W up to 30 W in 1 W steps (the toolkit menu's 2..N keys), plus a custom
        /// entry for anything outside that range (the menu's 35 W and 45 W custom slots, or your own).
        /// </summary>
        public static List<ParameterOption> Tdp()
        {
            List<ParameterOption> options = new List<ParameterOption>();
            for (int watts = 5; watts <= 30; watts++)
            {
                options.Add(Create(watts, watts.ToString(CultureInfo.InvariantCulture) + " W"));
            }
            options.Add(CreateCustom("Custom value (W)..."));
            return options;
        }

        /// <summary>CPU maximum frequency: 0 (no cap) then 4700 MHz down to 800 MHz, plus a custom entry.</summary>
        public static List<ParameterOption> Cpu()
        {
            List<ParameterOption> options = new List<ParameterOption>();
            options.Add(Create(0, "Default (no CPU cap)"));
            for (int megahertz = 4700; megahertz >= 800; megahertz -= 100)
            {
                options.Add(Create(megahertz, megahertz.ToString(CultureInfo.InvariantCulture) + " MHz"));
            }
            options.Add(CreateCustom("Custom value (MHz)..."));
            return options;
        }

        /// <summary>Static GPU clock: 0 (no static clock at all) then the toolkit's ladder, plus a custom entry.</summary>
        public static List<ParameterOption> Gpu()
        {
            List<ParameterOption> options = new List<ParameterOption>();
            options.Add(Create(0, "Default GPU clock (no static clock)"));
            foreach (int clock in GpuClocks)
            {
                options.Add(Create(clock, clock.ToString(CultureInfo.InvariantCulture) + " MHz"));
            }
            options.Add(CreateCustom("Custom value (MHz)..."));
            return options;
        }

        private static ParameterOption Create(int value, string label)
        {
            ParameterOption option = new ParameterOption();
            option.Value = value;
            option.Label = label;
            return option;
        }

        private static ParameterOption CreateCustom(string label)
        {
            ParameterOption option = new ParameterOption();
            option.Value = CustomValue;
            option.Label = label;
            option.IsCustom = true;
            return option;
        }
    }
}
