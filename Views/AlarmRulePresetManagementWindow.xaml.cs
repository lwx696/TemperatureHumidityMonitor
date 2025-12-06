using System;
using System.Reflection;
using System.Windows;
using TemperatureHumidityMonitor.Models;
using TemperatureHumidityMonitor.Services;
using TemperatureHumidityMonitor.ViewModels;

namespace TemperatureHumidityMonitor.Views
{
    /// <summary>
    /// 报警规则预设管理窗口（整合版）
    /// </summary>
    public partial class AlarmRulePresetManagementWindow : Window
    {
        private readonly AlarmRulePresetManagementViewModel _viewModel;

        /// <summary>
        /// 预设加载成功事件（用于通知主界面更新阈值上限）
        /// </summary>
        public event EventHandler? PresetLoaded;

        public AlarmRulePresetManagementWindow(IDatabaseService databaseService, ILoggerService logger)
        {
            InitializeComponent();
            _viewModel = new AlarmRulePresetManagementViewModel(databaseService, logger);
            DataContext = _viewModel;
            
            // 订阅预设加载事件
            _viewModel.PresetLoaded += (s, e) =>
            {
                PresetLoaded?.Invoke(this, EventArgs.Empty);
            };
            
            Loaded += async (s, e) =>
            {
                await _viewModel.InitializeAsync();
            };
        }


        /// <summary>
        /// DataGrid 右键点击事件 - 确保右键点击时选中行
        /// </summary>
        private void DataGrid_PreviewMouseRightButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (sender is System.Windows.Controls.DataGrid dataGrid)
            {
                // 获取鼠标位置下的元素
                var hit = System.Windows.Media.VisualTreeHelper.HitTest(dataGrid, e.GetPosition(dataGrid));
                if (hit?.VisualHit != null)
                {
                    // 查找 DataGridRow
                    var row = FindParent<System.Windows.Controls.DataGridRow>(hit.VisualHit);
                    if (row != null && row.Item is Models.AlarmRule rule)
                    {
                        // 选中该行
                        dataGrid.SelectedItem = rule;
                        _viewModel.SelectedRule = rule;
                    }
                }
            }
        }

        /// <summary>
        /// 查找父级元素
        /// </summary>
        private static T? FindParent<T>(System.Windows.DependencyObject? child) where T : System.Windows.DependencyObject
        {
            var parent = System.Windows.Media.VisualTreeHelper.GetParent(child);
            while (parent != null)
            {
                if (parent is T parentOfType)
                    return parentOfType;
                parent = System.Windows.Media.VisualTreeHelper.GetParent(parent);
            }
            return null;
        }

        /// <summary>
        /// DataGrid 按键事件 - 支持 Delete 键删除规则
        /// </summary>
        private void DataGrid_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Delete)
            {
                if (sender is System.Windows.Controls.DataGrid dataGrid && dataGrid.SelectedItem != null)
                {
                    // 触发删除命令
                    if (_viewModel.DeleteRuleCommand.CanExecute(null))
                    {
                        _viewModel.DeleteRuleCommand.Execute(null);
                        e.Handled = true; // 阻止默认删除行为
                    }
                }
            }
        }
        
        /// <summary>
        /// DataGrid 双击事件 - 支持双击编辑规则
        /// </summary>
        private async void DataGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (sender is System.Windows.Controls.DataGrid dataGrid && dataGrid.SelectedItem is Models.AlarmRule rule)
            {
                // 确保点击的是数据行，而不是表头或空白区域
                var hit = System.Windows.Media.VisualTreeHelper.HitTest(dataGrid, e.GetPosition(dataGrid));
                if (hit?.VisualHit != null)
                {
                    var row = FindParent<System.Windows.Controls.DataGridRow>(hit.VisualHit);
                    if (row != null && row.Item is Models.AlarmRule)
                    {
                        // 选中该规则
                        _viewModel.SelectedRule = rule;
                        
                        // 打开编辑对话框
                        await OpenEditRuleDialog();
                        e.Handled = true;
                    }
                }
            }
        }

        /// <summary>
        /// 删除按钮点击事件
        /// </summary>
        private void DeleteButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is System.Windows.Controls.Button button && button.Tag is Models.AlarmRule rule)
            {
                // 选中该规则
                _viewModel.SelectedRule = rule;
                
                // 触发删除命令
                if (_viewModel.DeleteRuleCommand.CanExecute(null))
                {
                    _viewModel.DeleteRuleCommand.Execute(null);
                }
            }
        }
        
        /// <summary>
        /// 启用/禁用复选框点击事件
        /// </summary>
        private async void CheckBox_Enabled_Click(object sender, RoutedEventArgs e)
        {
            if (sender is System.Windows.Controls.CheckBox checkBox && checkBox.Tag is Models.AlarmRule rule)
            {
                // 选中该规则
                _viewModel.SelectedRule = rule;
                
                // 触发切换启用状态命令
                if (_viewModel.ToggleRuleEnabledCommand.CanExecute(rule))
                {
                    await _viewModel.ToggleRuleEnabledCommand.ExecuteAsync(rule);
                }
            }
        }
        
        /// <summary>
        /// 编辑规则菜单项点击事件 - 打开编辑对话框
        /// </summary>
        private async void EditRuleMenuItem_Click(object sender, RoutedEventArgs e)
        {
            await OpenEditRuleDialog();
        }
        
        /// <summary>
        /// 打开编辑规则对话框
        /// </summary>
        private async System.Threading.Tasks.Task OpenEditRuleDialog()
        {
            // 确保 SelectedRule 已设置
            if (_viewModel.SelectedRule == null)
            {
                MessageBox.Show("请先选择要编辑的规则", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                // 打开编辑对话框
                // 通过反射获取 DatabaseService
                var databaseServiceField = typeof(AlarmRulePresetManagementViewModel).GetField("_databaseService", 
                    BindingFlags.NonPublic | BindingFlags.Instance);
                var databaseService = databaseServiceField?.GetValue(_viewModel) as IDatabaseService;
                
                var dialog = new EditAlarmRuleDialog(_viewModel.SelectedRule, databaseService);
                dialog.Owner = this;
                
                if (dialog.ShowDialog() == true)
                {
                    // 用户点击了确定，保存修改
                    var editedRule = dialog.Rule;
                    
                    // 调用保存命令
                    if (_viewModel.SaveEditedRuleCommand.CanExecute(editedRule))
                    {
                        await _viewModel.SaveEditedRuleCommand.ExecuteAsync(editedRule);
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"打开编辑对话框失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}

