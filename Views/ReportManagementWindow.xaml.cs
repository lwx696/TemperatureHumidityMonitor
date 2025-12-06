using System.Windows;
using TemperatureHumidityMonitor.ViewModels;
using TemperatureHumidityMonitor.Services;
using TemperatureHumidityMonitor.Models;

namespace TemperatureHumidityMonitor.Views
{
    /// <summary>
    /// ReportManagementWindow.xaml 的交互逻辑
    /// </summary>
    public partial class ReportManagementWindow : Window
    {
        public ReportManagementWindow(IDatabaseService databaseService, ILoggerService logger)
        {
            InitializeComponent();
            DataContext = new ReportManagementViewModel(databaseService, logger);
        }
    }
}
