using System;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using TemperatureHumidityMonitor.ViewModels;

namespace TemperatureHumidityMonitor.Converters
{
    /// <summary>
    /// 报警状态到颜色的转换器
    /// </summary>
    public class AlarmStatusToBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is AlarmStatus status)
            {
                return status switch
                {
                    AlarmStatus.Normal => new SolidColorBrush(Colors.Green),
                    AlarmStatus.Temperature => new SolidColorBrush(Colors.Red),
                    AlarmStatus.Humidity => new SolidColorBrush(Colors.Red),
                    AlarmStatus.Both => new SolidColorBrush(Colors.DarkRed),
                    _ => new SolidColorBrush(Colors.Gray)
                };
            }

            return new SolidColorBrush(Colors.Gray);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
    
    /// <summary>
    /// 报警级别到颜色的转换器（用于指示灯根据级别显示不同颜色）
    /// </summary>
    public class AlarmLevelToBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is string level)
            {
                return level switch
                {
                    "正常" => new SolidColorBrush(Colors.Green),        // 绿色：正常
                    "预警" => new SolidColorBrush(Colors.Orange),       // 橙色：预警
                    "一般" => new SolidColorBrush(Colors.Red),          // 红色：一般报警
                    "严重" => new SolidColorBrush(Colors.DarkRed),      // 深红色：严重报警
                    _ => new SolidColorBrush(Colors.Gray)               // 灰色：未知状态
                };
            }

            return new SolidColorBrush(Colors.Gray);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
}

