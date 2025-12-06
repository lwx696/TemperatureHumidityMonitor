using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.IO.Ports;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using Microsoft.VisualBasic;
using Microsoft.Win32;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TemperatureHumidityMonitor.Models;
using TemperatureHumidityMonitor.Services;

namespace TemperatureHumidityMonitor.ViewModels
{
    /// <summary>
    /// 主界面 ViewModel
    /// </summary>
    public partial class MainViewModel : ObservableObject
    {
        private IModbusCommunicationService? _modbusService;
        private readonly Func<string, IModbusCommunicationService> _modbusServiceFactory;
        private readonly IDatabaseService _databaseService;
        private readonly ILoggerService _logger;
        private readonly SettingsManager _settingsManager;
        private readonly ResourceMonitorService? _resourceMonitor;
        private AlarmRuleService? _alarmRuleService;
        private AppSettings? _settings;

        private Timer? _dataSaveTimer;
        private Timer? _resourceUpdateTimer;
        private Timer? _queryStatusMessageTimer;
        private DateTime _lastDataSaveTime;
        private bool _isPolling;
        private int _isFirstDataReceived = 1; // 标记是否第一次接收到数据（使用 int 以便使用 Interlocked）
        private readonly SemaphoreSlim _saveLock = new SemaphoreSlim(1, 1); // 保存操作锁，确保同时只有一个保存操作
        private DateTime _firstDataSaveTime = DateTime.MinValue; // 首次保存的时间戳
        private bool _firstSaveCompleted = false; // 首次保存是否已完成
        private bool _isInitializingDeviceList = false; // 是否正在初始化设备列表，避免触发自动查询

        // 实时数据
        [ObservableProperty]
        private decimal _currentTemperature = -999; // -999 表示未连接，显示"—"

        [ObservableProperty]
        private decimal _currentHumidity = -999; // -999 表示未连接，显示"—"

        // 通信方式选择
        [ObservableProperty]
        private string _communicationType = "TCP"; // TCP 或 RTU

        [ObservableProperty]
        private bool _isTcpMode = true;

        [ObservableProperty]
        private bool _isRtuMode = false;

        // TCP 连接设置
        [ObservableProperty]
        private string _ipAddress = "127.0.0.1";

        [ObservableProperty]
        private int _port = 502;

        // RTU 串口设置
        [ObservableProperty]
        private string _portName = "COM1";

        [ObservableProperty]
        private int _baudRate = 9600;

        [ObservableProperty]
        private int _dataBits = 8;

        [ObservableProperty]
        private StopBits _stopBits = StopBits.One;

        [ObservableProperty]
        private Parity _parity = Parity.None;

        [ObservableProperty]
        private int _stopBitsIndex = 0; // 0=One, 1=Two, 2=OnePointFive

        [ObservableProperty]
        private int _parityIndex = 0; // 0=None, 1=Even, 2=Odd, 3=Mark, 4=Space

        partial void OnStopBitsIndexChanged(int value)
        {
            StopBits = value switch
            {
                0 => StopBits.One,
                1 => StopBits.Two,
                2 => StopBits.OnePointFive,
                _ => StopBits.One
            };
        }

        partial void OnParityIndexChanged(int value)
        {
            Parity = value switch
            {
                0 => Parity.None,
                1 => Parity.Even,
                2 => Parity.Odd,
                3 => Parity.Mark,
                4 => Parity.Space,
                _ => Parity.None
            };
        }

        partial void OnStopBitsChanged(StopBits value)
        {
            StopBitsIndex = value switch
            {
                StopBits.One => 0,
                StopBits.Two => 1,
                StopBits.OnePointFive => 2,
                _ => 0
            };
        }

        partial void OnParityChanged(Parity value)
        {
            ParityIndex = value switch
            {
                Parity.None => 0,
                Parity.Even => 1,
                Parity.Odd => 2,
                Parity.Mark => 3,
                Parity.Space => 4,
                _ => 0
            };
        }

        [ObservableProperty]
        private ObservableCollection<string> _availablePorts = new();

        // 通用设置
        [ObservableProperty]
        private byte _slaveId = 1;

        [ObservableProperty]
        private ushort _temperatureRegisterAddress = 0;

        [ObservableProperty]
        private ushort _humidityRegisterAddress = 1;

        [ObservableProperty]
        private bool _isConnected;

        [ObservableProperty]
        private ConnectionStatus _connectionStatus = ConnectionStatus.Disconnected;

        // 阈值设置
        [ObservableProperty]
        private decimal _temperatureThreshold = 30.0m;

        [ObservableProperty]
        private decimal _humidityThreshold = 80.0m;

        [ObservableProperty]
        private bool _enableSoundAlarm = true; // 声音报警开关

        // 预设管理
        [ObservableProperty]
        private ObservableCollection<ThresholdPreset> _thresholdPresets = new();

        [ObservableProperty]
        private ThresholdPreset? _selectedPreset;

        [ObservableProperty]
        private string _presetName = "";

        // 报警状态
        [ObservableProperty]
        private AlarmStatus _alarmStatus = AlarmStatus.Normal;

        [ObservableProperty]
        private string _alarmMessage = "正常";

        /// <summary>
        /// 当前报警级别（用于指示灯颜色）
        /// </summary>
        [ObservableProperty]
        private string _alarmLevel = "正常"; // 正常, 预警, 一般, 严重

        // 报警防抖：记录上次报警状态和时间
        private AlarmStatus _lastAlarmStatus = AlarmStatus.Normal;
        private DateTime _lastAlarmTime = DateTime.MinValue;
        private const int AlarmDebounceSeconds = 5; // 5秒内不重复报警

        // 历史查询
        [ObservableProperty]
        private DateTime? _startDate = DateTime.Today;

        [ObservableProperty]
        private DateTime? _endDate = DateTime.Today.AddDays(1);

        /// <summary>
        /// StartDate 变更时通知查询命令状态可能改变
        /// </summary>
        partial void OnStartDateChanged(DateTime? value)
        {
            QueryHistoryCommand?.NotifyCanExecuteChanged();
        }

        /// <summary>
        /// EndDate 变更时通知查询命令状态可能改变
        /// </summary>
        partial void OnEndDateChanged(DateTime? value)
        {
            QueryHistoryCommand?.NotifyCanExecuteChanged();
        }

        /// <summary>
        /// IsQuerying 变更时通知查询命令状态可能改变
        /// </summary>
        partial void OnIsQueryingChanged(bool value)
        {
            QueryHistoryCommand?.NotifyCanExecuteChanged();
        }

        // 设备筛选相关属性
        [ObservableProperty]
        private ObservableCollection<string> _availableDevices = new();

        [ObservableProperty]
        private string? _selectedDeviceId;

        [ObservableProperty]
        private string _selectedDeviceDisplayText = "全部设备";

        [ObservableProperty]
        private ObservableCollection<SensorData> _historyData = new();

        [ObservableProperty]
        private ObservableCollection<AlarmRecord> _alarmHistory = new();

        /// <summary>
        /// 未确认报警列表（用于UI显示）
        /// </summary>
        [ObservableProperty]
        private ObservableCollection<AlarmRecord> _unacknowledgedAlarms = new();

        /// <summary>
        /// 报警历史中当前选中的记录
        /// </summary>
        [ObservableProperty]
        private AlarmRecord? _selectedAlarmRecord;

        [ObservableProperty]
        private bool _isQuerying;

        [ObservableProperty]
        private bool _isQueryingAlarms;

        /// <summary>
        /// 查询状态消息（用于显示查询成功/失败提示）
        /// </summary>
        [ObservableProperty]
        private string _queryStatusMessage = "";

        // 分页相关属性
        [ObservableProperty]
        private int _currentPageIndex = 0; // 当前页索引（从0开始）

        [ObservableProperty]
        private int _totalPages = 0; // 总页数

        [ObservableProperty]
        private int _totalRecords = 0; // 总记录数

        [ObservableProperty]
        private int _pageSize = 100; // 每页记录数

        [ObservableProperty]
        private string _pageSizeText = "100"; // 每页记录数（字符串，用于ComboBox绑定）

        [ObservableProperty]
        private bool _hasPreviousPage = false; // 是否有上一页

        [ObservableProperty]
        private bool _hasNextPage = false; // 是否有下一页

        [ObservableProperty]
        private string _paginationInfo = ""; // 分页信息显示文本

        // 报警历史分页属性
        [ObservableProperty]
        private int _alarmCurrentPageIndex = 0;

        [ObservableProperty]
        private int _alarmTotalPages = 0;

        [ObservableProperty]
        private int _alarmTotalRecords = 0;

        [ObservableProperty]
        private int _alarmPageSize = 100;

        [ObservableProperty]
        private string _alarmPageSizeText = "100"; // 报警历史每页记录数（字符串，用于ComboBox绑定）

        [ObservableProperty]
        private bool _alarmHasPreviousPage = false;

        [ObservableProperty]
        private bool _alarmHasNextPage = false;

        [ObservableProperty]
        private string _alarmPaginationInfo = "";

        /// <summary>
        /// 是否存在未确认报警（用于UI高亮/显示）
        /// </summary>
        [ObservableProperty]
        private bool _hasUnacknowledgedAlarms;

        /// <summary>
        /// 最近一次使用的确认人名称
        /// </summary>
        [ObservableProperty]
        private string? _acknowledgeUserName;

        [ObservableProperty]
        private string _connectionStatusMessage = "未连接";

        // 当前设备ID（从连接配置生成）
        private string? _currentDeviceId;
        
        // 报警规则触发的报警记录（用于防抖）
        private readonly Dictionary<int, DateTime> _alarmRuleTriggerTimes = new();
        
        /// <summary>
        /// 当前设备ID（用于UI显示）
        /// </summary>
        [ObservableProperty]
        private string? _currentDeviceIdDisplay;
        
        // 报警规则管理
        [ObservableProperty]
        private ObservableCollection<AlarmRule> _alarmRules = new();
        
        [ObservableProperty]
        private AlarmRule? _selectedAlarmRule;
        
        [ObservableProperty]
        private bool _isLoadingAlarmRules;
        
        /// <summary>
        /// 获取或生成当前设备ID
        /// </summary>
        private string GetOrCreateDeviceId()
        {
            if (!string.IsNullOrEmpty(_currentDeviceId))
                return _currentDeviceId;
                
            // 先尝试根据连接参数查找数据库中已有的设备
            // 这样可以使用用户在设备管理中设置的自定义设备ID
            var findDeviceTask = Task.Run(async () =>
            {
                try
                {
                    Device? existingDevice = null;
                    if (IsTcpMode)
                    {
                        existingDevice = await _databaseService.FindDeviceByConnectionParamsAsync(
                            "TCP", IpAddress, Port, SlaveId);
                    }
                    else
                    {
                        existingDevice = await _databaseService.FindDeviceByConnectionParamsAsync(
                            "RTU", null, null, SlaveId, PortName, BaudRate);
                    }
                    
                    return existingDevice;
                }
                catch (Exception ex)
                {
                    _logger.Warning($"查找设备失败: {ex.Message}");
                    return null;
                }
            });
            
            // 等待查找完成（但设置超时，避免阻塞太久）
            Device? existingDevice = null;
            try
            {
                if (findDeviceTask.Wait(TimeSpan.FromSeconds(2)))
                {
                    existingDevice = findDeviceTask.Result;
                }
                else
                {
                    _logger.Warning("查找设备超时，使用自动生成的设备ID");
                }
            }
            catch (Exception ex)
            {
                _logger.Warning($"查找设备时发生异常: {ex.Message}");
            }
            
            string deviceId;
            if (existingDevice != null)
            {
                // 找到了已有设备，使用数据库中的设备ID（可能是用户自定义的）
                deviceId = existingDevice.DeviceId;
                _logger.Info($"找到已有设备，使用设备ID: {deviceId}");
                
                // 更新连接参数（如果设备管理中有设置）
                if (!string.IsNullOrEmpty(existingDevice.Name))
                {
                    _logger.Info($"设备名称: {existingDevice.Name}");
                }
            }
            else
            {
                // 未找到已有设备，使用自动生成的设备ID
                if (IsTcpMode)
                {
                    // TCP模式：TCP_IP地址_端口_从站ID
                    deviceId = $"TCP_{IpAddress}_{Port}_{SlaveId}";
                }
                else
                {
                    // RTU模式：RTU_串口名_波特率_从站ID
                    deviceId = $"RTU_{PortName}_{BaudRate}_{SlaveId}";
                }
                _logger.Info($"未找到已有设备，使用自动生成的设备ID: {deviceId}");
                
                // 同步创建设备记录（包含连接参数），确保设备被正确创建
                var createDeviceTask = Task.Run(async () =>
                {
                    try
                    {
                        string? protocol = IsTcpMode ? "TCP" : "RTU";
                        string? ipAddr = IsTcpMode ? IpAddress : null;
                        int? portNum = IsTcpMode ? Port : null;
                        
                        // 如果没有提供名称，使用设备ID作为默认名称
                        string deviceName = deviceId;
                        
                        var device = await _databaseService.GetOrCreateDeviceAsync(
                            deviceId, 
                            deviceName, // 使用设备ID作为默认名称
                            null, // location
                            protocol,
                            ipAddr,
                            portNum,
                            SlaveId);
                        
                        if (device != null)
                        {
                            _logger.Info($"设备 {deviceId} 创建成功 (Protocol: {protocol}, IP: {ipAddr}, Port: {portNum}, SlaveId: {SlaveId})");
                            return true;
                        }
                        else
                        {
                            _logger.Error($"设备 {deviceId} 创建失败：返回null");
                            return false;
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.Error($"创建/获取设备 {deviceId} 失败: {ex.Message}", ex);
                        return false;
                    }
                });
                
                // 等待设备创建完成（设置超时，避免阻塞太久）
                try
                {
                    if (createDeviceTask.Wait(TimeSpan.FromSeconds(5)))
                    {
                        var success = createDeviceTask.Result;
                        if (!success)
                        {
                            _logger.Warning($"设备 {deviceId} 创建可能失败，但继续使用该设备ID");
                        }
                    }
                    else
                    {
                        _logger.Warning($"设备 {deviceId} 创建超时，但继续使用该设备ID");
                    }
                }
                catch (Exception ex)
                {
                    _logger.Error($"等待设备创建时发生异常: {ex.Message}", ex);
                }
            }
            
            _currentDeviceId = deviceId;
            CurrentDeviceIdDisplay = deviceId; // 更新UI显示
            
            return deviceId;
        }

        // 资源监控相关属性
        [ObservableProperty]
        private long _memoryUsageMB;

        [ObservableProperty]
        private int _threadCount;

        [ObservableProperty]
        private int _handleCount;

        [ObservableProperty]
        private string _uptime = "00:00:00";

        [ObservableProperty]
        private double _memoryGrowthRateMB;

        [ObservableProperty]
        private bool _isMemoryLeakSuspected;

        [ObservableProperty]
        private string _resourceStatus = "正常";

        public MainViewModel(
            Func<string, IModbusCommunicationService> modbusServiceFactory,
            IDatabaseService databaseService,
            ILoggerService logger,
            SettingsManager settingsManager,
            ResourceMonitorService? resourceMonitor = null)
        {
            _modbusServiceFactory = modbusServiceFactory ?? throw new ArgumentNullException(nameof(modbusServiceFactory));
            _databaseService = databaseService ?? throw new ArgumentNullException(nameof(databaseService));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _settingsManager = settingsManager ?? throw new ArgumentNullException(nameof(settingsManager));
            _resourceMonitor = resourceMonitor;

            // 初始化串口列表
            try
            {
                RefreshAvailablePorts();
            }
            catch (Exception ex)
            {
                _logger.Warning($"初始化串口列表失败: {ex.Message}");
            }

            // 初始化设置（使用 ConfigureAwait(false) 避免死锁，捕获异常避免程序崩溃）
            _ = Task.Run(async () =>
            {
                try
                {
                    await InitializeAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _logger.Error($"异步初始化失败: {ex.Message}", ex);
                    _logger.Error($"异常堆栈: {ex.StackTrace}", ex);
                    
                    // 在 UI 线程上显示错误（如果有的话）
                    try
                    {
                        if (System.Windows.Application.Current?.Dispatcher != null)
                        {
                            System.Windows.Application.Current.Dispatcher.Invoke(() =>
                            {
                                System.Windows.MessageBox.Show(
                                    $"初始化失败:\n{ex.Message}\n\n详细信息请查看日志文件。\n\n堆栈跟踪:\n{ex.StackTrace}",
                                    "初始化错误",
                                    System.Windows.MessageBoxButton.OK,
                                    System.Windows.MessageBoxImage.Error);
                            });
                        }
                    }
                    catch (Exception dispEx)
                    {
                        _logger.Error($"显示错误对话框失败: {dispEx.Message}");
                    }
                }
            });
        }

        partial void OnCommunicationTypeChanged(string value)
        {
            IsTcpMode = value == "TCP";
            IsRtuMode = value == "RTU";
            
            // 切换通信方式时，加载对应的寄存器地址
            if (_settings != null)
            {
                if (value == "TCP" && _settings.ModbusTcp != null)
                {
                    TemperatureRegisterAddress = _settings.ModbusTcp.TemperatureRegisterAddress;
                    HumidityRegisterAddress = _settings.ModbusTcp.HumidityRegisterAddress;
                }
                else if (value == "RTU" && _settings.ModbusRtu != null)
                {
                    TemperatureRegisterAddress = _settings.ModbusRtu.TemperatureRegisterAddress;
                    HumidityRegisterAddress = _settings.ModbusRtu.HumidityRegisterAddress;
                }
            }
        }

        private async Task InitializeAsync()
        {
            try
            {
                _settings = await _settingsManager.LoadSettingsAsync();
                
                // 加载配置到界面
                if (_settings != null)
                {
                    CommunicationType = _settings.CommunicationType ?? "TCP";
                    
                    if (_settings.ModbusTcp != null)
                    {
                        IpAddress = _settings.ModbusTcp.IpAddress;
                        Port = _settings.ModbusTcp.Port;
                    }
                    
                    if (_settings.ModbusRtu != null)
                    {
                        PortName = _settings.ModbusRtu.PortName;
                        BaudRate = _settings.ModbusRtu.BaudRate;
                        DataBits = _settings.ModbusRtu.DataBits;
                        StopBits = _settings.ModbusRtu.StopBits;
                        Parity = _settings.ModbusRtu.Parity;
                    }
                    
                    // 从当前通信方式获取 SlaveId 和寄存器地址
                    if (CommunicationType == "TCP" && _settings.ModbusTcp != null)
                    {
                        SlaveId = _settings.ModbusTcp.SlaveId;
                        TemperatureRegisterAddress = _settings.ModbusTcp.TemperatureRegisterAddress;
                        HumidityRegisterAddress = _settings.ModbusTcp.HumidityRegisterAddress;
                    }
                    else if (CommunicationType == "RTU" && _settings.ModbusRtu != null)
                    {
                        SlaveId = _settings.ModbusRtu.SlaveId;
                        TemperatureRegisterAddress = _settings.ModbusRtu.TemperatureRegisterAddress;
                        HumidityRegisterAddress = _settings.ModbusRtu.HumidityRegisterAddress;
                    }
                    else
                    {
                        SlaveId = 1;
                        TemperatureRegisterAddress = 0;
                        HumidityRegisterAddress = 1;
                    }
                    
                    TemperatureThreshold = _settings.Thresholds?.TemperatureThreshold ?? 30.0m;
                    HumidityThreshold = _settings.Thresholds?.HumidityThreshold ?? 80.0m;
                    EnableSoundAlarm = _settings.Thresholds?.EnableSoundAlarm ?? true;

                    // 加载预设列表
                    ThresholdPresets.Clear();
                    if (_settings.ThresholdPresets != null)
                    {
                        foreach (var preset in _settings.ThresholdPresets.OrderByDescending(p => p.UpdatedAt))
                        {
                            ThresholdPresets.Add(preset);
                        }
                    }
                    
                    // 加载设备列表（用于筛选）
                    await LoadAvailableDevicesAsync();
                }

                // 创建通信服务实例
                CreateModbusService();

                // 初始化数据库（不阻塞程序启动）
                try
                {
                    await _databaseService.InitializeDatabaseAsync();
                    _logger.Info("数据库初始化成功");
                    
                    // 初始化报警规则服务
                    if (_databaseService is DatabaseService dbService)
                    {
                        _alarmRuleService = dbService.GetAlarmRuleService();
                        if (_alarmRuleService != null)
                        {
                            _logger.Info("报警规则服务已初始化");
                        }
                    }
                }
                catch (Exception dbEx)
                {
                    _logger.Error($"数据库初始化失败: {dbEx.Message}", dbEx);
                    ConnectionStatusMessage = $"数据库连接失败: {dbEx.Message}。请检查:\n1. SQL Server 服务是否运行\n2. 服务器名称是否正确: DESKTOP-H3K4GLR\\KING\n3. 网络连接是否正常\n\n程序将继续运行，但数据无法保存到数据库。";
                    
                    // 显示警告消息框（非阻塞）
                    _ = System.Windows.Application.Current.Dispatcher.InvokeAsync(() =>
                    {
                        System.Windows.MessageBox.Show(
                            $"数据库初始化失败:\n{dbEx.Message}\n\n请检查:\n1. SQL Server 服务是否运行\n2. 服务器实例是否正确\n3. 网络连接是否正常\n\n程序将继续运行，但历史数据功能将不可用。",
                            "数据库连接警告",
                            System.Windows.MessageBoxButton.OK,
                            System.Windows.MessageBoxImage.Warning);
                    });
                }

                // 定时器将在连接成功后才启动，不再在初始化时启动
                _lastDataSaveTime = DateTime.MinValue;

                _logger.Info("应用程序初始化完成");
            }
            catch (Exception ex)
            {
                _logger.Error($"初始化失败: {ex.Message}", ex);
                ConnectionStatusMessage = $"初始化失败: {ex.Message}";
                
                // 显示错误消息框（非阻塞）
                _ = System.Windows.Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    System.Windows.MessageBox.Show(
                        $"应用程序初始化失败:\n{ex.Message}\n\n详细信息请查看日志文件。",
                        "初始化错误",
                        System.Windows.MessageBoxButton.OK,
                        System.Windows.MessageBoxImage.Error);
                });
            }
            
            // 启动资源监控 UI 更新
            if (_resourceMonitor != null)
            {
                StartResourceMonitoring();
            }
        }
        
        /// <summary>
        /// 启动资源监控 UI 更新
        /// </summary>
        private void StartResourceMonitoring()
        {
            // 立即更新一次
            UpdateResourceUsage();
            
            // 每 5 秒更新一次 UI
            _resourceUpdateTimer = new Timer(_ =>
            {
                System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                {
                    UpdateResourceUsage();
                });
            }, null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
        }
        
        /// <summary>
        /// 更新资源使用情况
        /// </summary>
        private void UpdateResourceUsage()
        {
            if (_resourceMonitor == null)
                return;
            
            try
            {
                var usage = _resourceMonitor.GetCurrentUsage();
                
                MemoryUsageMB = usage.MemoryMB;
                ThreadCount = usage.ThreadCount;
                HandleCount = usage.HandleCount;
                MemoryGrowthRateMB = usage.MemoryGrowthRateMB;
                IsMemoryLeakSuspected = usage.IsMemoryLeakSuspected;
                
                // 格式化运行时间
                var hours = (int)usage.Uptime.TotalHours;
                var minutes = usage.Uptime.Minutes;
                var seconds = usage.Uptime.Seconds;
                Uptime = $"{hours:D2}:{minutes:D2}:{seconds:D2}";
                
                // 更新资源状态
                if (usage.IsMemoryLeakSuspected)
                {
                    ResourceStatus = "⚠ 疑似内存泄漏";
                }
                else if (usage.MemoryMB > 512)
                {
                    ResourceStatus = "正常";
                }
                else
                {
                    ResourceStatus = "正常";
                }
            }
            catch (Exception ex)
            {
                _logger.Warning($"更新资源使用情况失败: {ex.Message}");
            }
        }

        private void CreateModbusService()
        {
            // 断开旧服务的事件订阅
            if (_modbusService != null)
            {
                _modbusService.DataReceived -= OnDataReceived;
                _modbusService.ConnectionChanged -= OnConnectionChanged;
                _modbusService.ConnectionStatusChanged -= OnConnectionStatusChanged;
                _modbusService.ErrorOccurred -= OnErrorOccurred;
                _modbusService.Dispose();
            }

            // 创建新服务实例
            _modbusService = _modbusServiceFactory(CommunicationType);

            // 配置重连策略和心跳检测
            if (_modbusService != null && _settings != null)
            {
                if (_modbusService is ModbusTcpClientService tcpService)
                {
                    // 配置 TCP 服务的重连策略和心跳检测
                    if (_settings.ModbusTcp != null)
                    {
                        tcpService.SetReconnectStrategy(_settings.ModbusTcp.ReconnectStrategy);
                        tcpService.SetHeartbeatSettings(_settings.ModbusTcp.Heartbeat);
                    }
                }
                else if (_modbusService is ModbusRtuClientService rtuService)
                {
                    // 配置 RTU 服务的重连策略和心跳检测
                    if (_settings.ModbusRtu != null)
                    {
                        rtuService.SetReconnectStrategy(_settings.ModbusRtu.ReconnectStrategy);
                        rtuService.SetHeartbeatSettings(_settings.ModbusRtu.Heartbeat);
                    }
                }
            }

            // 订阅新服务的事件
            if (_modbusService != null)
            {
                _modbusService.DataReceived += OnDataReceived;
                _modbusService.ConnectionChanged += OnConnectionChanged;
                _modbusService.ConnectionStatusChanged += OnConnectionStatusChanged;
                _modbusService.ErrorOccurred += OnErrorOccurred;
            }
        }

        [RelayCommand]
        private void RefreshAvailablePorts()
        {
            AvailablePorts.Clear();
            try
            {
                var ports = SerialPort.GetPortNames();
                foreach (var port in ports)
                {
                    AvailablePorts.Add(port);
                }
            }
            catch (Exception ex)
            {
                _logger.Error($"刷新串口列表失败: {ex.Message}");
            }
        }

        [RelayCommand]
        private async Task ConnectAsync()
        {
            try
            {
                // 输入验证
                if (CommunicationType == "TCP")
                {
                    if (string.IsNullOrWhiteSpace(IpAddress))
                    {
                        System.Windows.MessageBox.Show("请输入IP地址", "输入错误", 
                            System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
                        return;
                    }

                    if (Port < 1 || Port > 65535)
                    {
                        System.Windows.MessageBox.Show("端口号必须在1-65535之间", "输入错误", 
                            System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
                        return;
                    }

                    if (SlaveId < 1 || SlaveId > 247)
                    {
                        System.Windows.MessageBox.Show("从站ID必须在1-247之间", "输入错误", 
                            System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
                        return;
                    }

                    if (TemperatureRegisterAddress < 0 || TemperatureRegisterAddress > 65535)
                    {
                        System.Windows.MessageBox.Show("温度寄存器地址必须在0-65535之间", "输入错误", 
                            System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
                        return;
                    }

                    if (HumidityRegisterAddress < 0 || HumidityRegisterAddress > 65535)
                    {
                        System.Windows.MessageBox.Show("湿度寄存器地址必须在0-65535之间", "输入错误", 
                            System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
                        return;
                    }
                }
                else if (CommunicationType == "RTU")
                {
                    if (string.IsNullOrWhiteSpace(PortName))
                    {
                        System.Windows.MessageBox.Show("请选择串口", "输入错误", 
                            System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
                        return;
                    }

                    if (BaudRate <= 0)
                    {
                        System.Windows.MessageBox.Show("波特率必须大于0", "输入错误", 
                            System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
                        return;
                    }

                    if (DataBits < 5 || DataBits > 8)
                    {
                        System.Windows.MessageBox.Show("数据位必须在5-8之间", "输入错误", 
                            System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
                        return;
                    }

                    if (SlaveId < 1 || SlaveId > 247)
                    {
                        System.Windows.MessageBox.Show("从站ID必须在1-247之间", "输入错误", 
                            System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
                        return;
                    }

                    if (TemperatureRegisterAddress < 0 || TemperatureRegisterAddress > 65535)
                    {
                        System.Windows.MessageBox.Show("温度寄存器地址必须在0-65535之间", "输入错误", 
                            System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
                        return;
                    }

                    if (HumidityRegisterAddress < 0 || HumidityRegisterAddress > 65535)
                    {
                        System.Windows.MessageBox.Show("湿度寄存器地址必须在0-65535之间", "输入错误", 
                            System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
                        return;
                    }
                }

                if (_modbusService == null)
                {
                    CreateModbusService();
                }

                // 连接前清空旧数据，显示"—"
                // 确保重新连接时显示最新数据，而不是断开前的缓存值
                CurrentTemperature = -999;
                CurrentHumidity = -999;
                AlarmStatus = AlarmStatus.Normal;
                AlarmMessage = "正常";
                _isFirstDataReceived = 1; // 重置首次数据接收标志
                _firstSaveCompleted = false;
                _firstDataSaveTime = DateTime.MinValue;
                _lastDataSaveTime = DateTime.MinValue;
                
                // 更新连接状态：正在连接
                ConnectionStatus = ConnectionStatus.Connecting;
                UpdateConnectionStatusMessage(ConnectionStatus);
                
                if (CommunicationType == "TCP")
                {
                    _logger.Info($"正在连接到 TCP {IpAddress}:{Port}");
                }
                else if (CommunicationType == "RTU")
                {
                    _logger.Info($"正在连接到 RTU {PortName} (波特率: {BaudRate})");
                }

                bool success = false;
                
                if (CommunicationType == "TCP")
                {
                    success = await _modbusService!.ConnectTcpAsync(IpAddress, Port, SlaveId);
                }
                else if (CommunicationType == "RTU")
                {
                    success = await _modbusService!.ConnectRtuAsync(PortName, BaudRate, DataBits, StopBits, Parity, SlaveId);
                }

                if (success && !_isPolling)
                {
                    await StartPollingAsync();
                    
                    // 连接状态会通过 ConnectionStatusChanged 事件更新
                    // 连接成功后启动数据保存定时器（立即启动，之后每分钟保存一次）
                    StartDataSaveTimer();
                    
                    System.Windows.MessageBox.Show("连接成功", "提示", 
                        System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
                }
                else if (!success)
                {
                    ConnectionStatus = ConnectionStatus.Disconnected;
                    UpdateConnectionStatusMessage(ConnectionStatus);
                    // 连接失败，保持清空状态（已在上方清空）
                    System.Windows.MessageBox.Show("连接失败，请检查设备连接和配置", "连接失败", 
                        System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
                }
            }
            catch (Exception ex)
            {
                _logger.Error($"连接失败: {ex.Message}", ex);
                ConnectionStatusMessage = $"连接失败: {ex.Message}";
                System.Windows.MessageBox.Show($"连接失败: {ex.Message}", "错误", 
                    System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            }
        }

        [RelayCommand]
        private async Task DisconnectAsync()
        {
            try
            {
                ConnectionStatus = ConnectionStatus.Disconnected;
                ConnectionStatusMessage = "正在断开连接...";
                
                await StopPollingAsync();
                if (_modbusService != null)
                {
                    await _modbusService.DisconnectAsync();
                }
                
                // 清空数据并停止操作
                ClearDataAndStopOperations();
            }
            catch (Exception ex)
            {
                _logger.Error($"断开连接失败: {ex.Message}", ex);
                ConnectionStatus = ConnectionStatus.Disconnected;
                UpdateConnectionStatusMessage(ConnectionStatus);
            }
        }

        private async Task StartPollingAsync()
        {
            if (_isPolling || _modbusService == null)
                return;

            try
            {
                if (_settings == null)
                {
                    _logger.Error("设置未初始化，无法启动轮询");
                    return;
                }

                // 使用UI中的寄存器地址值
                ushort tempReg = TemperatureRegisterAddress;
                ushort humReg = HumidityRegisterAddress;
                int timeout = 2;

                if (CommunicationType == "TCP" && _settings.ModbusTcp != null)
                {
                    timeout = _settings.ModbusTcp.TimeoutSeconds;
                }
                else if (CommunicationType == "RTU" && _settings.ModbusRtu != null)
                {
                    timeout = _settings.ModbusRtu.TimeoutSeconds;
                }

                await _modbusService.StartPollingAsync(
                    tempReg,
                    humReg,
                    _settings.PollingIntervalSeconds,
                    timeout);
                _isPolling = true;
                _logger.Info($"开始轮询数据 (温度寄存器: {tempReg}, 湿度寄存器: {humReg})");
            }
            catch (Exception ex)
            {
                _logger.Error($"启动轮询失败: {ex.Message}", ex);
            }
        }

        private async Task StopPollingAsync()
        {
            if (!_isPolling)
                return;

            try
            {
                if (_modbusService != null)
                {
                    await _modbusService.StopPollingAsync();
                }
                _isPolling = false;
                _logger.Info("停止轮询数据");
            }
            catch (Exception ex)
            {
                _logger.Error($"停止轮询失败: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// 启动数据保存定时器（连接成功后调用）
        /// </summary>
        private void StartDataSaveTimer()
        {
            try
            {
                // 先停止旧的定时器（如果存在）
                StopDataSaveTimer();

                // 重置首次数据接收标志和时间戳
                _isFirstDataReceived = 1;
                _firstDataSaveTime = DateTime.MinValue;
                _lastDataSaveTime = DateTime.MinValue;
                _firstSaveCompleted = false;
                
                // 启动定时器，1分钟后第一次执行，之后每分钟执行一次
                // 首次数据会在 OnDataReceived 中立即保存，定时器只负责后续的定时保存
                _dataSaveTimer = new Timer(OnDataSaveTimer, null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
                _logger.Info("数据保存定时器已启动（1分钟后第一次执行，之后每分钟保存一次）");
            }
            catch (Exception ex)
            {
                _logger.Error($"启动数据保存定时器失败: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// 停止数据保存定时器（断开连接时调用）
        /// </summary>
        private void StopDataSaveTimer()
        {
            try
            {
                if (_dataSaveTimer != null)
                {
                    _dataSaveTimer.Dispose();
                    _dataSaveTimer = null;
                    _logger.Info("数据保存定时器已停止");
                }
            }
            catch (Exception ex)
            {
                _logger.Error($"停止数据保存定时器失败: {ex.Message}", ex);
            }
        }

        [RelayCommand]
        private async Task SaveSettingsAsync()
        {
            try
            {
                if (_settings == null)
                {
                    _settings = await _settingsManager.LoadSettingsAsync();
                }

                _settings.CommunicationType = CommunicationType;

                // 保存 TCP 设置
                if (_settings.ModbusTcp == null)
                {
                    _settings.ModbusTcp = new ModbusTcpSettings();
                }
                _settings.ModbusTcp.IpAddress = IpAddress;
                _settings.ModbusTcp.Port = Port;
                _settings.ModbusTcp.SlaveId = SlaveId;
                _settings.ModbusTcp.TemperatureRegisterAddress = TemperatureRegisterAddress;
                _settings.ModbusTcp.HumidityRegisterAddress = HumidityRegisterAddress;

                // 保存 RTU 设置
                if (_settings.ModbusRtu == null)
                {
                    _settings.ModbusRtu = new ModbusRtuSettings();
                }
                _settings.ModbusRtu.PortName = PortName;
                _settings.ModbusRtu.BaudRate = BaudRate;
                _settings.ModbusRtu.DataBits = DataBits;
                _settings.ModbusRtu.StopBits = StopBits;
                _settings.ModbusRtu.Parity = Parity;
                _settings.ModbusRtu.SlaveId = SlaveId;
                _settings.ModbusRtu.TemperatureRegisterAddress = TemperatureRegisterAddress;
                _settings.ModbusRtu.HumidityRegisterAddress = HumidityRegisterAddress;

                // 保存阈值设置
                _settings.Thresholds.TemperatureThreshold = TemperatureThreshold;
                _settings.Thresholds.HumidityThreshold = HumidityThreshold;
                _settings.Thresholds.EnableSoundAlarm = EnableSoundAlarm;

                await _settingsManager.SaveSettingsAsync(_settings);
                
                // 如果通信方式改变，重新创建服务
                CreateModbusService();
                
                _logger.Info("设置保存成功");
            }
            catch (Exception ex)
            {
                _logger.Error($"保存设置失败: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// 保存当前阈值设置为预设
        /// </summary>
        [RelayCommand]
        private async Task SaveAsPresetAsync()
        {
            try
            {
                if (string.IsNullOrWhiteSpace(PresetName))
                {
                    System.Windows.MessageBox.Show("请输入预设名称", "提示",
                        System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
                    return;
                }

                if (_settings == null)
                {
                    _settings = await _settingsManager.LoadSettingsAsync();
                }

                // 检查是否已存在同名预设
                var existingPreset = _settings.ThresholdPresets?.FirstOrDefault(p => p.Name == PresetName);
                if (existingPreset != null)
                {
                    var result = System.Windows.MessageBox.Show(
                        $"预设 \"{PresetName}\" 已存在，是否覆盖？",
                        "确认",
                        System.Windows.MessageBoxButton.YesNo,
                        System.Windows.MessageBoxImage.Question);
                    
                    if (result == System.Windows.MessageBoxResult.Yes)
                    {
                        // 更新现有预设
                        existingPreset.TemperatureThreshold = TemperatureThreshold;
                        existingPreset.HumidityThreshold = HumidityThreshold;
                        existingPreset.UpdatedAt = DateTime.Now;
                    }
                    else
                    {
                        return;
                    }
                }
                else
                {
                    // 创建新预设
                    var newPreset = new ThresholdPreset
                    {
                        Name = PresetName,
                        TemperatureThreshold = TemperatureThreshold,
                        HumidityThreshold = HumidityThreshold,
                        CreatedAt = DateTime.Now,
                        UpdatedAt = DateTime.Now
                    };

                    if (_settings.ThresholdPresets == null)
                    {
                        _settings.ThresholdPresets = new List<ThresholdPreset>();
                    }
                    _settings.ThresholdPresets.Add(newPreset);
                }

                // 保存设置
                await _settingsManager.SaveSettingsAsync(_settings);

                // 刷新预设列表
                ThresholdPresets.Clear();
                if (_settings.ThresholdPresets != null)
                {
                    foreach (var preset in _settings.ThresholdPresets.OrderByDescending(p => p.UpdatedAt))
                    {
                        ThresholdPresets.Add(preset);
                    }
                }

                System.Windows.MessageBox.Show("预设保存成功", "提示",
                    System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
                var savedPresetName = PresetName;
                PresetName = ""; // 清空预设名称
                
                _logger.Info($"保存预设成功: {savedPresetName}");
            }
            catch (Exception ex)
            {
                _logger.Error($"保存预设失败: {ex.Message}", ex);
                System.Windows.MessageBox.Show($"保存预设失败: {ex.Message}", "错误",
                    System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// 加载选中的预设
        /// </summary>
        [RelayCommand]
        private void LoadPreset()
        {
            try
            {
                if (SelectedPreset == null)
                {
                    System.Windows.MessageBox.Show("请先选择要加载的预设", "提示",
                        System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
                    return;
                }

                TemperatureThreshold = SelectedPreset.TemperatureThreshold;
                HumidityThreshold = SelectedPreset.HumidityThreshold;
                
                System.Windows.MessageBox.Show($"已加载预设 \"{SelectedPreset.Name}\"", "提示",
                    System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
                
                _logger.Info($"加载预设: {SelectedPreset.Name} (温度: {TemperatureThreshold}℃, 湿度: {HumidityThreshold}%)");
            }
            catch (Exception ex)
            {
                _logger.Error($"加载预设失败: {ex.Message}", ex);
                System.Windows.MessageBox.Show($"加载预设失败: {ex.Message}", "错误",
                    System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// 编辑选中的预设
        /// </summary>
        [RelayCommand]
        private async Task EditPresetAsync()
        {
            try
            {
                if (SelectedPreset == null)
                {
                    System.Windows.MessageBox.Show("请先选择要编辑的预设", "提示",
                        System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
                    return;
                }

                // 使用 WPF 对话框编辑预设
                var dialog = new Views.EditPresetDialog(SelectedPreset)
                {
                    Owner = System.Windows.Application.Current.MainWindow
                };

                if (dialog.ShowDialog() == true && dialog.Preset != null)
                {
                    if (_settings == null)
                    {
                        _settings = await _settingsManager.LoadSettingsAsync();
                    }

                    // 如果名称改变，检查是否与其他预设重名
                    if (dialog.PresetName != SelectedPreset.Name)
                    {
                        var existingPreset = _settings.ThresholdPresets?.FirstOrDefault(p => p.Name == dialog.PresetName && p.Id != SelectedPreset.Id);
                        if (existingPreset != null)
                        {
                            System.Windows.MessageBox.Show($"预设名称 \"{dialog.PresetName}\" 已存在", "提示",
                                System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
                            return;
                        }
                    }

                    // 保存设置
                    await _settingsManager.SaveSettingsAsync(_settings);

                    // 刷新预设列表
                    ThresholdPresets.Clear();
                    if (_settings.ThresholdPresets != null)
                    {
                        foreach (var preset in _settings.ThresholdPresets.OrderByDescending(p => p.UpdatedAt))
                        {
                            ThresholdPresets.Add(preset);
                        }
                    }

                    // 重新选中当前预设
                    SelectedPreset = ThresholdPresets.FirstOrDefault(p => p.Id == SelectedPreset.Id);

                    System.Windows.MessageBox.Show("预设编辑成功", "提示",
                        System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
                    
                    _logger.Info($"编辑预设成功: {SelectedPreset.Name}");
                }
            }
            catch (Exception ex)
            {
                _logger.Error($"编辑预设失败: {ex.Message}", ex);
                System.Windows.MessageBox.Show($"编辑预设失败: {ex.Message}", "错误",
                    System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// 删除选中的预设
        /// </summary>
        [RelayCommand]
        private async Task DeletePresetAsync()
        {
            try
            {
                if (SelectedPreset == null)
                {
                    System.Windows.MessageBox.Show("请先选择要删除的预设", "提示",
                        System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
                    return;
                }

                var result = System.Windows.MessageBox.Show(
                    $"确定要删除预设 \"{SelectedPreset.Name}\" 吗？",
                    "确认删除",
                    System.Windows.MessageBoxButton.YesNo,
                    System.Windows.MessageBoxImage.Question);

                if (result == System.Windows.MessageBoxResult.Yes)
                {
                    if (_settings == null)
                    {
                        _settings = await _settingsManager.LoadSettingsAsync();
                    }

                    if (_settings.ThresholdPresets != null)
                    {
                        var presetToRemove = _settings.ThresholdPresets.FirstOrDefault(p => p.Id == SelectedPreset.Id);
                        if (presetToRemove != null)
                        {
                            _settings.ThresholdPresets.Remove(presetToRemove);
                        }
                        await _settingsManager.SaveSettingsAsync(_settings);

                        // 刷新预设列表
                        ThresholdPresets.Clear();
                        foreach (var preset in _settings.ThresholdPresets.OrderByDescending(p => p.UpdatedAt))
                        {
                            ThresholdPresets.Add(preset);
                        }

                        var deletedPresetName = SelectedPreset.Name;
                        SelectedPreset = null;

                        System.Windows.MessageBox.Show("预设删除成功", "提示",
                            System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
                        
                        _logger.Info($"删除预设成功: {deletedPresetName}");
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.Error($"删除预设失败: {ex.Message}", ex);
                System.Windows.MessageBox.Show($"删除预设失败: {ex.Message}", "错误",
                    System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            }
        }

        [RelayCommand(CanExecute = nameof(CanQueryHistory))]
        private async Task QueryHistoryAsync()
        {
            if (IsQuerying)
                return;

            // 查询时重置到第一页
            CurrentPageIndex = 0;
            await LoadHistoryDataPageAsync();
        }

        /// <summary>
        /// 查询按钮是否可以点击
        /// </summary>
        private bool CanQueryHistory()
        {
            // 如果正在查询，禁用按钮
            if (IsQuerying)
                return false;

            // 验证日期是否已选择
            if (!StartDate.HasValue || !EndDate.HasValue)
                return false;

            // 验证日期范围
            if (StartDate.Value > EndDate.Value)
                return false;

            return true;
        }

        /// <summary>
        /// 加载指定页的历史数据
        /// </summary>
        private async Task LoadHistoryDataPageAsync()
        {
            if (IsQuerying)
                return;

            IsQuerying = true;
            try
            {
                // 确保日期有值
                if (!StartDate.HasValue || !EndDate.HasValue)
                {
                    System.Windows.MessageBox.Show("请选择开始日期和结束日期", "提示",
                        System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
                    return;
                }

                // 确保结束日期包含当前时间，以便获取最新数据
                var startDateForQuery = StartDate.Value.Date; // 开始日期从00:00:00开始
                var endDateForQuery = EndDate.Value.Date; // 结束日期的日期部分
                
                // 如果结束日期是今天，则使用当前时间；否则使用该日期的23:59:59
                if (endDateForQuery.Date == DateTime.Today)
                {
                    endDateForQuery = DateTime.Now; // 包含当前时间，获取最新数据
                }
                else
                {
                    endDateForQuery = endDateForQuery.AddDays(1).AddSeconds(-1); // 使用该日期的23:59:59
                }

                var result = await _databaseService.QueryHistoryDataPagedAsync(startDateForQuery, endDateForQuery, CurrentPageIndex, PageSize, SelectedDeviceId);
                
                // 确保在 UI 线程上更新集合
                Application.Current.Dispatcher.Invoke(() =>
                {
                    HistoryData.Clear();
                    foreach (var item in result.Data)
                    {
                        HistoryData.Add(item);
                    }

                    // 更新分页信息
                    TotalRecords = result.TotalCount;
                    TotalPages = result.TotalPages;
                    HasPreviousPage = result.HasPreviousPage;
                    HasNextPage = result.HasNextPage;
                    UpdatePaginationInfo();

                    // 显示查询成功提示
                    if (result.TotalCount > 0)
                    {
                        QueryStatusMessage = $"查询成功，共找到 {result.TotalCount} 条记录";
                        // 3秒后自动清除提示
                        ClearQueryStatusMessageAfterDelay(3000);
                    }
                    else
                    {
                        QueryStatusMessage = "未查询到数据";
                        ClearQueryStatusMessageAfterDelay(3000);
                    }
                });

                _logger.Info($"查询到 {result.TotalCount} 条历史记录，当前显示第 {CurrentPageIndex + 1}/{TotalPages} 页（{result.Data.Count} 条）");
            }
            catch (Exception ex)
            {
                _logger.Error($"查询历史数据失败: {ex.Message}", ex);
                
                // 在 UI 线程上显示错误提示
                Application.Current.Dispatcher.Invoke(() =>
                {
                    QueryStatusMessage = $"查询失败: {ex.Message}";
                    ClearQueryStatusMessageAfterDelay(5000); // 错误提示显示5秒
                });
            }
            finally
            {
                IsQuerying = false;
                // 通知命令状态可能已改变
                QueryHistoryCommand?.NotifyCanExecuteChanged();
            }
        }

        /// <summary>
        /// 更新分页信息显示文本
        /// </summary>
        private void UpdatePaginationInfo()
        {
            if (TotalRecords == 0)
            {
                PaginationInfo = "无数据";
            }
            else
            {
                var startRecord = TotalRecords > 0 ? CurrentPageIndex * PageSize + 1 : 0;
                var endRecord = Math.Min((CurrentPageIndex + 1) * PageSize, TotalRecords);
                PaginationInfo = $"共 {TotalRecords} 条，第 {startRecord}-{endRecord} 条，第 {CurrentPageIndex + 1}/{TotalPages} 页";
            }
        }

        [RelayCommand]
        private async Task FirstPageAsync()
        {
            CurrentPageIndex = 0;
            await LoadHistoryDataPageAsync();
        }

        [RelayCommand]
        private async Task PreviousPageAsync()
        {
            if (HasPreviousPage)
            {
                CurrentPageIndex--;
                await LoadHistoryDataPageAsync();
            }
        }

        [RelayCommand]
        private async Task NextPageAsync()
        {
            if (HasNextPage)
            {
                CurrentPageIndex++;
                await LoadHistoryDataPageAsync();
            }
        }

        [RelayCommand]
        private async Task LastPageAsync()
        {
            if (TotalPages > 0)
            {
                CurrentPageIndex = TotalPages - 1;
                await LoadHistoryDataPageAsync();
            }
        }

        /// <summary>
        /// 每页记录数变更时的处理
        /// </summary>
        partial void OnPageSizeChanged(int value)
        {
            // 同步更新PageSizeText以保持ComboBox显示正确
            PageSizeText = value.ToString();
            
            if (value > 0 && !IsQuerying)
            {
                CurrentPageIndex = 0; // 重置到第一页
                _ = LoadHistoryDataPageAsync(); // 异步加载，不阻塞
            }
        }

        /// <summary>
        /// 每页记录数字符串变更时的处理（用于ComboBox绑定）
        /// </summary>
        partial void OnPageSizeTextChanged(string value)
        {
            if (int.TryParse(value, out var pageSize) && pageSize > 0)
            {
                PageSize = pageSize;
            }
        }

        [RelayCommand]
        private async Task QueryAlarmHistoryAsync()
        {
            if (IsQueryingAlarms)
                return;

            // 查询时重置到第一页
            AlarmCurrentPageIndex = 0;
            await LoadAlarmHistoryPageAsync();
        }

        /// <summary>
        /// 加载指定页的报警历史数据
        /// </summary>
        private async Task LoadAlarmHistoryPageAsync()
        {
            if (IsQueryingAlarms)
                return;

            IsQueryingAlarms = true;
            try
            {
                // 确保日期有值
                if (!StartDate.HasValue || !EndDate.HasValue)
                {
                    System.Windows.MessageBox.Show("请选择开始日期和结束日期", "提示",
                        System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
                    return;
                }

                var result = await _databaseService.QueryAlarmHistoryPagedAsync(StartDate.Value, EndDate.Value, AlarmCurrentPageIndex, AlarmPageSize, SelectedDeviceId);
                
                // 确保在 UI 线程上更新集合
                Application.Current.Dispatcher.Invoke(() =>
                {
                    AlarmHistory.Clear();
                    foreach (var item in result.Data)
                    {
                        AlarmHistory.Add(item);
                    }

                    // 计算未确认报警列表
                    UnacknowledgedAlarms.Clear();
                    foreach (var alarm in AlarmHistory.Where(a => !a.IsAcknowledged))
                    {
                        UnacknowledgedAlarms.Add(alarm);
                    }
                    HasUnacknowledgedAlarms = UnacknowledgedAlarms.Count > 0;

                    // 更新分页信息
                    AlarmTotalRecords = result.TotalCount;
                    AlarmTotalPages = result.TotalPages;
                    AlarmHasPreviousPage = result.HasPreviousPage;
                    AlarmHasNextPage = result.HasNextPage;
                    UpdateAlarmPaginationInfo();
                });

                _logger.Info($"查询到 {result.TotalCount} 条报警记录，当前显示第 {AlarmCurrentPageIndex + 1}/{AlarmTotalPages} 页（{result.Data.Count} 条）");
                
                if (result.TotalCount == 0)
                {
                    System.Windows.MessageBox.Show("未查询到报警记录", "提示", 
                        System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                _logger.Error($"查询报警历史失败: {ex.Message}", ex);
                System.Windows.MessageBox.Show($"查询失败: {ex.Message}", "错误", 
                    System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            }
            finally
            {
                IsQueryingAlarms = false;
            }
        }

        /// <summary>
        /// 更新报警历史分页信息显示文本
        /// </summary>
        private void UpdateAlarmPaginationInfo()
        {
            if (AlarmTotalRecords == 0)
            {
                AlarmPaginationInfo = "无数据";
            }
            else
            {
                var startRecord = AlarmTotalRecords > 0 ? AlarmCurrentPageIndex * AlarmPageSize + 1 : 0;
                var endRecord = Math.Min((AlarmCurrentPageIndex + 1) * AlarmPageSize, AlarmTotalRecords);
                AlarmPaginationInfo = $"共 {AlarmTotalRecords} 条，第 {startRecord}-{endRecord} 条，第 {AlarmCurrentPageIndex + 1}/{AlarmTotalPages} 页";
            }
        }

        [RelayCommand]
        private async Task AlarmFirstPageAsync()
        {
            AlarmCurrentPageIndex = 0;
            await LoadAlarmHistoryPageAsync();
        }

        [RelayCommand]
        private async Task AlarmPreviousPageAsync()
        {
            if (AlarmHasPreviousPage)
            {
                AlarmCurrentPageIndex--;
                await LoadAlarmHistoryPageAsync();
            }
        }

        [RelayCommand]
        private async Task AlarmNextPageAsync()
        {
            if (AlarmHasNextPage)
            {
                AlarmCurrentPageIndex++;
                await LoadAlarmHistoryPageAsync();
            }
        }

        [RelayCommand]
        private async Task AlarmLastPageAsync()
        {
            if (AlarmTotalPages > 0)
            {
                AlarmCurrentPageIndex = AlarmTotalPages - 1;
                await LoadAlarmHistoryPageAsync();
            }
        }

        /// <summary>
        /// 报警历史每页记录数变更时的处理
        /// </summary>
        partial void OnAlarmPageSizeChanged(int value)
        {
            // 同步更新AlarmPageSizeText以保持ComboBox显示正确
            AlarmPageSizeText = value.ToString();
            
            if (value > 0 && !IsQueryingAlarms)
            {
                AlarmCurrentPageIndex = 0; // 重置到第一页
                _ = LoadAlarmHistoryPageAsync(); // 异步加载，不阻塞
            }
        }

        /// <summary>
        /// 报警历史每页记录数字符串变更时的处理（用于ComboBox绑定）
        /// </summary>
        partial void OnAlarmPageSizeTextChanged(string value)
        {
            if (int.TryParse(value, out var pageSize) && pageSize > 0)
            {
                AlarmPageSize = pageSize;
            }
        }

        /// <summary>
        /// 确认当前选中的报警
        /// </summary>
        [RelayCommand]
        private async Task AcknowledgeSelectedAlarmAsync()
        {
            if (SelectedAlarmRecord == null)
            {
                return;
            }

            try
            {
                var userName = AcknowledgeUserName;
                if (string.IsNullOrWhiteSpace(userName))
                {
                    userName = Interaction.InputBox("请输入确认人名称：", "确认报警", "操作员");
                    if (string.IsNullOrWhiteSpace(userName))
                    {
                        return;
                    }

                    AcknowledgeUserName = userName;
                }

                await _databaseService.AcknowledgeAlarmAsync(SelectedAlarmRecord.Id, userName);

                System.Windows.MessageBox.Show("报警已确认。", "提示",
                    System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);

                // 重新加载当前页，刷新确认状态和未确认列表
                await LoadAlarmHistoryPageAsync();
            }
            catch (Exception ex)
            {
                _logger.Error($"确认报警失败: {ex.Message}", ex);
                System.Windows.MessageBox.Show($"确认报警失败: {ex.Message}", "错误",
                    System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            }
        }

        [RelayCommand]
        private async Task ExportToCsvAsync()
        {
            if (HistoryData.Count == 0)
            {
                _logger.Warning("没有数据可导出");
                return;
            }

            try
            {
                var fileName = $"SensorData_{DateTime.Now:yyyyMMdd_HHmmss}.csv";

                // 让用户选择导出位置
                var dialog = new SaveFileDialog
                {
                    Title = "导出历史数据为 CSV",
                    FileName = fileName,
                    Filter = "CSV 文件 (*.csv)|*.csv|所有文件 (*.*)|*.*",
                    DefaultExt = ".csv",
                    AddExtension = true,
                    InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
                };

                var result = dialog.ShowDialog();
                if (result != true || string.IsNullOrWhiteSpace(dialog.FileName))
                {
                    _logger.Info("用户取消了 CSV 导出");
                    return;
                }

                var filePath = dialog.FileName;

                await using var writer = new StreamWriter(filePath, false, System.Text.Encoding.UTF8);
                
                // 写入 CSV 头
                await writer.WriteLineAsync("ID,温度(℃),湿度(%RH),时间戳");

                // 写入数据
                foreach (var item in HistoryData)
                {
                    await writer.WriteLineAsync(
                        $"{item.Id}," +
                        $"{item.Temperature.ToString("F2", CultureInfo.InvariantCulture)}," +
                        $"{item.Humidity.ToString("F2", CultureInfo.InvariantCulture)}," +
                        $"'{item.Timestamp:yyyy-MM-dd HH:mm:ss}");
                }

                _logger.Info($"数据已导出到: {filePath}");
                
                // 可以显示消息框，但这里只记录日志
                System.Windows.MessageBox.Show($"数据已导出到:\n{filePath}", "导出成功", 
                    System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                _logger.Error($"导出 CSV 失败: {ex.Message}", ex);
                System.Windows.MessageBox.Show($"导出失败: {ex.Message}", "错误", 
                    System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            }
        }

        private void OnDataReceived(object? sender, (decimal temperature, decimal humidity) data)
        {
            // 确保在 UI 线程更新
            App.Current.Dispatcher.Invoke(() =>
            {
                // 仅当连接成功时才更新数据（简化条件判断）
                if (ConnectionStatus == ConnectionStatus.Connected)
                {
                    CurrentTemperature = data.temperature;
                    CurrentHumidity = data.humidity;

                    // 检查报警
                    CheckAlarm(data.temperature, data.humidity);
                }
                else
                {
                    // 连接状态异常，不更新数据
                    _logger.Warning($"收到数据但连接状态异常: {ConnectionStatus}，忽略数据更新");
                    return;
                }

                // 第一次接收到数据时，立即保存一次（使用原子操作确保只执行一次）
                if (Interlocked.CompareExchange(ref _isFirstDataReceived, 0, 1) == 1 && 
                    IsConnected && (data.temperature != 0 || data.humidity != 0) &&
                    !_firstSaveCompleted) // 额外检查：确保首次保存未完成
                {
                    _ = Task.Run(async () =>
                    {
                        // 使用锁确保同时只有一个保存操作
                        if (!await _saveLock.WaitAsync(1000)) // 等待最多1秒获取锁
                        {
                            _logger.Info("首次保存操作正在进行中，跳过本次保存");
                            return;
                        }

                        try
                        {
                            // 双重检查：在获取锁后再次检查是否已完成
                            if (_firstSaveCompleted)
                            {
                                _logger.Info("首次保存已完成，跳过本次保存");
                                return;
                            }

                            // 检查时间间隔，避免在获取锁的过程中重复保存
                            var timeSinceLastSave = (DateTime.Now - _lastDataSaveTime).TotalSeconds;
                            if (timeSinceLastSave < 2 && _lastDataSaveTime != DateTime.MinValue)
                            {
                                _logger.Info($"距离上次保存仅 {timeSinceLastSave:F2} 秒，跳过首次保存");
                                return;
                            }

                            var deviceId = GetOrCreateDeviceId();
                            var rawData = GenerateRawData(data.temperature, data.humidity);
                            var qualityFlag = EvaluateQualityFlag(data.temperature, data.humidity);
                            await _databaseService.SaveSensorDataAsync(data.temperature, data.humidity, deviceId, rawData, qualityFlag);
                            await _databaseService.UpdateDeviceLastSeenAsync(deviceId);
                            
                            var now = DateTime.Now;
                            _lastDataSaveTime = now;
                            _firstDataSaveTime = now;
                            _firstSaveCompleted = true; // 标记首次保存已完成
                            _logger.Info($"连接成功后首次接收到数据，立即保存: 温度={data.temperature:F2}℃, 湿度={data.humidity:F2}%RH, 设备ID={deviceId}");
                        }
                        catch (Exception ex)
                        {
                            _logger.Error($"首次保存数据失败: {ex.Message}", ex);
                            // 保存失败时，重置标志，允许重试
                            Interlocked.Exchange(ref _isFirstDataReceived, 1);
                            _firstSaveCompleted = false;
                        }
                        finally
                        {
                            _saveLock.Release();
                        }
                    });
                }
            });
        }

        private async void CheckAlarm(decimal temperature, decimal humidity)
        {
            AlarmStatus newStatus = AlarmStatus.Normal;
            string newMessage = "正常";
            List<(string AlarmType, string Level, decimal Value, decimal Threshold, string Message)> triggeredAlarms = new();
            
            // 优先使用报警规则检查
            if (_alarmRuleService != null)
            {
                try
                {
                    var deviceId = GetOrCreateDeviceId();
                    var rules = await _alarmRuleService.GetEnabledRulesAsync(deviceId);
                    
                    if (rules != null && rules.Count > 0)
                    {
                        // 使用报警规则检查
                        var now = DateTime.Now;
                        
                        foreach (var rule in rules)
                        {
                            try
                            {
                                var value = AlarmRuleService.GetParameterValue(rule.Parameter, temperature, humidity);
                                var isTriggered = AlarmRuleService.CheckRuleCondition(value, rule.Operator, rule.ThresholdValue);
                                
                                if (isTriggered)
                                {
                                    // 条件满足（超限）- 实现"连续超限才触发"逻辑
                                    var shouldTrigger = false;
                                    
                                    if (rule.DelaySeconds > 0)
                                    {
                                        // 需要持续超限一段时间才触发
                                        if (!_alarmRuleTriggerTimes.ContainsKey(rule.RuleId))
                                        {
                                            // 首次触发，记录开始超限的时间，但不立即报警
                                            _alarmRuleTriggerTimes[rule.RuleId] = now;
                                            shouldTrigger = false;
                                            _logger.Info($"规则 {rule.RuleId} 开始超限计时，需持续 {rule.DelaySeconds} 秒");
                                        }
                                        else
                                        {
                                            // 已有触发记录，检查是否连续超限达到 DelaySeconds
                                            var firstTriggerTime = _alarmRuleTriggerTimes[rule.RuleId];
                                            var continuousDuration = (now - firstTriggerTime).TotalSeconds;
                                            
                                            if (continuousDuration >= rule.DelaySeconds)
                                            {
                                                // 连续超限时间达标，触发报警
                                                shouldTrigger = true;
                                                _logger.Info($"规则 {rule.RuleId} 连续超限 {continuousDuration:F1} 秒，触发报警");
                                            }
                                            else
                                            {
                                                // 连续超限时间不足，继续等待
                                                shouldTrigger = false;
                                            }
                                        }
                                    }
                                    else
                                    {
                                        // DelaySeconds = 0，立即触发
                                        shouldTrigger = true;
                                    }
                                    
                                    if (shouldTrigger)
                                    {
                                        var paramName = rule.Parameter.ToUpper() == "TEMPERATURE" ? "温度" : "湿度";
                                        var unit = rule.Parameter.ToUpper() == "TEMPERATURE" ? "℃" : "%";
                                        var alarmMsg = $"{paramName}超标 ({value:F1}{unit} {rule.Operator} {rule.ThresholdValue:F1}{unit})";
                                        
                                        triggeredAlarms.Add((rule.Parameter, rule.Level, value, rule.ThresholdValue, alarmMsg));
                                    }
                                }
                                else
                                {
                                    // 条件不满足（恢复正常），清除触发记录，重置计时
                                    if (_alarmRuleTriggerTimes.ContainsKey(rule.RuleId))
                                    {
                                        _logger.Info($"规则 {rule.RuleId} 已恢复正常，重置计时");
                                        _alarmRuleTriggerTimes.Remove(rule.RuleId);
                                    }
                                }
                            }
                            catch (Exception ex)
                            {
                                _logger.Warning($"检查报警规则 {rule.RuleId} 时出错: {ex.Message}");
                            }
                        }
                        
                        // 根据触发的报警确定状态
                        if (triggeredAlarms.Count > 0)
                        {
                            var tempAlarm = triggeredAlarms.Any(a => a.AlarmType.ToUpper() == "TEMPERATURE");
                            var humAlarm = triggeredAlarms.Any(a => a.AlarmType.ToUpper() == "HUMIDITY");
                            
                            // 确定最高报警级别（用于指示灯颜色）
                            string highestLevel = "正常";
                            foreach (var alarm in triggeredAlarms)
                            {
                                if (alarm.Level == "严重")
                                {
                                    highestLevel = "严重";
                                    break; // 严重是最高级别
                                }
                                else if (alarm.Level == "一般" && highestLevel != "严重")
                                {
                                    highestLevel = "一般";
                                }
                                else if (alarm.Level == "预警" && highestLevel != "一般" && highestLevel != "严重")
                                {
                                    highestLevel = "预警";
                                }
                            }
                            AlarmLevel = highestLevel;
                            
                            if (tempAlarm && humAlarm)
                            {
                                newStatus = AlarmStatus.Both;
                                newMessage = string.Join(", ", triggeredAlarms.Select(a => a.Message));
                            }
                            else if (tempAlarm)
                            {
                                newStatus = AlarmStatus.Temperature;
                                newMessage = triggeredAlarms.First(a => a.AlarmType.ToUpper() == "TEMPERATURE").Message;
                            }
                            else if (humAlarm)
                            {
                                newStatus = AlarmStatus.Humidity;
                                newMessage = triggeredAlarms.First(a => a.AlarmType.ToUpper() == "HUMIDITY").Message;
                            }
                        }
                        else
                        {
                            AlarmLevel = "正常";
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger.Warning($"使用报警规则检查失败，回退到阈值检查: {ex.Message}");
                    // 回退到旧的阈值逻辑
                    triggeredAlarms = null;
                }
            }
            
            // 如果没有规则或规则检查失败，使用旧的阈值逻辑（向后兼容）
            if (triggeredAlarms == null || triggeredAlarms.Count == 0)
            {
                var tempAlarm = temperature > TemperatureThreshold;
                var humAlarm = humidity > HumidityThreshold;

                if (tempAlarm && humAlarm)
                {
                    newStatus = AlarmStatus.Both;
                    newMessage = $"温度超标 ({temperature:F1}℃ > {TemperatureThreshold:F1}℃), 湿度超标 ({humidity:F1}% > {HumidityThreshold:F1}%)";
                    AlarmLevel = "一般"; // 向后兼容模式默认为一般级别
                    triggeredAlarms = new List<(string, string, decimal, decimal, string)>
                    {
                        ("Temperature", "一般", temperature, TemperatureThreshold, $"温度超标 ({temperature:F1}℃ > {TemperatureThreshold:F1}℃)"),
                        ("Humidity", "一般", humidity, HumidityThreshold, $"湿度超标 ({humidity:F1}% > {HumidityThreshold:F1}%)")
                    };
                }
                else if (tempAlarm)
                {
                    newStatus = AlarmStatus.Temperature;
                    newMessage = $"温度超标 ({temperature:F1}℃ > {TemperatureThreshold:F1}℃)";
                    AlarmLevel = "一般";
                    triggeredAlarms = new List<(string, string, decimal, decimal, string)>
                    {
                        ("Temperature", "一般", temperature, TemperatureThreshold, newMessage)
                    };
                }
                else if (humAlarm)
                {
                    newStatus = AlarmStatus.Humidity;
                    newMessage = $"湿度超标 ({humidity:F1}% > {HumidityThreshold:F1}%)";
                    AlarmLevel = "一般";
                    triggeredAlarms = new List<(string, string, decimal, decimal, string)>
                    {
                        ("Humidity", "一般", humidity, HumidityThreshold, newMessage)
                    };
                }
                else
                {
                    AlarmLevel = "正常";
                }
            }

            // 报警防抖：只有状态改变或超过防抖时间才触发
            bool shouldAlarm = false;
            if (newStatus != _lastAlarmStatus)
            {
                // 状态改变，立即报警
                shouldAlarm = true;
                _lastAlarmStatus = newStatus;
                _lastAlarmTime = DateTime.Now;
            }
            else if (newStatus != AlarmStatus.Normal)
            {
                // 相同报警状态，检查是否超过防抖时间
                var timeSinceLastAlarm = (DateTime.Now - _lastAlarmTime).TotalSeconds;
                if (timeSinceLastAlarm >= AlarmDebounceSeconds)
                {
                    shouldAlarm = true;
                    _lastAlarmTime = DateTime.Now;
                }
            }
            else
            {
                // 恢复正常状态
                _lastAlarmStatus = AlarmStatus.Normal;
                _lastAlarmTime = DateTime.Now;
            }

            AlarmStatus = newStatus;
            AlarmMessage = newMessage;
            
            // 如果是正常状态，确保报警级别也是正常
            if (newStatus == AlarmStatus.Normal)
            {
                AlarmLevel = "正常";
            }

            if (shouldAlarm && newStatus != AlarmStatus.Normal && triggeredAlarms != null && triggeredAlarms.Count > 0)
            {
                // 保存所有触发的报警
                var deviceId = GetOrCreateDeviceId();
                foreach (var alarm in triggeredAlarms)
                {
                    SaveAlarmLog(alarm.Message, deviceId, alarm.AlarmType, alarm.Level, alarm.Value, alarm.Threshold);
                }
                
                // 声音报警
                if (EnableSoundAlarm)
                {
                    PlayAlarmSound();
                }
            }
        }

        private void PlayAlarmSound()
        {
            try
            {
                // 使用系统提示音
                System.Media.SystemSounds.Exclamation.Play();
            }
            catch (Exception ex)
            {
                _logger.Warning($"播放报警声音失败: {ex.Message}");
            }
        }

        private async void SaveAlarmLog(string message, string? deviceId = null, string? alarmType = null, string? level = null, decimal? value = null, decimal? threshold = null)
        {
            try
            {
                await _databaseService.SaveAlarmLogAsync(message, deviceId, alarmType, level, value, threshold);
            }
            catch (Exception ex)
            {
                _logger.Error($"保存报警日志失败: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// 连接状态改变事件处理（新版，支持三种状态）
        /// </summary>
        private void OnConnectionStatusChanged(object? sender, ConnectionStatus status)
        {
            App.Current.Dispatcher.Invoke(() =>
            {
                var oldStatus = ConnectionStatus;
                ConnectionStatus = status;
                IsConnected = (status == ConnectionStatus.Connected);
                
                UpdateConnectionStatusMessage(status);
                
                // 处理状态转换逻辑
                if (status == ConnectionStatus.Connecting)
                {
                    if (oldStatus == ConnectionStatus.Connected)
                    {
                        // 从已连接变为连接中（自动重连），停止数据保存定时器
                        // 清空数据显示"—"，因为连接已断开，数据不再有效
                        CurrentTemperature = -999;
                        CurrentHumidity = -999;
                        StopDataSaveTimer();
                    }
                    else if (oldStatus == ConnectionStatus.Disconnected)
                    {
                        // 从断开状态进入连接中状态（自动重连或手动连接）
                        // 清空旧数据，显示"—"
                        CurrentTemperature = -999;
                        CurrentHumidity = -999;
                        _isFirstDataReceived = 1;
                        _firstSaveCompleted = false;
                        _firstDataSaveTime = DateTime.MinValue;
                        _lastDataSaveTime = DateTime.MinValue;
                        StopDataSaveTimer();
                    }
                }
                else if (status == ConnectionStatus.Disconnected && oldStatus == ConnectionStatus.Connected)
                {
                    // 从已连接状态变为断开状态
                    // 清空数据显示"—"
                    CurrentTemperature = -999;
                    CurrentHumidity = -999;
                    StopDataSaveTimer();
                    
                    // 如果正在轮询，说明可能是从站断开，应该立即进入重连状态
                    // 不延迟，直接尝试进入 Connecting 状态，让自动重连机制立即启动
                    if (_isPolling)
                    {
                        // 正在轮询，说明是从站断开，等待轮询循环检测异常并进入重连状态
                        // 轮询循环会在检测到异常时自动进入 Connecting 状态（如果自动重连已启用）
                        // 这里不需要手动设置状态，因为状态是由 Modbus 服务管理的
                        _logger.Warning("从站断开，等待轮询循环检测异常并触发自动重连");
                    }
                    else
                    {
                        // 未在轮询，说明是手动断开，完全清空
                        ClearDataAndStopOperations();
                    }
                }
                else if (status == ConnectionStatus.Connected)
                {
                    // 连接成功，重置设备ID（连接参数可能已改变）
                    _currentDeviceId = null;
                    CurrentDeviceIdDisplay = null; // 清空显示，等待生成新ID
                    
                    if (oldStatus == ConnectionStatus.Connecting)
                    {
                        // 从连接中恢复为已连接（重连成功），重新启动数据保存定时器
                        // 重置首次数据接收标志，确保重新连接后能立即保存第一笔数据
                        // 数据已经在 Connecting 状态时清空了，这里只需要重置标志和启动定时器
                        CurrentTemperature = -999; // 确保数据是清空状态，等待新数据
                        CurrentHumidity = -999;
                        AlarmStatus = AlarmStatus.Normal;
                        AlarmMessage = "正常";
                        AlarmLevel = "正常";
                        _isFirstDataReceived = 1;
                        _firstSaveCompleted = false;
                        _firstDataSaveTime = DateTime.MinValue;
                        _lastDataSaveTime = DateTime.MinValue;
                        StartDataSaveTimer();
                        
                        // 初始化设备ID
                        var deviceId = GetOrCreateDeviceId();
                        _logger.Info($"重连成功，设备ID: {deviceId}，等待接收新数据");
                    }
                    else if (oldStatus == ConnectionStatus.Disconnected)
                    {
                        // 从断开状态直接连接（手动连接），清空旧数据，显示"—"
                        CurrentTemperature = -999;
                        CurrentHumidity = -999;
                        AlarmStatus = AlarmStatus.Normal;
                        AlarmMessage = "正常";
                        _isFirstDataReceived = 1;
                        _firstSaveCompleted = false;
                        _firstDataSaveTime = DateTime.MinValue;
                        _lastDataSaveTime = DateTime.MinValue;
                        StartDataSaveTimer();
                        
                        // 初始化设备ID
                        var deviceId = GetOrCreateDeviceId();
                        _logger.Info($"手动连接成功，设备ID: {deviceId}，等待接收新数据");
                    }
                }
                else if (status == ConnectionStatus.Connecting && oldStatus == ConnectionStatus.Disconnected)
                {
                    // 从断开状态进入连接中状态（自动重连或手动连接）
                    // 清空旧数据，显示"—"
                    CurrentTemperature = -999;
                    CurrentHumidity = -999;
                    _isFirstDataReceived = 1;
                    _firstSaveCompleted = false;
                    _firstDataSaveTime = DateTime.MinValue;
                    _lastDataSaveTime = DateTime.MinValue;
                    StopDataSaveTimer();
                }
                else if (status == ConnectionStatus.Disconnected)
                {
                    // 只有当不是从 Connecting 状态变为 Disconnected 时，才清空数据
                    // 如果是从 Connecting 变为 Disconnected（重连失败），保持清空状态但不清空数据
                    if (oldStatus != ConnectionStatus.Connecting)
                    {
                        // 手动断开或其他情况，清空数据
                        ClearDataAndStopOperations();
                    }
                    else
                    {
                        // 重连失败，只停止定时器，数据已经在 Connecting 时清空了
                        StopDataSaveTimer();
                    }
                }
            });
        }

        /// <summary>
        /// 连接状态改变事件处理（旧版，保持向后兼容）
        /// 注意：这个事件会与 ConnectionStatusChanged 同时触发，我们需要避免状态冲突
        /// </summary>
        private void OnConnectionChanged(object? sender, bool isConnected)
        {
            App.Current.Dispatcher.Invoke(() =>
            {
                // 不要在这里直接设置状态，因为 ConnectionStatusChanged 事件已经处理了状态
                // 只需要同步 IsConnected 属性
                IsConnected = isConnected;
                
                // 如果 ConnectionStatusChanged 没有触发（旧版服务），才更新状态
                // 但通常 ConnectionStatusChanged 会先触发，所以这里只做兼容处理
                // 不清空数据，因为 ConnectionStatusChanged 已经处理了
            });
        }

        /// <summary>
        /// 更新连接状态消息
        /// </summary>
        private void UpdateConnectionStatusMessage(ConnectionStatus status)
        {
            switch (status)
            {
                case ConnectionStatus.Connected:
                    if (CommunicationType == "TCP")
                    {
                        ConnectionStatusMessage = $"已连接 - {IpAddress}:{Port} (从站ID: {SlaveId})";
                    }
                    else if (CommunicationType == "RTU")
                    {
                        ConnectionStatusMessage = $"已连接 - {PortName} (波特率: {BaudRate}, 从站ID: {SlaveId})";
                    }
                    else
                    {
                        ConnectionStatusMessage = "已连接";
                    }
                    break;

                case ConnectionStatus.Connecting:
                    if (CommunicationType == "TCP")
                    {
                        ConnectionStatusMessage = $"连接中... {IpAddress}:{Port}";
                    }
                    else if (CommunicationType == "RTU")
                    {
                        ConnectionStatusMessage = $"连接中... {PortName}";
                    }
                    else
                    {
                        ConnectionStatusMessage = "连接中...";
                    }
                    break;

                case ConnectionStatus.Disconnected:
                    ConnectionStatusMessage = "未连接";
                    break;
            }
        }

        /// <summary>
        /// 清空数据并停止操作
        /// </summary>
        private void ClearDataAndStopOperations()
        {
            // 清空设备ID显示
            _currentDeviceId = null;
            CurrentDeviceIdDisplay = null;
            
            // 停止数据保存定时器
            StopDataSaveTimer();
            
            // 重置首次数据接收标志和保存标志
            _isFirstDataReceived = 1;
            _firstSaveCompleted = false;
            _firstDataSaveTime = DateTime.MinValue;
            
            // 断开连接时，清空数据区域（显示"—"）
            // 使用 -999 作为标记值，UI 层可以转换为"—"
            CurrentTemperature = -999;
            CurrentHumidity = -999;
            AlarmStatus = AlarmStatus.Normal;
            AlarmMessage = "正常";
            AlarmLevel = "正常";
            _lastAlarmStatus = AlarmStatus.Normal;
            _lastAlarmTime = DateTime.MinValue;
        }

        private void OnErrorOccurred(object? sender, string error)
        {
            _logger.Error(error);
            
            // 如果错误信息表明连接已断开，但不要直接设置为 Disconnected
            // 让轮询循环和自动重连机制来处理状态转换
            // 这样可以保持重连状态，而不是立即显示断开
            // 错误处理主要记录日志，状态由轮询和重连机制管理
        }

        /// <summary>
        /// 延迟清除查询状态消息
        /// </summary>
        private void ClearQueryStatusMessageAfterDelay(int delayMilliseconds)
        {
            // 清除之前的定时器
            if (_queryStatusMessageTimer != null)
            {
                _queryStatusMessageTimer.Dispose();
                _queryStatusMessageTimer = null;
            }

            // 创建新的定时器，在指定延迟后清除消息
            _queryStatusMessageTimer = new Timer(_ =>
            {
                Application.Current.Dispatcher.Invoke(() =>
                {
                    QueryStatusMessage = "";
                });
                _queryStatusMessageTimer?.Dispose();
                _queryStatusMessageTimer = null;
            }, null, delayMilliseconds, Timeout.Infinite);
        }

        private async void OnDataSaveTimer(object? state)
        {
            // 只有在连接状态下才保存数据
            if (ConnectionStatus != ConnectionStatus.Connected || !IsConnected)
            {
                _logger.Info($"未连接（状态: {ConnectionStatus}），跳过数据保存");
                return;
            }

            // 检查距离首次保存的时间，如果首次保存发生在最近5秒内，则跳过定时保存（避免重复）
            if (_firstDataSaveTime != DateTime.MinValue)
            {
                var timeSinceFirstSave = (DateTime.Now - _firstDataSaveTime).TotalSeconds;
                if (timeSinceFirstSave < 5) // 如果首次保存发生在最近5秒内，跳过定时保存（避免与首次保存重复）
                {
                    _logger.Info($"首次保存发生在 {timeSinceFirstSave:F1} 秒前，跳过定时保存（避免重复）");
                    return;
                }
            }

            // 检查距离上次保存的时间，避免短时间内重复保存
            var timeSinceLastSave = (DateTime.Now - _lastDataSaveTime).TotalSeconds;
            if (timeSinceLastSave < 55 && _lastDataSaveTime != DateTime.MinValue) // 至少间隔55秒
            {
                _logger.Info($"距离上次保存仅 {timeSinceLastSave:F1} 秒，跳过定时保存");
                return;
            }

            // 每分钟保存一次当前数据到数据库（只有在有有效数据时才保存）
            if (CurrentTemperature != 0 || CurrentHumidity != 0)
            {
                // 使用锁确保同时只有一个保存操作
                if (!await _saveLock.WaitAsync(100)) // 等待最多100ms获取锁
                {
                    _logger.Info("保存操作正在进行中，跳过本次定时保存");
                    return;
                }

                try
                {
                    var deviceId = GetOrCreateDeviceId();
                    var rawData = GenerateRawData(CurrentTemperature, CurrentHumidity);
                    var qualityFlag = EvaluateQualityFlag(CurrentTemperature, CurrentHumidity);
                    await _databaseService.SaveSensorDataAsync(CurrentTemperature, CurrentHumidity, deviceId, rawData, qualityFlag);
                    await _databaseService.UpdateDeviceLastSeenAsync(deviceId);
                    _lastDataSaveTime = DateTime.Now;
                    _logger.Info($"定时保存数据成功: 温度={CurrentTemperature:F2}℃, 湿度={CurrentHumidity:F2}%RH, 设备ID={deviceId}");
                }
                catch (Exception ex)
                {
                    _logger.Error($"定时保存数据失败: {ex.Message}", ex);
                }
                finally
                {
                    _saveLock.Release();
                }
            }
            else
            {
                _logger.Info("当前数据为0，跳过保存");
            }
        }

        #region 报警规则管理命令

        /// <summary>
        /// 打开报警规则预设管理窗口（整合版）
        /// </summary>
        [RelayCommand]
        private async Task OpenAlarmRuleManagementAsync()
        {
            try
            {
                var dialog = new Views.AlarmRulePresetManagementWindow(_databaseService, _logger);
                dialog.Owner = System.Windows.Application.Current.MainWindow;
                
                // 加载报警规则（在窗口内部会重新加载）
                await LoadAlarmRulesAsync();
                
                // 订阅预设加载事件，当预设加载成功时更新阈值上限
                dialog.PresetLoaded += async (s, e) =>
                {
                    // 重新加载规则，这会自动更新阈值上限
                    await LoadAlarmRulesAsync();
                    // 清除缓存，确保使用最新规则
                    if (_alarmRuleService != null)
                    {
                        _alarmRuleService.ClearCache();
                    }
                };
                
                if (dialog.ShowDialog() == true)
                {
                    // 对话框关闭后重新加载规则
                    await LoadAlarmRulesAsync();
                    // 清除缓存，确保使用最新规则
                    if (_alarmRuleService != null)
                    {
                        _alarmRuleService.ClearCache();
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.Error($"打开报警规则预设管理窗口失败: {ex.Message}", ex);
                System.Windows.MessageBox.Show($"打开报警规则预设管理窗口失败: {ex.Message}", "错误", 
                    System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// 生成原始数据字符串（从温度湿度反向计算原始寄存器值）
        /// </summary>
        private string? GenerateRawData(decimal temperature, decimal humidity)
        {
            try
            {
                // Modbus 寄存器值通常是 16 位整数，实际值 = 寄存器值 / 10
                // 反向计算：寄存器值 = 实际值 * 10
                int tempRaw = (int)(temperature * 10);
                int humRaw = (int)(humidity * 10);
                
                return $"T:{tempRaw},H:{humRaw}";
            }
            catch (Exception ex)
            {
                _logger.Warning($"生成原始数据失败: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// 评估数据质量标志
        /// </summary>
        private string EvaluateQualityFlag(decimal temperature, decimal humidity)
        {
            // 合理的温湿度范围
            const decimal minTemp = -50m;
            const decimal maxTemp = 100m;
            const decimal minHumidity = 0m;
            const decimal maxHumidity = 100m;
            
            // 边界值（用于警告）
            const decimal tempWarningLow = -10m;
            const decimal tempWarningHigh = 50m;
            const decimal humWarningLow = 10m;
            const decimal humWarningHigh = 90m;
            
            bool tempValid = temperature >= minTemp && temperature <= maxTemp;
            bool humValid = humidity >= minHumidity && humidity <= maxHumidity;
            
            if (!tempValid || !humValid)
            {
                return "Bad"; // 数据超出合理范围
            }
            
            // 检查是否在警告范围内
            bool tempWarning = temperature < tempWarningLow || temperature > tempWarningHigh;
            bool humWarning = humidity < humWarningLow || humidity > humWarningHigh;
            
            if (tempWarning || humWarning)
            {
                return "Warning"; // 数据接近边界
            }
            
            return "Good"; // 数据正常
        }

        [RelayCommand]
        private async Task OpenDeviceManagementAsync()
        {
            try
            {
                var dialog = new Views.DeviceManagementWindow(_databaseService, _logger);
                dialog.Owner = System.Windows.Application.Current.MainWindow;
                dialog.ShowDialog();
                // 设备管理后刷新设备列表
                await LoadAvailableDevicesAsync();
            }
            catch (Exception ex)
            {
                _logger.Error($"打开设备管理窗口失败: {ex.Message}", ex);
                System.Windows.MessageBox.Show($"打开设备管理窗口失败: {ex.Message}", "错误", 
                    System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// 打开数据可视化窗口
        /// </summary>
        [RelayCommand]
        private void OpenDataVisualization()
        {
            try
            {
                var dialog = new Views.DataVisualizationWindow(_databaseService, _logger);
                dialog.Owner = System.Windows.Application.Current.MainWindow;
                dialog.Show();
            }
            catch (Exception ex)
            {
                _logger.Error($"打开数据可视化窗口失败: {ex.Message}", ex);
                System.Windows.MessageBox.Show($"打开数据可视化窗口失败: {ex.Message}", "错误", 
                    System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// 打开报表管理窗口
        /// </summary>
        [RelayCommand]
        private void OpenReportManagement()
        {
            try
            {
                var dialog = new Views.ReportManagementWindow(_databaseService, _logger);
                dialog.Owner = System.Windows.Application.Current.MainWindow;
                dialog.ShowDialog();
            }
            catch (Exception ex)
            {
                _logger.Error($"打开报表管理窗口失败: {ex.Message}", ex);
                System.Windows.MessageBox.Show($"打开报表管理窗口失败: {ex.Message}", "错误", 
                    System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// 打开趋势分析窗口
        /// </summary>
        [RelayCommand]
        private void OpenTrendAnalysis()
        {
            try
            {
                var viewModel = new TrendAnalysisViewModel(_databaseService);
                var dialog = new Views.TrendAnalysisWindow
                {
                    Owner = System.Windows.Application.Current.MainWindow,
                    DataContext = viewModel
                };
                dialog.Show();
                _logger.Info("打开趋势分析窗口");
            }
            catch (Exception ex)
            {
                _logger.Error($"打开趋势分析窗口失败: {ex.Message}", ex);
                System.Windows.MessageBox.Show($"打开趋势分析窗口失败: {ex.Message}", "错误", 
                    System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// 打开报警统计窗口
        /// </summary>
        [RelayCommand]
        private void OpenAlarmStatistics()
        {
            try
            {
                var viewModel = new AlarmStatisticsViewModel(_databaseService);
                var dialog = new Views.AlarmStatisticsWindow
                {
                    Owner = System.Windows.Application.Current.MainWindow,
                    DataContext = viewModel
                };
                dialog.Show();
                _logger.Info("打开报警统计窗口");
            }
            catch (Exception ex)
            {
                _logger.Error($"打开报警统计窗口失败: {ex.Message}", ex);
                System.Windows.MessageBox.Show($"打开报警统计窗口失败: {ex.Message}", "错误", 
                    System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// 快捷操作：一键静音所有报警
        /// </summary>
        [RelayCommand]
        private void MuteAllAlarms()
        {
            try
            {
                EnableSoundAlarm = false;
                _logger.Info("一键静音：声音报警已关闭");
                System.Windows.MessageBox.Show("声音报警已关闭", "静音成功", 
                    System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                _logger.Error($"静音操作失败: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// 快捷操作：快速生成今日报表
        /// </summary>
        [RelayCommand]
        private async Task QuickReportAsync()
        {
            try
            {
                _logger.Info("快速报表：开始生成今日报表");
                
                var reportService = new Services.ReportService(_databaseService, _logger);
                var reportData = await reportService.GenerateDailyReportDataAsync(DateTime.Today, null);
                
                var saveFileDialog = new Microsoft.Win32.SaveFileDialog
                {
                    Filter = "Excel文件 (*.xlsx)|*.xlsx",
                    FileName = $"日报表_{DateTime.Today:yyyyMMdd}.xlsx",
                    DefaultExt = ".xlsx"
                };

                if (saveFileDialog.ShowDialog() == true)
                {
                    await reportService.ExportToExcelAsync(reportData, saveFileDialog.FileName);
                    _logger.Info($"快速报表成功: {saveFileDialog.FileName}");
                    System.Windows.MessageBox.Show($"报表已生成！\n\n数据记录: {reportData.TotalRecords} 条\n报警记录: {reportData.AlarmCount} 条\n\n保存位置: {saveFileDialog.FileName}",
                        "成功", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                _logger.Error($"快速报表失败: {ex.Message}", ex);
                System.Windows.MessageBox.Show($"生成报表失败：{ex.Message}", "错误", 
                    System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// 快捷操作：快速导出当前数据
        /// </summary>
        [RelayCommand]
        private async Task QuickExportAsync()
        {
            try
            {
                if (HistoryData.Count == 0)
                {
                    System.Windows.MessageBox.Show("没有数据可导出，请先查询历史数据", "提示", 
                        System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
                    return;
                }

                await ExportToCsvAsync();
            }
            catch (Exception ex)
            {
                _logger.Error($"快速导出失败: {ex.Message}", ex);
            }
        }
        /// 加载可用设备列表（用于下拉框筛选）
        /// </summary>
        private async Task LoadAvailableDevicesAsync()
        {
            try
            {
                _isInitializingDeviceList = true; // 标记正在初始化，避免触发自动查询
                
                var devices = await _databaseService.GetAllDevicesAsync();
                
                App.Current.Dispatcher.Invoke(() =>
                {
                    var currentSelection = SelectedDeviceDisplayText;
                    AvailableDevices.Clear();
                    AvailableDevices.Add("全部设备"); // 第一个选项："全部设备"
                    
                    foreach (var device in devices.OrderBy(d => d.DeviceId))
                    {
                        if (string.IsNullOrWhiteSpace(device.DeviceId))
                            continue; // 跳过设备ID为空的设备
                            
                        var displayText = string.IsNullOrWhiteSpace(device.Name) 
                            ? device.DeviceId 
                            : $"{device.DeviceId} ({device.Name})";
                        AvailableDevices.Add(displayText);
                    }
                    
                    // 恢复之前的选择（仅在初始化时设置，不触发查询）
                    if (!string.IsNullOrEmpty(currentSelection) && AvailableDevices.Contains(currentSelection))
                    {
                        SelectedDeviceDisplayText = currentSelection;
                    }
                    else
                    {
                        SelectedDeviceDisplayText = "全部设备";
                    }
                });
            }
            catch (Exception ex)
            {
                _logger.Error($"加载设备列表失败: {ex.Message}", ex);
            }
            finally
            {
                _isInitializingDeviceList = false; // 初始化完成
            }
        }

        /// <summary>
        /// 当设备选择显示文本改变时，提取设备ID并重新查询
        /// </summary>
        partial void OnSelectedDeviceDisplayTextChanged(string value)
        {
            try
            {
                if (string.IsNullOrEmpty(value) || value == "全部设备")
                {
                    SelectedDeviceId = null;
                }
                else
                {
                    // 从显示文本中提取设备ID（格式：DeviceId 或 DeviceId (Name)）
                    var index = value.IndexOf("(");
                    var deviceId = index > 0 
                        ? value.Substring(0, index).Trim() 
                        : value.Trim();
                    SelectedDeviceId = deviceId;
                }
                
                // 如果正在初始化设备列表，不触发自动查询
                if (_isInitializingDeviceList)
                    return;
                
                // 重置分页并重新查询（如果已有查询结果）
                if (HistoryData.Count > 0 || AlarmHistory.Count > 0)
                {
                    CurrentPageIndex = 0;
                    AlarmCurrentPageIndex = 0;
                    // 使用 Task.Run 避免阻塞 UI 线程
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await LoadHistoryDataPageAsync();
                            await LoadAlarmHistoryPageAsync();
                        }
                        catch (Exception ex)
                        {
                            _logger.Error($"设备筛选后重新查询失败: {ex.Message}", ex);
                        }
                    });
                }
            }
            catch (Exception ex)
            {
                _logger.Error($"处理设备选择变更失败: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// 加载报警规则列表
        /// </summary>
        private async Task LoadAlarmRulesAsync()
        {
            if (_alarmRuleService == null)
            {
                _alarmRuleService = _databaseService.GetAlarmRuleService();
                if (_alarmRuleService == null)
                {
                    _logger.Warning("无法获取报警规则服务");
                    return;
                }
            }

            try
            {
                IsLoadingAlarmRules = true;
                var rules = await _alarmRuleService.GetAllRulesAsync();
                
                App.Current.Dispatcher.Invoke(() =>
                {
                    AlarmRules.Clear();
                    foreach (var rule in rules)
                    {
                        AlarmRules.Add(rule);
                    }
                    
                    // 从规则中提取温度/湿度上限值，更新阈值上限显示
                    UpdateThresholdsFromRules(rules);
                });
            }
            catch (Exception ex)
            {
                _logger.Error($"加载报警规则失败: {ex.Message}", ex);
            }
            finally
            {
                IsLoadingAlarmRules = false;
            }
        }

        /// <summary>
        /// 从报警规则中提取并更新阈值上限
        /// 查找 Parameter="Temperature" 且 Operator=">" 的规则，取最大阈值作为温度上限
        /// 查找 Parameter="Humidity" 且 Operator=">" 的规则，取最大阈值作为湿度上限
        /// </summary>
        private void UpdateThresholdsFromRules(List<AlarmRule> rules)
        {
            try
            {
                // 查找温度上限：Parameter="Temperature" 且 Operator 为 ">" 或 ">=" 的规则
                var temperatureRules = rules
                    .Where(r => r.Enabled 
                        && r.Parameter.Equals("Temperature", StringComparison.OrdinalIgnoreCase)
                        && (r.Operator == ">" || r.Operator == ">="))
                    .ToList();
                
                if (temperatureRules.Count > 0)
                {
                    // 取最大阈值作为温度上限
                    var maxTempThreshold = temperatureRules.Max(r => r.ThresholdValue);
                    if (TemperatureThreshold != maxTempThreshold)
                    {
                        TemperatureThreshold = maxTempThreshold;
                        _logger.Info($"从报警规则更新温度上限: {maxTempThreshold}℃");
                    }
                }

                // 查找湿度上限：Parameter="Humidity" 且 Operator 为 ">" 或 ">=" 的规则
                var humidityRules = rules
                    .Where(r => r.Enabled 
                        && r.Parameter.Equals("Humidity", StringComparison.OrdinalIgnoreCase)
                        && (r.Operator == ">" || r.Operator == ">="))
                    .ToList();
                
                if (humidityRules.Count > 0)
                {
                    // 取最大阈值作为湿度上限
                    var maxHumThreshold = humidityRules.Max(r => r.ThresholdValue);
                    if (HumidityThreshold != maxHumThreshold)
                    {
                        HumidityThreshold = maxHumThreshold;
                        _logger.Info($"从报警规则更新湿度上限: {maxHumThreshold}%");
                    }
                }

                // 保存更新后的阈值到配置文件
                if (_settings != null)
                {
                    _settings.Thresholds.TemperatureThreshold = TemperatureThreshold;
                    _settings.Thresholds.HumidityThreshold = HumidityThreshold;
                    // 异步保存，不阻塞
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await _settingsManager.SaveSettingsAsync(_settings);
                        }
                        catch (Exception ex)
                        {
                            _logger.Warning($"保存阈值设置失败: {ex.Message}");
                        }
                    });
                }
            }
            catch (Exception ex)
            {
                _logger.Warning($"从报警规则更新阈值上限失败: {ex.Message}");
            }
        }

        #endregion
    }

    /// <summary>
    /// 报警状态枚举
    /// </summary>
    public enum AlarmStatus
    {
        Normal,
        Temperature,
        Humidity,
        Both
    }
}

