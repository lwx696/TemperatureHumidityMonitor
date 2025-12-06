using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TemperatureHumidityMonitor.Models;
using TemperatureHumidityMonitor.Services;

namespace TemperatureHumidityMonitor.ViewModels
{
    public partial class DeviceManagementViewModel : ObservableObject
    {
        private readonly IDatabaseService _databaseService;
        private readonly ILoggerService _logger;

        public DeviceManagementViewModel(IDatabaseService databaseService, ILoggerService logger)
        {
            _databaseService = databaseService ?? throw new ArgumentNullException(nameof(databaseService));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            
            Devices = new ObservableCollection<Device>();
        }

        [ObservableProperty]
        private ObservableCollection<Device> _devices;

        [ObservableProperty]
        private Device? _selectedDevice;

        [ObservableProperty]
        private string _statusMessage = "";

        /// <summary>
        /// 加载设备列表
        /// </summary>
        public async Task LoadDevicesAsync()
        {
            try
            {
                StatusMessage = "正在加载设备...";
                var devices = await _databaseService.GetAllDevicesAsync();
                
                Application.Current.Dispatcher.Invoke(() =>
                {
                    Devices.Clear();
                    foreach (var device in devices.OrderBy(d => d.DeviceId))
                    {
                        Devices.Add(device);
                    }
                });

                StatusMessage = $"已加载 {Devices.Count} 个设备";
            }
            catch (Exception ex)
            {
                StatusMessage = $"加载失败: {ex.Message}";
                _logger.Error($"加载设备列表失败: {ex.Message}", ex);
            }
        }

        [RelayCommand]
        private async Task EditDeviceAsync()
        {
            if (SelectedDevice == null)
                return;

            try
            {
                var deviceCopy = new Device
                {
                    DeviceId = SelectedDevice.DeviceId,
                    Name = SelectedDevice.Name,
                    Location = SelectedDevice.Location,
                    Model = SelectedDevice.Model,
                    Protocol = SelectedDevice.Protocol,
                    IpAddress = SelectedDevice.IpAddress,
                    Port = SelectedDevice.Port,
                    SlaveId = SelectedDevice.SlaveId,
                    RegisterAddress = SelectedDevice.RegisterAddress,
                    PollInterval = SelectedDevice.PollInterval,
                    Status = SelectedDevice.Status,
                    LastSeen = SelectedDevice.LastSeen,
                    Enabled = SelectedDevice.Enabled
                };

                var dialog = new Views.EditDeviceDialog(deviceCopy);
                dialog.Owner = Application.Current.MainWindow;
                
                if (dialog.ShowDialog() == true)
                {
                    await _databaseService.UpdateDeviceAsync(dialog.Device);
                    StatusMessage = "设备信息已更新";
                    await LoadDevicesAsync();
                }
            }
            catch (Exception ex)
            {
                StatusMessage = $"更新设备失败: {ex.Message}";
                _logger.Error($"更新设备信息失败: {ex.Message}", ex);
                MessageBox.Show($"更新设备失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        [RelayCommand]
        private async Task DeleteDeviceAsync()
        {
            if (SelectedDevice == null)
                return;

            var result = MessageBox.Show(
                $"确定要删除设备 \"{SelectedDevice.DeviceId}\" 吗？\n名称: {SelectedDevice.Name ?? "未设置"}\n位置: {SelectedDevice.Location ?? "未设置"}\n\n注意：删除后相关的历史数据和报警记录将无法关联到此设备。",
                "确认删除",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (result == MessageBoxResult.Yes)
            {
                try
                {
                    await _databaseService.DeleteDeviceAsync(SelectedDevice.DeviceId);
                    StatusMessage = "设备已删除";
                    SelectedDevice = null;
                    await LoadDevicesAsync();
                }
                catch (Exception ex)
                {
                    StatusMessage = $"删除设备失败: {ex.Message}";
                    _logger.Error($"删除设备失败: {ex.Message}", ex);
                    MessageBox.Show($"删除设备失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        [RelayCommand]
        private async Task RefreshAsync()
        {
            await LoadDevicesAsync();
        }
    }
}

