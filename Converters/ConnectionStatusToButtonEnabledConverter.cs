using System;
using System.Globalization;
using System.Windows.Data;
using TemperatureHumidityMonitor.Models;

namespace TemperatureHumidityMonitor.Converters
{
    /// <summary>
    /// 连接状态到按钮启用状态的转换器
    /// 仅在断开状态时启用连接按钮
    /// </summary>
    public class ConnectionStatusToButtonEnabledConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is ConnectionStatus status)
            {
                // 仅在断开状态时启用连接按钮（连接中状态不能连接）
                return status == ConnectionStatus.Disconnected;
            }
            return false;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
}

