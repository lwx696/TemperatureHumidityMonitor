using System;
using System.Globalization;
using System.Windows.Data;

namespace TemperatureHumidityMonitor.Converters
{
    /// <summary>
    /// 参数英文到中文转换器
    /// Temperature -> 温度, Humidity -> 湿度
    /// </summary>
    public class ParameterToChineseConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is string param)
            {
                return param switch
                {
                    "Temperature" => "温度",
                    "Humidity" => "湿度",
                    _ => param
                };
            }
            return value;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is string param)
            {
                return param switch
                {
                    "温度" => "Temperature",
                    "湿度" => "Humidity",
                    _ => param
                };
            }
            return value;
        }
    }
}

