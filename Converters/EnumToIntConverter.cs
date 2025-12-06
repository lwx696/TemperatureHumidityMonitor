using System;
using System.Globalization;
using System.Windows.Data;

namespace TemperatureHumidityMonitor.Converters
{
    /// <summary>
    /// 枚举到整数的转换器（用于停止位和校验位）
    /// </summary>
    public class EnumToIntConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value == null) return 0;
            return (int)value;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value == null) return parameter;
            
            if (targetType.IsEnum && value is int intValue)
            {
                return Enum.ToObject(targetType, intValue);
            }
            
            return parameter;
        }
    }
}

