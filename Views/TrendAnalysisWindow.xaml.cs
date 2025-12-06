using System.Windows;

namespace TemperatureHumidityMonitor.Views
{
    public partial class TrendAnalysisWindow : Window
    {
        public TrendAnalysisWindow()
        {
            InitializeComponent();
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
