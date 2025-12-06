using System;
using System.Globalization;
using System.Windows.Data;
using TemperatureHumidityMonitor.Models;

namespace TemperatureHumidityMonitor.Converters
{
    /// <summary>
    /// 连接状态到断开按钮启用状态的转换器
    /// 仅在已连接状态时启用断开按钮
    /// </summary>
    public class ConnectionStatusToDisconnectButtonEnabledConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is ConnectionStatus status)
            {
                // 在已连接或连接中状态时都可以断开连接
                return status == ConnectionStatus.Connected || status == ConnectionStatus.Connecting;
            }
            return false;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
}

