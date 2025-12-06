using System.Windows;

namespace TemperatureHumidityMonitor.Views
{
    public partial class AlarmStatisticsWindow : Window
    {
        public AlarmStatisticsWindow()
        {
            InitializeComponent();
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
