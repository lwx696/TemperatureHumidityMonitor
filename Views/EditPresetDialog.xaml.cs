using System;
using System.Windows;
using TemperatureHumidityMonitor.Models;

namespace TemperatureHumidityMonitor.Views
{
    public partial class EditPresetDialog : Window
    {
        public ThresholdPreset Preset { get; private set; }
        public string PresetName { get; set; } = "";
        public decimal TemperatureThreshold { get; set; }
        public decimal HumidityThreshold { get; set; }

        public EditPresetDialog(ThresholdPreset preset)
        {
            InitializeComponent();
            DataContext = this;
            
            Preset = preset;
            PresetName = preset.Name;
            TemperatureThreshold = preset.TemperatureThreshold;
            HumidityThreshold = preset.HumidityThreshold;

            NameTextBox.Text = PresetName;
            TemperatureTextBox.Text = TemperatureThreshold.ToString();
            HumidityTextBox.Text = HumidityThreshold.ToString();
        }

        private void OkButton_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(NameTextBox.Text))
            {
                MessageBox.Show("预设名称不能为空", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!decimal.TryParse(TemperatureTextBox.Text, out var temp) || !decimal.TryParse(HumidityTextBox.Text, out var hum))
            {
                MessageBox.Show("请输入有效的数值", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            PresetName = NameTextBox.Text;
            TemperatureThreshold = temp;
            HumidityThreshold = hum;

            Preset.Name = PresetName;
            Preset.TemperatureThreshold = TemperatureThreshold;
            Preset.HumidityThreshold = HumidityThreshold;
            Preset.UpdatedAt = DateTime.Now;

            DialogResult = true;
            Close();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
