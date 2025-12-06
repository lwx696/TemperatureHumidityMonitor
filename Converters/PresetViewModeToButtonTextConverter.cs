using System;
using System.Globalization;
using System.Windows.Data;

namespace TemperatureHumidityMonitor.Converters
{
    /// <summary>
    /// 将预设视图模式转换为按钮文字
    /// </summary>
    public class PresetViewModeToButtonTextConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is bool isPresetViewMode)
            {
                return isPresetViewMode ? "+ 添加到当前预设" : "+ 添加到全局规则";
            }
            return "+ 添加规则";
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
    
    /// <summary>
    /// 将预设视图模式转换为按钮启用状态
    /// </summary>
    public class PresetViewModeToButtonEnabledConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            // 如果是预设视图模式，需要检查是否选中了预设
            // 如果是全局规则视图，始终启用
            if (value is bool isPresetViewMode)
            {
                // 这个转换器需要配合 SelectedPreset 使用，暂时返回 true
                // 实际启用状态在 ViewModel 中通过 CanAddRule 属性控制
                return true;
            }
            return true;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
    
    /// <summary>
    /// 将预设视图模式转换为工具提示文字
    /// </summary>
    public class PresetViewModeToToolTipConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is bool isPresetViewMode)
            {
                return isPresetViewMode 
                    ? "将规则添加到当前选中的预设（需要先选择预设）" 
                    : "将规则添加到全局规则（不归属任何预设）";
            }
            return "添加新的报警规则";
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
}

