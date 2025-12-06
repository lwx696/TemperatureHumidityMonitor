using System;
using System.Globalization;
using System.Windows.Data;

namespace TemperatureHumidityMonitor.Converters
{
    /// <summary>
    /// 温湿度显示转换器 - 当值为 -999 时显示"—"
    /// </summary>
    public class TemperatureHumidityDisplayConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is decimal decimalValue)
            {
                // -999 表示断开连接，显示"—"
                if (decimalValue == -999m)
                {
                    return "—";
                }
                
                // 使用参数来格式化数值
                if (parameter is string format && !string.IsNullOrEmpty(format))
                {
                    try
                    {
                        return decimalValue.ToString(format, culture);
                    }
                    catch
                    {
                        // 格式错误时使用默认格式
                        return decimalValue.ToString("F2", culture);
                    }
                }
                
                // 默认格式：保留两位小数
                return decimalValue.ToString("F2", culture);
            }
            
            return "—";
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
}

