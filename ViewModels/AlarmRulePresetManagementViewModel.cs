using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.VisualBasic;
using TemperatureHumidityMonitor.Models;
using TemperatureHumidityMonitor.Services;

namespace TemperatureHumidityMonitor.ViewModels
{
    /// <summary>
    /// 报警规则预设管理 ViewModel（整合版）
    /// </summary>
    public partial class AlarmRulePresetManagementViewModel : ObservableObject
    {
        private readonly IDatabaseService _databaseService;
        private readonly ILoggerService _logger;
        private AlarmRuleService? _alarmRuleService;
        private AlarmRulePresetService? _alarmRulePresetService;
        
        // 撤销/重做功能
        private readonly Stack<List<AlarmRule>> _undoStack = new Stack<List<AlarmRule>>();
        private readonly Stack<List<AlarmRule>> _redoStack = new Stack<List<AlarmRule>>();
        private const int MaxUndoSteps = 20;

        public AlarmRulePresetManagementViewModel(IDatabaseService databaseService, ILoggerService logger)
        {
            _databaseService = databaseService ?? throw new ArgumentNullException(nameof(databaseService));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            
            AlarmRules = new ObservableCollection<AlarmRule>();
            Presets = new ObservableCollection<AlarmRulePreset>();
            
            // 当前编辑的规则（用于规则配置区）
            CurrentRule = new AlarmRule
            {
                PresetId = 0, // 临时对象，PresetId 会在创建时从 SelectedPreset 获取
                Parameter = "Temperature",
                Operator = ">",
                ThresholdValue = 30m,
                Level = "一般",
                DelaySeconds = 0,
                Enabled = true
            };
            SelectedDeviceId = "全部设备";
            
            // 初始化撤销/重做状态
            UpdateUndoRedoState();
            
            // 初始化 CanAddRule 状态
            UpdateCanAddRule();
        }

        #region 预设列表相关

        [ObservableProperty]
        private ObservableCollection<AlarmRulePreset> _presets;

        [ObservableProperty]
        private AlarmRulePreset? _selectedPreset;
        
        /// <summary>
        /// 当前编辑状态提示
        /// </summary>
        [ObservableProperty]
        private string _currentEditStatus = "请选择一个预设";
        
        private bool _canAddRule;
        
        /// <summary>
        /// 是否可以添加规则（必须选中预设）
        /// </summary>
        public bool CanAddRule
        {
            get => _canAddRule;
            private set => SetProperty(ref _canAddRule, value);
        }
        
        /// <summary>
        /// 更新 CanAddRule 状态
        /// </summary>
        private void UpdateCanAddRule()
        {
            CanAddRule = SelectedPreset != null;
        }

        #endregion

        #region 规则列表相关

        [ObservableProperty]
        private ObservableCollection<AlarmRule> _alarmRules;

        [ObservableProperty]
        private AlarmRule? _selectedRule;

        #endregion

        #region 规则配置区相关

        [ObservableProperty]
        private AlarmRule _currentRule;

        [ObservableProperty]
        private List<string> _availableDevices = new List<string>();

        [ObservableProperty]
        private string? _selectedDeviceId;

        partial void OnSelectedDeviceIdChanged(string? value)
        {
            if (CurrentRule != null)
            {
                var deviceId = (value == "全部设备" || string.IsNullOrWhiteSpace(value)) ? null : value;
                if (CurrentRule.DeviceId != deviceId)
                {
                    CurrentRule.DeviceId = deviceId;
                }
            }
        }

        partial void OnCurrentRuleChanged(AlarmRule value)
        {
            // 当CurrentRule变化时，同步更新SelectedDeviceId
            if (value != null && AvailableDevices.Count > 0)
            {
                var deviceId = string.IsNullOrWhiteSpace(value.DeviceId) ? "全部设备" : value.DeviceId;
                if (SelectedDeviceId != deviceId)
                {
                    SelectedDeviceId = deviceId;
                }
            }
        }

        #endregion

        #region 状态消息

        [ObservableProperty]
        private string _statusMessage = "";

        #endregion

        /// <summary>
        /// 加载预设列表
        /// </summary>
        public async Task LoadPresetsAsync()
        {
            try
            {
                StatusMessage = "正在加载预设列表...";
                _alarmRulePresetService = _databaseService.GetAlarmRulePresetService();
                
                if (_alarmRulePresetService == null)
                {
                    StatusMessage = "无法获取预设服务";
                    return;
                }

                var presets = await _alarmRulePresetService.GetAllPresetsAsync();
                
                Application.Current.Dispatcher.Invoke(() =>
                {
                    Presets.Clear();
                    foreach (var preset in presets.OrderByDescending(p => p.IsDefault).ThenByDescending(p => p.UpdatedAt))
                    {
                        Presets.Add(preset);
                    }
                    
                    // 如果选中了预设，重新选中
                    if (SelectedPreset != null)
                    {
                        SelectedPreset = Presets.FirstOrDefault(p => p.PresetId == SelectedPreset.PresetId);
                    }
                });

                StatusMessage = $"已加载 {Presets.Count} 个预设";
            }
            catch (Exception ex)
            {
                StatusMessage = $"加载预设失败: {ex.Message}";
                _logger.Error($"加载预设列表失败: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// 加载报警规则列表（根据当前视图模式）
        /// </summary>
        public async Task LoadRulesAsync()
        {
            try
            {
                StatusMessage = "正在加载规则列表...";
                _alarmRuleService = _databaseService.GetAlarmRuleService();
                
                if (_alarmRuleService == null)
                {
                    StatusMessage = "无法获取报警规则服务";
                    _logger.Error("无法获取报警规则服务");
                    return;
                }

                List<AlarmRule> rules;
                
                if (SelectedPreset != null)
                {
                    var presetId = SelectedPreset.PresetId;
                    _logger.Info($"开始加载预设 {presetId} 的规则列表...");
                    
                    // 加载当前预设的规则
                    rules = await _alarmRuleService.GetRulesByPresetIdAsync(presetId);
                    
                    _logger.Info($"从数据库加载到 {rules.Count} 条规则（预设ID: {presetId}）");
                    
                    UpdateCurrentEditStatus();
                }
                else
                {
                    // 未选择预设，返回空列表
                    rules = new List<AlarmRule>();
                    CurrentEditStatus = "请选择一个预设";
                    _logger.Info("未选择预设，返回空规则列表");
                }
                
                Application.Current.Dispatcher.Invoke(() =>
                {
                    AlarmRules.Clear();
                    foreach (var rule in rules.OrderBy(r => r.RuleId))
                    {
                        AlarmRules.Add(rule);
                    }
                });

                var ruleCount = AlarmRules.Count;
                StatusMessage = $"已加载 {ruleCount} 条规则";
                _logger.Info($"规则列表已更新，当前显示 {ruleCount} 条规则");
                
                // 更新状态提示和预设规则数量
                UpdateCurrentEditStatus();
                
                // 如果选中了预设，更新预设的规则数量
                if (SelectedPreset != null)
                {
                    Application.Current.Dispatcher.Invoke(() =>
                    {
                        // 更新预设的规则列表（用于显示规则数量）
                        var preset = Presets.FirstOrDefault(p => p.PresetId == SelectedPreset.PresetId);
                        if (preset != null)
                        {
                            // 将当前规则列表转换为模板列表
                            preset.Rules = AlarmRules.Select(r => new AlarmRuleTemplate
                            {
                                DeviceId = r.DeviceId,
                                Parameter = r.Parameter,
                                Operator = r.Operator,
                                ThresholdValue = r.ThresholdValue,
                                Level = r.Level,
                                DelaySeconds = r.DelaySeconds,
                                Enabled = r.Enabled
                            }).ToList();
                            
                            // 同时更新 SelectedPreset 的规则列表
                            SelectedPreset.Rules = preset.Rules;
                            
                            // 触发属性变化通知，更新UI显示
                            OnPropertyChanged(nameof(Presets));
                            OnPropertyChanged(nameof(SelectedPreset));
                        }
                    });
                }
            }
            catch (Exception ex)
            {
                var errorMsg = $"加载规则失败: {ex.Message}";
                if (ex.InnerException != null)
                {
                    errorMsg += $"\n内部错误: {ex.InnerException.Message}";
                }
                StatusMessage = errorMsg;
                _logger.Error($"加载报警规则列表失败: {ex.Message}", ex);
                MessageBox.Show(errorMsg, "加载规则失败", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        
        /// <summary>
        /// 更新当前编辑状态提示
        /// </summary>
        private void UpdateCurrentEditStatus()
        {
            if (SelectedPreset != null)
            {
                var ruleCount = AlarmRules.Count;
                CurrentEditStatus = $"当前预设：{SelectedPreset.Name}（共 {ruleCount} 条规则）";
            }
            else
            {
                CurrentEditStatus = "请选择一个预设";
            }
        }
        
        /// <summary>
        /// 刷新预设的规则数量（从数据库重新加载预设的规则列表）
        /// </summary>
        private async Task RefreshPresetRulesCountAsync()
        {
            if (SelectedPreset == null)
                return;
                
            try
            {
                if (_alarmRulePresetService == null)
                {
                    _alarmRulePresetService = _databaseService.GetAlarmRulePresetService();
                }
                
                if (_alarmRulePresetService != null)
                {
                    // 重新加载预设以更新规则数量
                    var updatedPreset = await _alarmRulePresetService.GetPresetByIdAsync(SelectedPreset.PresetId);
                    if (updatedPreset != null)
                    {
                        Application.Current.Dispatcher.Invoke(() =>
                        {
                            // 更新预设列表中的预设规则数量
                            var preset = Presets.FirstOrDefault(p => p.PresetId == updatedPreset.PresetId);
                            if (preset != null)
                            {
                                preset.Rules = updatedPreset.Rules;
                                // 触发属性变化通知，更新UI显示
                                OnPropertyChanged(nameof(Presets));
                            }
                            
                            // 更新选中预设的规则列表
                            if (SelectedPreset != null && SelectedPreset.PresetId == updatedPreset.PresetId)
                            {
                                SelectedPreset.Rules = updatedPreset.Rules;
                                // 触发属性变化通知
                                OnPropertyChanged(nameof(SelectedPreset));
                            }
                        });
                        
                        // 更新状态提示
                        UpdateCurrentEditStatus();
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.Warning($"刷新预设规则数量失败: {ex.Message}");
            }
        }

        /// <summary>
        /// 加载可用设备列表
        /// </summary>
        public async Task LoadAvailableDevicesAsync()
        {
            try
            {
                var devices = await _databaseService.GetAllDevicesAsync();
                var deviceList = new List<string> { "全部设备" };
                deviceList.AddRange(devices.Where(d => !string.IsNullOrWhiteSpace(d.DeviceId))
                                          .Select(d => d.DeviceId!));
                
                Application.Current.Dispatcher.Invoke(() =>
                {
                    AvailableDevices = deviceList;
                    // 如果SelectedDeviceId不在列表中，设置为"全局"
                    if (SelectedDeviceId == null || !AvailableDevices.Contains(SelectedDeviceId))
                    {
                        SelectedDeviceId = "全部设备";
                    }
                });
            }
            catch (Exception ex)
            {
                _logger.Error($"加载设备列表失败: {ex.Message}", ex);
                AvailableDevices = new List<string> { "全部设备" };
                SelectedDeviceId = "全部设备";
            }
        }

        /// <summary>
        /// 初始化加载数据
        /// </summary>
        public async Task InitializeAsync()
        {
            await LoadAvailableDevicesAsync();
            await LoadPresetsAsync();
            
            // 如果没有预设，自动创建默认预设
            if (Presets.Count == 0)
            {
                await EnsureDefaultPresetExistsAsync();
            }
            
            // 自动选中默认预设或第一个预设
            if (SelectedPreset == null)
            {
                SelectedPreset = Presets.FirstOrDefault(p => p.IsDefault) ?? Presets.FirstOrDefault();
            }
            
            await LoadRulesAsync();
        }
        
        /// <summary>
        /// 确保默认预设存在
        /// </summary>
        private async Task EnsureDefaultPresetExistsAsync()
        {
            try
            {
                if (_alarmRulePresetService == null)
                {
                    _alarmRulePresetService = _databaseService.GetAlarmRulePresetService();
                }
                
                if (_alarmRulePresetService == null)
                {
                    _logger.Warning("无法获取预设服务，无法创建默认预设");
                    return;
                }
                
                // 创建默认预设
                var defaultPreset = new AlarmRulePreset
                {
                    Name = "默认配置",
                    Description = "系统自动创建的默认预设",
                    CreatedAt = DateTime.Now,
                    UpdatedAt = DateTime.Now,
                    IsDefault = true,
                    Rules = new List<AlarmRuleTemplate>() // 初始为空
                };
                
                await _alarmRulePresetService.SavePresetAsync(defaultPreset);
                _logger.Info("已创建默认预设");
                
                // 刷新预设列表
                await LoadPresetsAsync();
                
                // 选中默认预设
                SelectedPreset = Presets.FirstOrDefault(p => p.IsDefault);
                UpdateCanAddRule();
            }
            catch (Exception ex)
            {
                _logger.Error($"创建默认预设失败: {ex.Message}", ex);
            }
        }

        partial void OnSelectedPresetChanged(AlarmRulePreset? value)
        {
            // 加载预设关联的实际规则
            if (value != null)
            {
                _logger.Info($"预设选择已更改: PresetId={value.PresetId}, Name={value.Name}");
                UpdateCurrentEditStatus();
                
                // 立即清空规则列表，显示加载状态
                Application.Current.Dispatcher.Invoke(() =>
                {
                    AlarmRules.Clear();
                    StatusMessage = "正在加载规则...";
                });
                
                // 异步加载规则
                _ = LoadRulesAsync(); // 异步调用，不等待
            }
            else
            {
                // 清除选择时，清空规则列表
                _logger.Info("预设选择已清除");
                Application.Current.Dispatcher.Invoke(() =>
                {
                    AlarmRules.Clear();
                    CurrentEditStatus = "请选择一个预设";
                    StatusMessage = "未选择预设";
                });
            }
            // 更新 CanAddRule 状态
            UpdateCanAddRule();
        }

        partial void OnSelectedRuleChanged(AlarmRule? value)
        {
            if (value != null)
            {
                // 当选中规则时，将规则信息加载到规则配置区
                CurrentRule = new AlarmRule
                {
                    RuleId = value.RuleId,
                    PresetId = value.PresetId, // 保持 PresetId
                    DeviceId = value.DeviceId,
                    Parameter = value.Parameter,
                    Operator = value.Operator,
                    ThresholdValue = value.ThresholdValue,
                    Level = value.Level,
                    DelaySeconds = value.DelaySeconds,
                    Enabled = value.Enabled
                };
                // 同步设备ID选择
                SelectedDeviceId = string.IsNullOrWhiteSpace(value.DeviceId) ? "全部设备" : value.DeviceId;
            }
            else
            {
                // 清除选择时，重置为默认值
                CurrentRule = new AlarmRule
                {
                    PresetId = 0, // 临时对象
                    Parameter = "Temperature",
                    Operator = ">",
                    ThresholdValue = 30m,
                    Level = "一般",
                    DelaySeconds = 0,
                    Enabled = true
                };
                SelectedDeviceId = "全部设备";
            }
        }

        #region 规则编辑命令

        /// <summary>
        /// 保存当前规则列表状态到撤销栈
        /// </summary>
        private void SaveStateForUndo()
        {
            try
            {
                // 保存当前规则列表的深拷贝
                var currentState = AlarmRules.Select(r => new AlarmRule
                {
                    RuleId = r.RuleId,
                    DeviceId = r.DeviceId,
                    Parameter = r.Parameter,
                    Operator = r.Operator,
                    ThresholdValue = r.ThresholdValue,
                    Level = r.Level,
                    DelaySeconds = r.DelaySeconds,
                    Enabled = r.Enabled
                }).ToList();

                _undoStack.Push(currentState);
                
                // 限制撤销栈大小
                if (_undoStack.Count > MaxUndoSteps)
                {
                    var tempStack = new Stack<List<AlarmRule>>();
                    for (int i = 0; i < MaxUndoSteps; i++)
                    {
                        tempStack.Push(_undoStack.Pop());
                    }
                    _undoStack.Clear();
                    while (tempStack.Count > 0)
                    {
                        _undoStack.Push(tempStack.Pop());
                    }
                }
                
                // 执行操作后清空重做栈
                _redoStack.Clear();
                UpdateUndoRedoState();
            }
            catch (Exception ex)
            {
                _logger.Warning($"保存撤销状态失败: {ex.Message}");
            }
        }

        /// <summary>
        /// 新建规则 - 使用规则配置区创建规则
        /// </summary>
        [RelayCommand]
        private async Task AddRuleAsync()
        {
            try
            {
                _logger.Info("开始添加规则...");
                
                // 验证规则配置区的输入
                if (string.IsNullOrWhiteSpace(CurrentRule.Parameter))
                {
                    MessageBox.Show("请选择监控参数", "输入错误", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                // 保存当前状态用于撤销
                SaveStateForUndo();

                if (_alarmRuleService == null)
                {
                    _alarmRuleService = _databaseService.GetAlarmRuleService();
                }

                if (_alarmRuleService == null)
                {
                    MessageBox.Show("无法获取报警规则服务", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                // 必须选中预设才能添加规则
                if (SelectedPreset == null)
                {
                    MessageBox.Show("请先选择一个预设", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                
                // 从规则配置区创建新规则，自动绑定到当前预设
                var presetId = SelectedPreset.PresetId;
                var newRule = new AlarmRule
                {
                    PresetId = presetId, // 强制绑定到当前预设
                    DeviceId = string.IsNullOrWhiteSpace(CurrentRule.DeviceId) ? null : CurrentRule.DeviceId.Trim(),
                    Parameter = CurrentRule.Parameter ?? "Temperature",
                    Operator = CurrentRule.Operator ?? ">",
                    ThresholdValue = CurrentRule.ThresholdValue,
                    Level = CurrentRule.Level ?? "一般",
                    DelaySeconds = CurrentRule.DelaySeconds,
                    Enabled = CurrentRule.Enabled
                };
                
                // 验证 PresetId 是否有效
                if (presetId <= 0)
                {
                    MessageBox.Show($"无效的预设ID: {presetId}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                _logger.Info($"准备保存规则到预设 {presetId}: Parameter={newRule.Parameter}, Threshold={newRule.ThresholdValue}");

                // 保存规则到数据库
                await _alarmRuleService.SaveRuleAsync(newRule);
                
                _logger.Info($"规则保存成功: RuleId={newRule.RuleId}");
                
                // 刷新规则列表
                await LoadRulesAsync();
                
                // 更新预设的规则数量（刷新预设列表以更新规则数量显示）
                await RefreshPresetRulesCountAsync();
                
                StatusMessage = $"规则已添加到预设 '{SelectedPreset.Name}'";
                
                // 高亮显示新添加的规则（通过选中它）
                Application.Current.Dispatcher.Invoke(() =>
                {
                    SelectedRule = AlarmRules.FirstOrDefault(r => r.RuleId == newRule.RuleId);
                });
                
                // 重置规则配置区（注意：不设置 PresetId，因为它是配置区的临时对象）
                CurrentRule = new AlarmRule
                {
                    PresetId = 0, // 临时对象，PresetId 会在创建时从 SelectedPreset 获取
                    Parameter = "Temperature",
                    Operator = ">",
                    ThresholdValue = 30m,
                    Level = "一般",
                    DelaySeconds = 0,
                    Enabled = true
                };
                SelectedDeviceId = "全部设备";
            }
            catch (Exception ex)
            {
                var errorMsg = $"添加规则失败: {ex.Message}";
                if (ex.InnerException != null)
                {
                    errorMsg += $"\n内部错误: {ex.InnerException.Message}";
                }
                StatusMessage = errorMsg;
                _logger.Error($"添加报警规则失败: {ex.Message}", ex);
                MessageBox.Show(errorMsg, "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// 编辑规则 - 使用规则配置区编辑选中的规则
        /// </summary>
        [RelayCommand]
        private async Task EditRuleAsync()
        {
            if (SelectedRule == null)
            {
                MessageBox.Show("请先选择要编辑的规则", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                // 如果 CurrentRule 还没有加载选中规则的数据，则先加载它
                if (CurrentRule == null || CurrentRule.RuleId == 0 || CurrentRule.RuleId != SelectedRule.RuleId)
                {
                    // 将选中的规则加载到配置区
                    CurrentRule = new AlarmRule
                    {
                        RuleId = SelectedRule.RuleId,
                        PresetId = SelectedRule.PresetId,
                        DeviceId = SelectedRule.DeviceId,
                        Parameter = SelectedRule.Parameter,
                        Operator = SelectedRule.Operator,
                        ThresholdValue = SelectedRule.ThresholdValue,
                        Level = SelectedRule.Level,
                        DelaySeconds = SelectedRule.DelaySeconds,
                        Enabled = SelectedRule.Enabled
                    };
                    
                    // 更新设备选择
                    SelectedDeviceId = string.IsNullOrWhiteSpace(CurrentRule.DeviceId) ? "全部设备" : CurrentRule.DeviceId;
                    
                    StatusMessage = "规则已加载到配置区，请修改后再次点击编辑保存";
                    return;
                }

                // 验证规则配置区的输入
                if (string.IsNullOrWhiteSpace(CurrentRule.Parameter))
                {
                    MessageBox.Show("请选择监控参数", "输入错误", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                // 保存当前状态用于撤销
                SaveStateForUndo();

                if (_alarmRuleService == null)
                {
                    _alarmRuleService = _databaseService.GetAlarmRuleService();
                }

                if (_alarmRuleService == null)
                {
                    MessageBox.Show("无法获取报警规则服务", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                // 从规则配置区更新规则（保持原有的 PresetId，禁止修改）
                var updatedRule = new AlarmRule
                {
                    RuleId = SelectedRule.RuleId,
                    PresetId = SelectedRule.PresetId, // 保持原有的 PresetId，禁止修改
                    DeviceId = string.IsNullOrWhiteSpace(CurrentRule.DeviceId) ? null : CurrentRule.DeviceId.Trim(),
                    Parameter = CurrentRule.Parameter,
                    Operator = CurrentRule.Operator,
                    ThresholdValue = CurrentRule.ThresholdValue,
                    Level = CurrentRule.Level,
                    DelaySeconds = CurrentRule.DelaySeconds,
                    Enabled = CurrentRule.Enabled
                };

                await _alarmRuleService.SaveRuleAsync(updatedRule);
                StatusMessage = "配置已更新"; // 绿色提示
                
                // 刷新规则列表
                await LoadRulesAsync();
                
                // 更新预设的规则数量
                await RefreshPresetRulesCountAsync();
                
                // 更新状态提示
                UpdateCurrentEditStatus();
            }
            catch (Exception ex)
            {
                StatusMessage = $"更新规则失败: {ex.Message}";
                _logger.Error($"更新报警规则失败: {ex.Message}", ex);
                MessageBox.Show($"更新规则失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// 保存编辑后的规则（用于编辑对话框）
        /// </summary>
        [RelayCommand]
        private async Task SaveEditedRuleAsync(AlarmRule editedRule)
        {
            if (editedRule == null)
            {
                _logger.Warning("SaveEditedRuleAsync: editedRule 为 null");
                return;
            }

            try
            {
                // 验证规则数据
                if (string.IsNullOrWhiteSpace(editedRule.Parameter))
                {
                    MessageBox.Show("参数不能为空", "验证失败", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                if (_alarmRuleService == null)
                {
                    _alarmRuleService = _databaseService.GetAlarmRuleService();
                }

                if (_alarmRuleService == null)
                {
                    MessageBox.Show("无法获取报警规则服务", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                // 确保 PresetId 正确（保持原有的 PresetId）
                if (SelectedRule != null)
                {
                    editedRule.PresetId = SelectedRule.PresetId;
                }

                _logger.Info($"准备保存编辑后的规则: RuleId={editedRule.RuleId}, Parameter={editedRule.Parameter}, Threshold={editedRule.ThresholdValue}");

                // 保存规则到数据库
                await _alarmRuleService.SaveRuleAsync(editedRule);
                
                // 清除缓存，强制重新加载
                _alarmRuleService.ClearCache();
                
                _logger.Info($"规则 #{editedRule.RuleId} 已保存到数据库");
                
                // 刷新规则列表以获取最新数据
                await LoadRulesAsync();
                
                // 重新选中刚才编辑的规则
                Application.Current.Dispatcher.Invoke(() =>
                {
                    var updatedRule = AlarmRules.FirstOrDefault(r => r.RuleId == editedRule.RuleId);
                    if (updatedRule != null)
                    {
                        SelectedRule = updatedRule;
                    }
                });
                
                // 更新预设的规则数量
                await RefreshPresetRulesCountAsync();
                
                StatusMessage = "规则已更新";
                MessageBox.Show("规则已成功保存", "保存成功", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                _logger.Error($"保存规则失败: RuleId={editedRule?.RuleId}, 错误: {ex.Message}", ex);
                StatusMessage = $"保存失败: {ex.Message}";
                MessageBox.Show($"保存规则失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// 直接保存选中的规则（用于单元格编辑）
        /// </summary>
        [RelayCommand]
        private async Task SaveSelectedRuleAsync()
        {
            if (SelectedRule == null)
            {
                _logger.Warning("SaveSelectedRuleAsync: SelectedRule 为 null");
                return;
            }

            try
            {
                // 验证规则数据
                if (string.IsNullOrWhiteSpace(SelectedRule.Parameter))
                {
                    _logger.Warning($"规则 #{SelectedRule.RuleId} 的参数为空，跳过保存");
                    return;
                }

                if (_alarmRuleService == null)
                {
                    _alarmRuleService = _databaseService.GetAlarmRuleService();
                }

                if (_alarmRuleService == null)
                {
                    _logger.Error("无法获取报警规则服务");
                    return;
                }

                // 直接从 SelectedRule 读取值（绑定应该已经更新了）
                // 但为了确保数据正确，我们从 SelectedRule 创建新对象
                var ruleToSave = new AlarmRule
                {
                    RuleId = SelectedRule.RuleId,
                    PresetId = SelectedRule.PresetId,
                    DeviceId = SelectedRule.DeviceId,
                    Parameter = SelectedRule.Parameter,
                    Operator = SelectedRule.Operator,
                    ThresholdValue = SelectedRule.ThresholdValue,
                    Level = SelectedRule.Level,
                    DelaySeconds = SelectedRule.DelaySeconds,
                    Enabled = SelectedRule.Enabled
                };

                _logger.Info($"准备保存规则: RuleId={ruleToSave.RuleId}, Parameter={ruleToSave.Parameter}, Threshold={ruleToSave.ThresholdValue}, Operator={ruleToSave.Operator}, DeviceId={ruleToSave.DeviceId ?? "null"}");

                // 直接保存规则到数据库
                await _alarmRuleService.SaveRuleAsync(ruleToSave);
                
                _logger.Info($"规则 #{ruleToSave.RuleId} 已保存到数据库");
                
                // 清除缓存，强制重新加载
                if (_alarmRuleService != null)
                {
                    _alarmRuleService.ClearCache();
                }
                
                // 刷新规则列表以获取最新数据（这会从数据库重新加载，确保显示最新值）
                await LoadRulesAsync();
                
                // 重新选中刚才编辑的规则（因为 LoadRulesAsync 会重新创建对象）
                Application.Current.Dispatcher.Invoke(() =>
                {
                    var updatedRule = AlarmRules.FirstOrDefault(r => r.RuleId == ruleToSave.RuleId);
                    if (updatedRule != null)
                    {
                        SelectedRule = updatedRule;
                        _logger.Info($"重新选中规则: RuleId={updatedRule.RuleId}, Threshold={updatedRule.ThresholdValue}");
                    }
                });
                
                // 更新预设的规则数量
                await RefreshPresetRulesCountAsync();
                
                StatusMessage = "规则已更新";
            }
            catch (Exception ex)
            {
                _logger.Error($"保存规则失败: RuleId={SelectedRule?.RuleId}, 错误: {ex.Message}", ex);
                StatusMessage = $"保存失败: {ex.Message}";
                MessageBox.Show($"保存规则失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// 切换规则启用/禁用状态
        /// </summary>
        [RelayCommand]
        private async Task ToggleRuleEnabled(AlarmRule? rule)
        {
            if (rule == null)
                return;

            try
            {
                // 复选框已经通过绑定自动更新了 Enabled 属性
                // 直接保存到数据库
                if (_alarmRuleService == null)
                {
                    _alarmRuleService = _databaseService.GetAlarmRuleService();
                }
                
                if (_alarmRuleService != null)
                {
                    await _alarmRuleService.SaveRuleAsync(rule);
                    StatusMessage = rule.Enabled 
                        ? $"规则 #{rule.RuleId} 已启用" 
                        : $"规则 #{rule.RuleId} 已禁用";
                    
                    // 更新预设的规则数量
                    await RefreshPresetRulesCountAsync();
                }
            }
            catch (Exception ex)
            {
                // 如果保存失败，恢复复选框状态
                Application.Current.Dispatcher.Invoke(() =>
                {
                    rule.Enabled = !rule.Enabled;
                });
                _logger.Error($"切换规则启用状态失败: {ex.Message}", ex);
                StatusMessage = $"切换失败: {ex.Message}";
                MessageBox.Show($"切换失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// 删除规则
        /// </summary>
        [RelayCommand]
        private async Task DeleteRuleAsync()
        {
            if (SelectedRule == null)
            {
                MessageBox.Show("请先选择要删除的规则", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var result = MessageBox.Show(
                $"确定要删除规则 #{SelectedRule.RuleId} 吗？\n参数: {SelectedRule.Parameter}, 阈值: {SelectedRule.ThresholdValue}",
                "确认删除",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (result == MessageBoxResult.Yes)
            {
                try
                {
                    // 保存当前状态用于撤销
                    SaveStateForUndo();
                    
                    if (_alarmRuleService == null)
                    {
                        _alarmRuleService = _databaseService.GetAlarmRuleService();
                    }
                    
                    if (_alarmRuleService != null)
                    {
                        await _alarmRuleService.DeleteRuleAsync(SelectedRule.RuleId);
                        StatusMessage = "规则已删除";
                        SelectedRule = null;
                        await LoadRulesAsync();
                        
                        // 更新预设的规则数量
                        await RefreshPresetRulesCountAsync();
                    }
                }
                catch (Exception ex)
                {
                    StatusMessage = $"删除规则失败: {ex.Message}";
                    _logger.Error($"删除报警规则失败: {ex.Message}", ex);
                    MessageBox.Show($"删除规则失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        #endregion

        #region 预设管理命令

        /// <summary>
        /// 将当前规则列表转换为预设规则模板列表
        /// </summary>
        private List<AlarmRuleTemplate> ConvertRulesToTemplates()
        {
            return AlarmRules.Select(rule => new AlarmRuleTemplate
            {
                DeviceId = rule.DeviceId,
                Parameter = rule.Parameter,
                Operator = rule.Operator,
                ThresholdValue = rule.ThresholdValue,
                Level = rule.Level,
                DelaySeconds = rule.DelaySeconds,
                Enabled = rule.Enabled
            }).ToList();
        }

        /// <summary>
        /// 保存当前配置 - 将当前规则列表保存为当前预设（更新现有预设或创建新预设）
        /// </summary>
        [RelayCommand]
        private async Task SaveCurrentConfigAsync()
        {
            try
            {
                if (AlarmRules.Count == 0)
                {
                    MessageBox.Show("当前没有规则可以保存", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                if (_alarmRulePresetService == null)
                {
                    _alarmRulePresetService = _databaseService.GetAlarmRulePresetService();
                }

                if (_alarmRulePresetService == null)
                {
                    MessageBox.Show("无法获取预设服务", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                AlarmRulePreset? presetToSave;

                // 如果有选中的预设，更新它；否则创建新预设
                if (SelectedPreset != null)
                {
                    // 确认覆盖提示 - 更详细的说明
                    var result = MessageBox.Show(
                        $"确定要保存当前配置到预设 '{SelectedPreset.Name}' 吗？\n\n" +
                        $"操作说明：\n" +
                        $"• 将用当前规则列表（{AlarmRules.Count} 条）替换预设中的所有规则\n" +
                        $"• 预设名称和描述保持不变\n" +
                        $"• 此操作不可撤销\n\n" +
                        $"是否继续？",
                        "保存当前配置",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Warning);
                    
                    if (result != MessageBoxResult.Yes)
                    {
                        StatusMessage = "已取消保存操作";
                        return; // 用户取消
                    }

                    presetToSave = SelectedPreset;
                    // 更新规则列表
                    presetToSave.Rules = ConvertRulesToTemplates();
                    presetToSave.UpdatedAt = DateTime.Now;
                    presetToSave.IsDefault = true; // 保存当前配置时设为默认
                }
                else
                {
                    // 需要用户输入预设名称
                    var presetName = Interaction.InputBox(
                        "请输入预设名称：\n（将当前规则列表保存为新预设）",
                        "保存当前配置 - 创建新预设",
                        $"预设_{DateTime.Now:yyyyMMdd_HHmmss}");

                    if (string.IsNullOrWhiteSpace(presetName))
                    {
                        StatusMessage = "已取消保存操作";
                        return; // 用户取消
                    }

                    presetName = presetName.Trim();

                    // 检查名称是否已存在
                    if (_alarmRulePresetService != null)
                    {
                        var allPresets = await _alarmRulePresetService.GetAllPresetsAsync();
                        if (allPresets.Any(p => p.Name.Equals(presetName, StringComparison.OrdinalIgnoreCase)))
                        {
                            MessageBox.Show(
                                $"预设名称 '{presetName}' 已存在，请使用其他名称。",
                                "名称重复",
                                MessageBoxButton.OK,
                                MessageBoxImage.Warning);
                            StatusMessage = "预设名称已存在，请重试";
                            return;
                        }
                    }

                    presetToSave = new AlarmRulePreset
                    {
                        Name = presetName,
                        Description = $"保存于 {DateTime.Now:yyyy-MM-dd HH:mm:ss}",
                        CreatedAt = DateTime.Now,
                        UpdatedAt = DateTime.Now,
                        IsDefault = true,
                        Rules = ConvertRulesToTemplates()
                    };
                }

                if (_alarmRulePresetService == null)
                {
                    MessageBox.Show("无法获取预设服务", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
                
                await _alarmRulePresetService.SavePresetAsync(presetToSave);
                
                // 刷新预设列表
                await LoadPresetsAsync();
                
                // 选中刚保存的预设
                if (presetToSave != null)
                {
                    SelectedPreset = Presets.FirstOrDefault(p => p.PresetId == presetToSave.PresetId);
                }
                
                // 显示成功提示（绿色）
                var actionText = SelectedPreset != null ? "已覆盖" : "已创建";
                var ruleCount = presetToSave.Rules?.Count ?? 0;
                StatusMessage = $"配置已更新 - {actionText}预设: {presetToSave.Name} (共 {ruleCount} 条规则)";
                
                // 更新状态提示
                UpdateCurrentEditStatus();
                MessageBox.Show(
                    $"当前配置已保存到预设 '{presetToSave.Name}'！\n\n" +
                    $"共包含 {ruleCount} 条规则。",
                    "保存成功",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (InvalidOperationException ex)
            {
                StatusMessage = $"保存失败: {ex.Message}";
                MessageBox.Show(ex.Message, "保存失败", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch (Exception ex)
            {
                StatusMessage = $"保存当前配置失败: {ex.Message}";
                _logger.Error($"保存当前配置失败: {ex.Message}", ex);
                MessageBox.Show($"保存当前配置失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// 另存为新预设 - 将当前规则列表保存为新预设
        /// </summary>
        [RelayCommand]
        private async Task SaveAsNewPresetAsync()
        {
            try
            {
                if (AlarmRules.Count == 0)
                {
                    MessageBox.Show("当前没有规则可以保存", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                if (_alarmRulePresetService == null)
                {
                    _alarmRulePresetService = _databaseService.GetAlarmRulePresetService();
                }

                if (_alarmRulePresetService == null)
                {
                    MessageBox.Show("无法获取预设服务", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                // 获取预设名称和描述
                string presetName;
                while (true)
                {
                    presetName = Interaction.InputBox(
                        "请输入新预设名称：",
                        "另存为新预设",
                        $"预设_{DateTime.Now:yyyyMMdd_HHmmss}");

                    if (string.IsNullOrWhiteSpace(presetName))
                    {
                        StatusMessage = "已取消保存操作";
                        return; // 用户取消
                    }

                    presetName = presetName.Trim();

                    // 检查名称是否已存在
                    var allPresets = await _alarmRulePresetService.GetAllPresetsAsync();
                    var existingPreset = allPresets.FirstOrDefault(p => 
                        p.Name.Equals(presetName, StringComparison.OrdinalIgnoreCase));
                    
                    if (existingPreset != null)
                    {
                        var result = MessageBox.Show(
                            $"预设名称 '{presetName}' 已存在。\n\n" +
                            $"已存在的预设：\n" +
                            $"• 创建时间：{existingPreset.CreatedAt:yyyy-MM-dd HH:mm:ss}\n" +
                            $"• 规则数量：{existingPreset.Rules.Count}\n\n" +
                            $"是否要覆盖该预设？",
                            "名称已存在",
                            MessageBoxButton.YesNo,
                            MessageBoxImage.Question);
                        
                        if (result == MessageBoxResult.Yes)
                        {
                            // 用户选择覆盖，使用现有预设
                            existingPreset.Rules = ConvertRulesToTemplates();
                            existingPreset.UpdatedAt = DateTime.Now;
                            existingPreset.Description = string.IsNullOrWhiteSpace(existingPreset.Description) 
                                ? $"更新于 {DateTime.Now:yyyy-MM-dd HH:mm:ss}" 
                                : existingPreset.Description;
                            
                            await _alarmRulePresetService.SavePresetAsync(existingPreset);
                            StatusMessage = $"已覆盖预设: {existingPreset.Name} (共 {existingPreset.Rules.Count} 条规则)";
                            
                            // 刷新预设列表
                            await LoadPresetsAsync();
                            
                            // 选中刚保存的预设
                            SelectedPreset = Presets.FirstOrDefault(p => p.PresetId == existingPreset.PresetId);
                            
                            // 显示成功提示
                            MessageBox.Show(
                                $"预设 '{existingPreset.Name}' 已覆盖！\n\n共包含 {existingPreset.Rules.Count} 条规则。",
                                "保存成功",
                                MessageBoxButton.OK,
                                MessageBoxImage.Information);
                            return;
                        }
                        // 用户选择不覆盖，继续循环让用户重新输入名称
                        continue;
                    }
                    
                    // 名称可用，跳出循环
                    break;
                }

                var presetDescription = Interaction.InputBox(
                    "请输入预设描述（可选，留空跳过）：",
                    "预设描述",
                    "");

                var newPreset = new AlarmRulePreset
                {
                    Name = presetName,
                    Description = string.IsNullOrWhiteSpace(presetDescription) ? null : presetDescription.Trim(),
                    CreatedAt = DateTime.Now,
                    UpdatedAt = DateTime.Now,
                    IsDefault = false, // 新建预设默认不设为默认
                    Rules = ConvertRulesToTemplates()
                };

                await _alarmRulePresetService.SavePresetAsync(newPreset);
                StatusMessage = $"已保存为新预设: {newPreset.Name}";
                
                // 刷新预设列表
                await LoadPresetsAsync();
                
                // 选中新创建的预设
                SelectedPreset = Presets.FirstOrDefault(p => p.PresetId == newPreset.PresetId);
                
                // 显示成功提示
                MessageBox.Show(
                    $"预设 '{newPreset.Name}' 保存成功！\n\n共包含 {newPreset.Rules.Count} 条规则。",
                    "保存成功",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (InvalidOperationException ex)
            {
                StatusMessage = $"保存失败: {ex.Message}";
                MessageBox.Show(ex.Message, "保存失败", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch (Exception ex)
            {
                StatusMessage = $"另存为新预设失败: {ex.Message}";
                _logger.Error($"另存为新预设失败: {ex.Message}", ex);
                MessageBox.Show($"另存为新预设失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// 复制当前预设 - 深度克隆（包含所有规则）
        /// </summary>
        [RelayCommand]
        private async Task CopyCurrentPresetAsync()
        {
            if (SelectedPreset == null)
            {
                MessageBox.Show("请先选择要复制的预设", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                if (_alarmRulePresetService == null)
                {
                    _alarmRulePresetService = _databaseService.GetAlarmRulePresetService();
                }
                
                if (_alarmRuleService == null)
                {
                    _alarmRuleService = _databaseService.GetAlarmRuleService();
                }

                if (_alarmRulePresetService == null || _alarmRuleService == null)
                {
                    MessageBox.Show("无法获取服务", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                // 获取新预设名称
                var newPresetName = Interaction.InputBox(
                    $"请输入新预设名称（将复制预设 '{SelectedPreset.Name}' 的所有规则）：",
                    "复制预设",
                    $"{SelectedPreset.Name}_副本_{DateTime.Now:yyyyMMdd_HHmmss}");

                if (string.IsNullOrWhiteSpace(newPresetName))
                {
                    StatusMessage = "已取消复制操作";
                    return;
                }

                newPresetName = newPresetName.Trim();

                // 检查名称是否已存在
                var allPresets = await _alarmRulePresetService.GetAllPresetsAsync();
                if (allPresets.Any(p => p.Name.Equals(newPresetName, StringComparison.OrdinalIgnoreCase)))
                {
                    MessageBox.Show(
                        $"预设名称 '{newPresetName}' 已存在，请使用其他名称。",
                        "名称重复",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    StatusMessage = "预设名称已存在";
                    return;
                }

                // 获取当前预设的所有规则
                var sourceRules = await _alarmRuleService.GetRulesByPresetIdAsync(SelectedPreset.PresetId);
                
                _logger.Info($"开始复制预设 '{SelectedPreset.Name}' (ID: {SelectedPreset.PresetId})，共 {sourceRules.Count} 条规则");

                // 1. 创建新预设（IsDefault = false，禁止空预设激活）
                var newPreset = new AlarmRulePreset
                {
                    Name = newPresetName,
                    Description = $"从 '{SelectedPreset.Name}' 复制（{DateTime.Now:yyyy-MM-dd HH:mm:ss}）",
                    CreatedAt = DateTime.Now,
                    UpdatedAt = DateTime.Now,
                    IsDefault = false, // ✅ 禁止空预设激活
                    Rules = new List<AlarmRuleTemplate>()
                };

                // 保存新预设（获取新 PresetId）
                var newPresetId = await _alarmRulePresetService.SavePresetAsync(newPreset);
                newPreset.PresetId = newPresetId;
                
                _logger.Info($"新预设已创建: '{newPresetName}' (ID: {newPresetId})");

                // 2. 深度克隆所有规则（使用事务确保数据一致性）
                int copiedRuleCount = 0;
                foreach (var sourceRule in sourceRules)
                {
                    var newRule = new AlarmRule
                    {
                        RuleId = 0, // 新规则，由数据库自动生成 ID
                        PresetId = newPresetId, // ✅ 绑定到新预设
                        DeviceId = sourceRule.DeviceId,
                        Parameter = sourceRule.Parameter,
                        Operator = sourceRule.Operator,
                        ThresholdValue = sourceRule.ThresholdValue,
                        Level = sourceRule.Level,
                        DelaySeconds = sourceRule.DelaySeconds,
                        Enabled = sourceRule.Enabled
                    };

                    // 保存规则到数据库
                    await _alarmRuleService.SaveRuleAsync(newRule);
                    copiedRuleCount++;
                    
                    _logger.Info($"已复制规则 {copiedRuleCount}/{sourceRules.Count}: {newRule.Parameter} {newRule.Operator} {newRule.ThresholdValue}");
                }

                // 3. 清除缓存，强制重新加载
                _alarmRuleService.ClearCache();
                
                StatusMessage = $"预设已复制: {newPresetName} (共 {copiedRuleCount} 条规则)";
                
                // 4. 刷新预设列表
                await LoadPresetsAsync();
                
                // 5. 选中新创建的预设
                SelectedPreset = Presets.FirstOrDefault(p => p.PresetId == newPresetId);
                
                // 显示成功提示
                MessageBox.Show(
                    $"预设 '{newPresetName}' 复制成功！\n\n" +
                    $"• 源预设：{SelectedPreset?.Name ?? "未知"}\n" +
                    $"• 复制规则数：{copiedRuleCount}\n" +
                    $"• 新预设默认不激活，需点击【加载预设】按钮才能使用",
                    "复制成功",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                StatusMessage = $"复制预设失败: {ex.Message}";
                _logger.Error($"复制预设失败: {ex.Message}", ex);
                MessageBox.Show($"复制预设失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// 预设加载成功事件
        /// </summary>
        public event EventHandler? PresetLoaded;

        /// <summary>
        /// 加载预设 - 将预设设置为当前使用的默认预设（用于报警检测）
        /// </summary>
        [RelayCommand]
        private async Task LoadPresetAsync()
        {
            if (SelectedPreset == null)
            {
                MessageBox.Show("请先选择一个预设", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // 保存当前选中的预设信息
            var presetToLoad = SelectedPreset;
            var presetId = presetToLoad.PresetId;
            var presetName = presetToLoad.Name;

            try
            {
                // 确认操作
                var result = MessageBox.Show(
                    $"确定要将预设 \"{presetName}\" 设为默认预设吗？\n\n" +
                    $"此预设的规则将用于系统报警检测。\n" +
                    $"当前包含 {presetToLoad.Rules?.Count ?? 0} 条规则。",
                    "确认加载",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);

                if (result != MessageBoxResult.Yes)
                {
                    return;
                }

                if (_alarmRulePresetService == null)
                {
                    _alarmRulePresetService = _databaseService.GetAlarmRulePresetService();
                }
                
                if (_alarmRulePresetService == null)
                {
                    MessageBox.Show("无法获取预设服务", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
                
                // 如果该预设已经是默认预设，则无需操作
                if (presetToLoad.IsDefault)
                {
                    MessageBox.Show(
                        $"预设 '{presetName}' 已经是当前使用的默认预设。",
                        "提示",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                    return;
                }
                
                _logger.Info($"开始将预设 '{presetName}' (ID: {presetId}) 设置为默认预设");
                
                // 获取所有预设
                var allPresets = await _alarmRulePresetService.GetAllPresetsAsync();
                
                // 清除所有预设的默认标记
                foreach (var preset in allPresets.Where(p => p.IsDefault))
                {
                    preset.IsDefault = false;
                    await _alarmRulePresetService.SavePresetAsync(preset);
                    _logger.Info($"已清除预设 '{preset.Name}' (ID: {preset.PresetId}) 的默认标记");
                }
                
                // 将选中的预设设为默认
                presetToLoad.IsDefault = true;
                await _alarmRulePresetService.SavePresetAsync(presetToLoad);
                
                _logger.Info($"已将预设 '{presetName}' 设为默认预设");

                // 刷新预设列表
                await LoadPresetsAsync();
                
                // 重新选中该预设
                Application.Current.Dispatcher.Invoke(() =>
                {
                    var updatedPreset = Presets.FirstOrDefault(p => p.PresetId == presetId);
                    if (updatedPreset != null)
                    {
                        SelectedPreset = updatedPreset;
                    }
                });
                
                // 刷新规则列表
                await LoadRulesAsync();

                StatusMessage = $"已加载预设: {presetName} (共 {presetToLoad.Rules?.Count ?? 0} 条规则)";
                
                // 触发预设加载事件，通知主界面更新阈值上限
                PresetLoaded?.Invoke(this, EventArgs.Empty);
                
                // 显示成功提示
                MessageBox.Show(
                    $"预设 '{presetName}' 已设为默认预设！\n\n" +
                    $"该预设的 {presetToLoad.Rules?.Count ?? 0} 条规则将用于系统报警检测。",
                    "加载成功",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                StatusMessage = $"加载预设失败: {ex.Message}";
                _logger.Error($"加载预设失败: {ex.Message}", ex);
                MessageBox.Show($"加载预设失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// 刷新 - 重新加载预设列表和规则列表，保持当前选中的预设
        /// </summary>
        [RelayCommand]
        private async Task RefreshAsync()
        {
            try
            {
                StatusMessage = "正在刷新...";
                
                // 保存当前选中的预设ID
                int? currentPresetId = SelectedPreset?.PresetId;
                
                // 先刷新预设列表
                await LoadPresetsAsync();
                
                // 恢复选中状态（如果预设还存在）
                if (currentPresetId.HasValue)
                {
                    Application.Current.Dispatcher.Invoke(() =>
                    {
                        var presetToSelect = Presets.FirstOrDefault(p => p.PresetId == currentPresetId.Value);
                        if (presetToSelect != null)
                        {
                            SelectedPreset = presetToSelect;
                            _logger.Info($"刷新后恢复选中预设: PresetId={currentPresetId.Value}");
                        }
                        else
                        {
                            // 预设已被删除，清空选中状态
                            SelectedPreset = null;
                            AlarmRules.Clear();
                            CurrentEditStatus = "请选择一个预设";
                            _logger.Info($"刷新后发现预设 {currentPresetId.Value} 已被删除");
                        }
                    });
                }
                
                // 如果当前有选中的预设，刷新规则列表
                if (SelectedPreset != null)
                {
                    await LoadRulesAsync();
                }
                else
                {
                    // 没有选中预设，清空规则列表
                    Application.Current.Dispatcher.Invoke(() =>
                    {
                        AlarmRules.Clear();
                    });
                }
                
                // 清空撤销/重做栈
                _undoStack.Clear();
                _redoStack.Clear();
                UpdateUndoRedoState();
                
                StatusMessage = "刷新完成";
            }
            catch (Exception ex)
            {
                StatusMessage = $"刷新失败: {ex.Message}";
                _logger.Error($"刷新失败: {ex.Message}", ex);
                MessageBox.Show($"刷新失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// 撤销 - 撤销上一次操作
        /// </summary>
        [RelayCommand]
        private void Undo()
        {
            if (_undoStack.Count == 0)
            {
                StatusMessage = "没有可撤销的操作";
                return;
            }

            try
            {
                // 保存当前状态到重做栈
                var currentState = AlarmRules.Select(r => new AlarmRule
                {
                    RuleId = r.RuleId,
                    DeviceId = r.DeviceId,
                    Parameter = r.Parameter,
                    Operator = r.Operator,
                    ThresholdValue = r.ThresholdValue,
                    Level = r.Level,
                    DelaySeconds = r.DelaySeconds,
                    Enabled = r.Enabled
                }).ToList();
                _redoStack.Push(currentState);

                // 恢复上一个状态
                var previousState = _undoStack.Pop();
                Application.Current.Dispatcher.Invoke(() =>
                {
                    AlarmRules.Clear();
                    foreach (var rule in previousState)
                    {
                        AlarmRules.Add(rule);
                    }
                });

                UpdateUndoRedoState();
                StatusMessage = "已撤销";
            }
            catch (Exception ex)
            {
                _logger.Error($"撤销操作失败: {ex.Message}", ex);
                StatusMessage = $"撤销失败: {ex.Message}";
            }
        }

        /// <summary>
        /// 重做 - 重做上一次撤销的操作
        /// </summary>
        [RelayCommand]
        private void Redo()
        {
            if (_redoStack.Count == 0)
            {
                StatusMessage = "没有可重做的操作";
                return;
            }

            try
            {
                // 保存当前状态到撤销栈
                var currentState = AlarmRules.Select(r => new AlarmRule
                {
                    RuleId = r.RuleId,
                    DeviceId = r.DeviceId,
                    Parameter = r.Parameter,
                    Operator = r.Operator,
                    ThresholdValue = r.ThresholdValue,
                    Level = r.Level,
                    DelaySeconds = r.DelaySeconds,
                    Enabled = r.Enabled
                }).ToList();
                _undoStack.Push(currentState);

                // 恢复下一个状态
                var nextState = _redoStack.Pop();
                Application.Current.Dispatcher.Invoke(() =>
                {
                    AlarmRules.Clear();
                    foreach (var rule in nextState)
                    {
                        AlarmRules.Add(rule);
                    }
                });

                UpdateUndoRedoState();
                StatusMessage = "已重做";
            }
            catch (Exception ex)
            {
                _logger.Error($"重做操作失败: {ex.Message}", ex);
                StatusMessage = $"重做失败: {ex.Message}";
            }
        }

        private bool _canUndo;
        private bool _canRedo;

        /// <summary>
        /// 检查是否可以撤销
        /// </summary>
        public bool CanUndo
        {
            get => _canUndo;
            private set => SetProperty(ref _canUndo, value);
        }

        /// <summary>
        /// 检查是否可以重做
        /// </summary>
        public bool CanRedo
        {
            get => _canRedo;
            private set => SetProperty(ref _canRedo, value);
        }

        /// <summary>
        /// 更新撤销/重做按钮状态
        /// </summary>
        private void UpdateUndoRedoState()
        {
            CanUndo = _undoStack.Count > 0;
            CanRedo = _redoStack.Count > 0;
        }

        /// <summary>
        /// 创建新预设
        /// </summary>
        [RelayCommand]
        private async Task CreateNewPresetAsync()
        {
            try
            {
                if (_alarmRulePresetService == null)
                {
                    _alarmRulePresetService = _databaseService.GetAlarmRulePresetService();
                }

                if (_alarmRulePresetService == null)
                {
                    MessageBox.Show("无法获取预设服务", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                // 获取预设名称和描述
                var presetName = Interaction.InputBox(
                    "请输入新预设名称：",
                    "新建预设",
                    $"预设_{DateTime.Now:yyyyMMdd_HHmmss}");

                if (string.IsNullOrWhiteSpace(presetName))
                {
                    return; // 用户取消
                }

                var presetDescription = Interaction.InputBox(
                    "请输入预设描述（可选，留空跳过）：",
                    "预设描述",
                    "");

                var newPreset = new AlarmRulePreset
                {
                    Name = presetName.Trim(),
                    Description = string.IsNullOrWhiteSpace(presetDescription) ? null : presetDescription.Trim(),
                    CreatedAt = DateTime.Now,
                    UpdatedAt = DateTime.Now,
                    IsDefault = false,
                    Rules = new List<AlarmRuleTemplate>() // 空预设
                };

                await _alarmRulePresetService.SavePresetAsync(newPreset);
                StatusMessage = $"已创建新预设: {newPreset.Name}";
                
                // 刷新预设列表
                await LoadPresetsAsync();
                
                // 选中新创建的预设
                SelectedPreset = Presets.FirstOrDefault(p => p.PresetId == newPreset.PresetId);
            }
            catch (InvalidOperationException ex)
            {
                StatusMessage = $"创建失败: {ex.Message}";
                MessageBox.Show(ex.Message, "创建失败", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch (Exception ex)
            {
                StatusMessage = $"创建新预设失败: {ex.Message}";
                _logger.Error($"创建新预设失败: {ex.Message}", ex);
                MessageBox.Show($"创建新预设失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// 编辑预设 - 编辑预设的名称、描述和是否为默认
        /// </summary>
        [RelayCommand]
        private async Task EditPresetAsync()
        {
            if (SelectedPreset == null)
            {
                MessageBox.Show("请先选择一个预设", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                if (_alarmRulePresetService == null)
                {
                    _alarmRulePresetService = _databaseService.GetAlarmRulePresetService();
                }

                if (_alarmRulePresetService == null)
                {
                    MessageBox.Show("无法获取预设服务", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                // 获取新的预设名称
                var newName = Interaction.InputBox(
                    "请输入新的预设名称：",
                    "编辑预设",
                    SelectedPreset.Name);

                if (string.IsNullOrWhiteSpace(newName))
                {
                    return; // 用户取消
                }

                // 获取新的预设描述
                var newDescription = Interaction.InputBox(
                    "请输入新的预设描述（可选，留空表示无描述）：",
                    "预设描述",
                    SelectedPreset.Description ?? "");

                // 询问是否设为默认
                var setAsDefault = MessageBox.Show(
                    "是否将此预设设为当前使用的预设？",
                    "设为默认",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question) == MessageBoxResult.Yes;

                var updatedPreset = new AlarmRulePreset
                {
                    PresetId = SelectedPreset.PresetId,
                    Name = newName.Trim(),
                    Description = string.IsNullOrWhiteSpace(newDescription) ? null : newDescription.Trim(),
                    CreatedAt = SelectedPreset.CreatedAt,
                    UpdatedAt = DateTime.Now,
                    IsDefault = setAsDefault,
                    Rules = SelectedPreset.Rules // 保留原有规则
                };

                await _alarmRulePresetService.SavePresetAsync(updatedPreset);
                StatusMessage = $"预设已更新: {updatedPreset.Name}";
                
                // 刷新预设列表
                await LoadPresetsAsync();
                
                // 重新选中更新后的预设
                SelectedPreset = Presets.FirstOrDefault(p => p.PresetId == updatedPreset.PresetId);
            }
            catch (InvalidOperationException ex)
            {
                StatusMessage = $"更新失败: {ex.Message}";
                MessageBox.Show(ex.Message, "更新失败", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch (Exception ex)
            {
                StatusMessage = $"编辑预设失败: {ex.Message}";
                _logger.Error($"编辑预设失败: {ex.Message}", ex);
                MessageBox.Show($"编辑预设失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// 删除预设
        /// </summary>
        [RelayCommand]
        private async Task DeletePresetAsync()
        {
            if (SelectedPreset == null)
            {
                MessageBox.Show("请先选择一个预设", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            
            // ✅ 检查是否为当前使用的预设（默认预设）
            if (SelectedPreset.IsDefault)
            {
                MessageBox.Show(
                    $"预设 '{SelectedPreset.Name}' 当前正在使用中（默认预设），无法删除。\n\n" +
                    $"操作说明：\n" +
                    $"1. 请先在预设列表中选择其他预设\n" +
                    $"2. 点击【加载预设】按钮，将其设为默认预设\n" +
                    $"3. 然后再删除此预设",
                    "无法删除",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            try
            {
                var result = MessageBox.Show(
                    $"确定要删除预设 \"{SelectedPreset.Name}\" 吗？\n\n" +
                    $"删除后：\n" +
                    $"• 预设中的 {SelectedPreset.Rules?.Count ?? 0} 条规则也将被删除\n" +
                    $"• 此操作无法撤销\n\n" +
                    $"是否继续？",
                    "确认删除",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);

                if (result != MessageBoxResult.Yes)
                {
                    return;
                }

                if (_alarmRulePresetService == null)
                {
                    _alarmRulePresetService = _databaseService.GetAlarmRulePresetService();
                }

                if (_alarmRulePresetService != null)
                {
                    var presetName = SelectedPreset.Name;
                    await _alarmRulePresetService.DeletePresetAsync(SelectedPreset.PresetId);
                    StatusMessage = $"预设已删除: {presetName}";
                    
                    // 刷新预设列表
                    SelectedPreset = null;
                    await LoadPresetsAsync();
                    
                    _logger.Info($"预设已删除: {presetName}");
                }
            }
            catch (Exception ex)
            {
                StatusMessage = $"删除预设失败: {ex.Message}";
                _logger.Error($"删除预设失败: {ex.Message}", ex);
                MessageBox.Show($"删除预设失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        #endregion
    }
}

