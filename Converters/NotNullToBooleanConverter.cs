using System;
using System.Globalization;
using System.Windows.Data;

namespace TemperatureHumidityMonitor.Converters
{
    /// <summary>
    /// 将非空对象转换为布尔值的转换器（用于按钮启用状态）
    /// </summary>
    public class NotNullToBooleanConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return value != null;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
}

