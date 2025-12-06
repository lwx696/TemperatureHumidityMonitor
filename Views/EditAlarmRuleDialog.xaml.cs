using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using TemperatureHumidityMonitor.Models;
using TemperatureHumidityMonitor.Services;

namespace TemperatureHumidityMonitor.Views
{
    /// <summary>
    /// EditAlarmRuleDialog.xaml 的交互逻辑
    /// </summary>
    public partial class EditAlarmRuleDialog : Window
    {
        public AlarmRule Rule { get; private set; }
        private readonly IDatabaseService? _databaseService;

        public EditAlarmRuleDialog(AlarmRule rule, IDatabaseService? databaseService = null)
        {
            InitializeComponent();
            
            if (rule == null)
                throw new ArgumentNullException(nameof(rule));
            
            _databaseService = databaseService;
            
            // 创建规则的副本，避免直接修改原对象
            // 注意：DeviceId如果为null或空，应该显示为"全部设备"
            Rule = new AlarmRule
            {
                RuleId = rule.RuleId,
                PresetId = rule.PresetId,
                DeviceId = string.IsNullOrWhiteSpace(rule.DeviceId) ? "全部设备" : rule.DeviceId,
                Parameter = rule.Parameter,
                Operator = rule.Operator,
                ThresholdValue = rule.ThresholdValue,
                Level = rule.Level,
                DelaySeconds = rule.DelaySeconds,
                Enabled = rule.Enabled
            };
            
            DataContext = Rule;
            
            // 加载可用设备列表
            Loaded += EditAlarmRuleDialog_Loaded;
        }

        private async void EditAlarmRuleDialog_Loaded(object sender, RoutedEventArgs e)
        {
            if (_databaseService != null)
            {
                try
                {
                    var devices = await _databaseService.GetAllDevicesAsync();
                    var deviceList = new List<string> { "全部设备" };
                    deviceList.AddRange(devices.Where(d => !string.IsNullOrWhiteSpace(d.DeviceId))
                                              .Select(d => d.DeviceId!));
                    
                    DeviceComboBox.ItemsSource = deviceList;
                    
                    // 确保设备ID正确显示（如果为null或空，选择"全部设备"）
                    if (string.IsNullOrWhiteSpace(Rule.DeviceId) || Rule.DeviceId == "全部设备")
                    {
                        DeviceComboBox.SelectedItem = "全部设备";
                        Rule.DeviceId = "全部设备";
                    }
                    else
                    {
                        DeviceComboBox.SelectedItem = Rule.DeviceId;
                    }
                }
                catch (Exception ex)
                {
                    // 如果加载设备列表失败，至少显示"全部设备"
                    DeviceComboBox.ItemsSource = new List<string> { "全部设备" };
                    DeviceComboBox.SelectedItem = "全部设备";
                }
            }
            else
            {
                DeviceComboBox.ItemsSource = new List<string> { "全部设备" };
                DeviceComboBox.SelectedItem = "全部设备";
            }
            
            // 由于使用了SelectedValue绑定，ComboBox应该自动选择正确的值
            // 但为了确保，我们显式设置SelectedValue（在UI完全加载后）
            // 使用Dispatcher确保在UI完全加载后设置
            Dispatcher.BeginInvoke(new System.Action(() =>
            {
                if (!string.IsNullOrWhiteSpace(Rule.Operator))
                {
                    OperatorComboBox.SelectedValue = Rule.Operator;
                }
                
                if (!string.IsNullOrWhiteSpace(Rule.Level))
                {
                    LevelComboBox.SelectedValue = Rule.Level;
                }
                
                // 确保参数ComboBox正确显示值
                if (!string.IsNullOrWhiteSpace(Rule.Parameter))
                {
                    ParameterComboBox.SelectedValue = Rule.Parameter;
                }
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        private void OkButton_Click(object sender, RoutedEventArgs e)
        {
            // 验证输入
            if (string.IsNullOrWhiteSpace(Rule.Parameter))
            {
                MessageBox.Show("请选择监控参数（温度或湿度）", "输入验证", MessageBoxButton.OK, MessageBoxImage.Warning);
                ParameterComboBox.Focus();
                return;
            }

            if (string.IsNullOrWhiteSpace(Rule.Operator))
            {
                MessageBox.Show("请选择操作符（&gt;、&lt;、&gt;=、&lt;=）", "输入验证", MessageBoxButton.OK, MessageBoxImage.Warning);
                OperatorComboBox.Focus();
                return;
            }

            // 验证阈值
            if (string.IsNullOrWhiteSpace(ThresholdTextBox.Text))
            {
                MessageBox.Show("请输入阈值数值", "输入验证", MessageBoxButton.OK, MessageBoxImage.Warning);
                ThresholdTextBox.Focus();
                return;
            }
            
            if (!decimal.TryParse(ThresholdTextBox.Text, out decimal threshold))
            {
                MessageBox.Show($"阈值必须是有效的数值\n当前输入：{ThresholdTextBox.Text}", "输入验证", MessageBoxButton.OK, MessageBoxImage.Warning);
                ThresholdTextBox.SelectAll();
                ThresholdTextBox.Focus();
                return;
            }
            
            // 根据参数类型验证阈值范围
            if (Rule.Parameter == "Temperature")
            {
                if (threshold < -50 || threshold > 150)
                {
                    MessageBox.Show($"温度阈值必须在 -50℃ 至 150℃ 之间\n当前输入：{threshold}℃", "输入验证", MessageBoxButton.OK, MessageBoxImage.Warning);
                    ThresholdTextBox.SelectAll();
                    ThresholdTextBox.Focus();
                    return;
                }
            }
            else if (Rule.Parameter == "Humidity")
            {
                if (threshold < 0 || threshold > 100)
                {
                    MessageBox.Show($"湿度阈值必须在 0%RH 至 100%RH 之间\n当前输入：{threshold}%RH", "输入验证", MessageBoxButton.OK, MessageBoxImage.Warning);
                    ThresholdTextBox.SelectAll();
                    ThresholdTextBox.Focus();
                    return;
                }
            }
            Rule.ThresholdValue = threshold;

            // 验证级别
            if (string.IsNullOrWhiteSpace(Rule.Level))
            {
                MessageBox.Show("请选择报警级别（预警、一般、严重）", "输入验证", MessageBoxButton.OK, MessageBoxImage.Warning);
                LevelComboBox.Focus();
                return;
            }

            // 验证持续时间
            if (string.IsNullOrWhiteSpace(DelaySecondsTextBox.Text))
            {
                MessageBox.Show("请输入持续时间（秒）", "输入验证", MessageBoxButton.OK, MessageBoxImage.Warning);
                DelaySecondsTextBox.Focus();
                return;
            }
            
            if (!int.TryParse(DelaySecondsTextBox.Text, out int delaySeconds) || delaySeconds < 0)
            {
                MessageBox.Show($"持续时间必须是大于等于 0 的整数\n当前输入：{DelaySecondsTextBox.Text}", "输入验证", MessageBoxButton.OK, MessageBoxImage.Warning);
                DelaySecondsTextBox.SelectAll();
                DelaySecondsTextBox.Focus();
                return;
            }
            
            // 验证持续时间上限（最多 1 小时）
            if (delaySeconds > 3600)
            {
                MessageBox.Show($"持续时间不能超过 3600 秒（1 小时）\n当前输入：{delaySeconds} 秒", "输入验证", MessageBoxButton.OK, MessageBoxImage.Warning);
                DelaySecondsTextBox.SelectAll();
                DelaySecondsTextBox.Focus();
                return;
            }
            Rule.DelaySeconds = delaySeconds;

            // 从ComboBox获取操作符和级别值（确保获取最新值）
            if (OperatorComboBox.SelectedValue != null)
            {
                Rule.Operator = OperatorComboBox.SelectedValue.ToString() ?? Rule.Operator;
            }
            
            if (LevelComboBox.SelectedValue != null)
            {
                Rule.Level = LevelComboBox.SelectedValue.ToString() ?? Rule.Level;
            }
            
            // 处理设备ID（如果为空或"全部设备"，则设为null）
            if (string.IsNullOrWhiteSpace(Rule.DeviceId) || Rule.DeviceId == "全部设备")
            {
                Rule.DeviceId = null;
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

