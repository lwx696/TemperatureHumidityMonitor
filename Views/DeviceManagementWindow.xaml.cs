using System;
using System.Windows;
using TemperatureHumidityMonitor.Models;
using TemperatureHumidityMonitor.Services;
using TemperatureHumidityMonitor.ViewModels;

namespace TemperatureHumidityMonitor.Views
{
    /// <summary>
    /// DeviceManagementWindow.xaml 的交互逻辑
    /// </summary>
    public partial class DeviceManagementWindow : Window
    {
        private readonly DeviceManagementViewModel _viewModel;

        public DeviceManagementWindow(IDatabaseService databaseService, ILoggerService logger)
        {
            InitializeComponent();
            
            _viewModel = new DeviceManagementViewModel(databaseService, logger);
            DataContext = _viewModel;
            
            Loaded += DeviceManagementWindow_Loaded;
        }

        private async void DeviceManagementWindow_Loaded(object sender, RoutedEventArgs e)
        {
            await _viewModel.LoadDevicesAsync();
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
            Close();
        }
    }
}

