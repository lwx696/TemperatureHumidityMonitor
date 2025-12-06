using System;
using System.Windows;
using TemperatureHumidityMonitor.Models;

namespace TemperatureHumidityMonitor.Views
{
    /// <summary>
    /// EditDeviceDialog.xaml 的交互逻辑
    /// </summary>
    public partial class EditDeviceDialog : Window
    {
        public Device Device { get; private set; }

        public EditDeviceDialog(Device device)
        {
            InitializeComponent();
            
            if (device == null)
                throw new ArgumentNullException(nameof(device));
            
            Device = device;
            DataContext = Device;
        }

        private void OkButton_Click(object sender, RoutedEventArgs e)
        {
            // 验证输入
            if (string.IsNullOrWhiteSpace(Device.DeviceId))
            {
                MessageBox.Show("设备ID不能为空", "验证失败", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // 验证端口号
            if (!string.IsNullOrWhiteSpace(PortTextBox.Text))
            {
                if (!int.TryParse(PortTextBox.Text, out int port) || port < 1 || port > 65535)
                {
                    MessageBox.Show("端口号必须是1-65535之间的整数", "验证失败", MessageBoxButton.OK, MessageBoxImage.Warning);
                    PortTextBox.Focus();
                    return;
                }
                Device.Port = port;
            }
            else
            {
                Device.Port = null;
            }

            // 验证从站ID
            if (!string.IsNullOrWhiteSpace(SlaveIdTextBox.Text))
            {
                if (!byte.TryParse(SlaveIdTextBox.Text, out byte slaveId) || slaveId < 1 || slaveId > 247)
                {
                    MessageBox.Show("从站ID必须是1-247之间的整数", "验证失败", MessageBoxButton.OK, MessageBoxImage.Warning);
                    SlaveIdTextBox.Focus();
                    return;
                }
                Device.SlaveId = slaveId;
            }
            else
            {
                Device.SlaveId = null;
            }

            DialogResult = true;
            Close();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}

