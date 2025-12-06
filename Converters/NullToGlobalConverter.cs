using System;
using System.Globalization;
using System.Windows.Data;

namespace TemperatureHumidityMonitor.Converters
{
    /// <summary>
    /// 将 null 或空字符串转换为 "全局"，用于设备ID显示
    /// </summary>
    public class NullToGlobalConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value == null || string.IsNullOrWhiteSpace(value.ToString()))
                return "全局";
            return value;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value?.ToString() == "全局")
                return null;
            return value;
        }
    }
}

