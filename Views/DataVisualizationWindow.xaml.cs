using System.Windows;
using TemperatureHumidityMonitor.ViewModels;
using TemperatureHumidityMonitor.Services;
using TemperatureHumidityMonitor.Models;

namespace TemperatureHumidityMonitor.Views
{
    /// <summary>
    /// DataVisualizationWindow.xaml 的交互逻辑
    /// </summary>
    public partial class DataVisualizationWindow : Window
    {
        public DataVisualizationWindow(IDatabaseService databaseService, ILoggerService logger)
        {
            InitializeComponent();
            
            // 创建ViewModel
            DataContext = new DataVisualizationViewModel(databaseService, logger);
        }

        /// <summary>
        /// 关闭按钮点击事件
        /// </summary>
        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            this.Close();
        }
    }
}
