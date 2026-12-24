using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using TdpOverlay.Models;

namespace TdpOverlay.Services
{
    /// <summary>
    /// Drives one dropdown built from <see cref="ParameterOptions"/> together with the text box that
    /// appears when "Custom value..." is picked. The editor, the dashboard and the overlay all go
    /// through this so they accept exactly the same values and word the same errors.
    /// </summary>
    public sealed class ParameterPicker
    {
        private readonly ComboBox _combo;
        private readonly TextBox _customBox;
        private readonly List<ParameterOption> _options;
        private readonly int _minimum;
        private readonly int _maximum;
        private readonly string _unitName;
        private bool _syncing;

        public ParameterPicker(ComboBox combo, TextBox customBox, List<ParameterOption> options, int minimum, int maximum, string unitName)
        {
            _combo = combo;
            _customBox = customBox;
            _options = options;
            _minimum = minimum;
            _maximum = maximum;
            _unitName = unitName;

            _customBox.Visibility = Visibility.Collapsed;
            _combo.ItemsSource = _options;
            _combo.DisplayMemberPath = "Label";
            _combo.SelectionChanged += OnSelectionChanged;
            _combo.SelectedIndex = 0;
        }

        public bool IsCustomSelected
        {
            get
            {
                ParameterOption? option = _combo.SelectedItem as ParameterOption;
                return option != null && option.IsCustom;
            }
        }

        /// <summary>Selects the entry for a stored value, or fills the custom box when it is not on the list.</summary>
        public void SetValue(int value)
        {
            _syncing = true;
            try
            {
                for (int index = 0; index < _options.Count; index++)
                {
                    if (!_options[index].IsCustom && _options[index].Value == value)
                    {
                        _combo.SelectedIndex = index;
                        _customBox.Visibility = Visibility.Collapsed;
                        return;
                    }
                }
                _combo.SelectedIndex = _options.Count - 1;
                _customBox.Text = value.ToString(CultureInfo.InvariantCulture);
                _customBox.Visibility = Visibility.Visible;
            }
            finally
            {
                _syncing = false;
            }
        }

        public bool TryReadValue(out int value, out string error)
        {
            value = 0;
            error = string.Empty;
            ParameterOption? option = _combo.SelectedItem as ParameterOption;
            if (option == null)
            {
                error = "Pick a value from the list.";
                return false;
            }
            if (!option.IsCustom)
            {
                value = option.Value;
                return true;
            }
            string text = (_customBox.Text ?? string.Empty).Trim();
            if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            {
                value = 0;
                error = RangeText();
                return false;
            }
            if (value < _minimum || value > _maximum)
            {
                value = 0;
                error = RangeText();
                return false;
            }
            return true;
        }

        private string RangeText()
        {
            return "Enter a whole number of " + _unitName + " between " + _minimum.ToString(CultureInfo.InvariantCulture) +
                   " and " + _maximum.ToString(CultureInfo.InvariantCulture) + ", or pick a value from the list.";
        }

        private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_syncing)
            {
                return;
            }
            bool custom = IsCustomSelected;
            _customBox.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;
            if (custom)
            {
                _customBox.Focus();
                _customBox.SelectAll();
            }
        }
    }
}
