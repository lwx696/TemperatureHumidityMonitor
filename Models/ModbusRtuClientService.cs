using System;
using System.IO;
using System.IO.Ports;
using System.Threading;
using System.Threading.Tasks;
using Modbus.Device;
using TemperatureHumidityMonitor.Services;

namespace TemperatureHumidityMonitor.Models
{
    /// <summary>
    /// Modbus RTU 串口通信服务实现
    /// </summary>
    public class ModbusRtuClientService : IModbusCommunicationService
    {
        private readonly ILoggerService _logger;
        private SerialPort? _serialPort;
        // NModbus4 串口主站
        private IModbusSerialMaster? _modbusMaster;
        private CancellationTokenSource? _pollingCts;
        private Task? _pollingTask;
        private readonly SemaphoreSlim _connectionLock = new(1, 1);
        private string _portName = string.Empty;
        private int _baudRate;
        private int _dataBits;
        private StopBits _stopBits;
        private Parity _parity;
        private byte _slaveId;
        private bool _isDisposed;

        public event EventHandler<(decimal temperature, decimal humidity)>? DataReceived;
        public event EventHandler<bool>? ConnectionChanged;
        public event EventHandler<ConnectionStatus>? ConnectionStatusChanged;
        public event EventHandler<string>? ErrorOccurred;

        public bool IsConnected { get; private set; }

        private ConnectionStatus _status = ConnectionStatus.Disconnected;
        public ConnectionStatus Status
        {
            get => _status;
            private set
            {
                if (_status != value)
                {
                    var oldStatus = _status;
                    _status = value;
                    IsConnected = (value == ConnectionStatus.Connected);
                    
                    // 先触发 ConnectionStatusChanged 事件（新版，优先）
                    ConnectionStatusChanged?.Invoke(this, value);
                    
                    // ConnectionChanged 事件（旧版，保持兼容）
                    // 只在明确的 Connected 或 Disconnected 状态时触发，避免 Connecting 状态被误判
                    if (value == ConnectionStatus.Connected || value == ConnectionStatus.Disconnected)
                    {
                        ConnectionChanged?.Invoke(this, IsConnected);
                    }
                    // 如果是 Connecting 状态，不触发 ConnectionChanged，避免旧版事件覆盖状态
                }
            }
        }

        private Task? _autoReconnectTask;
        private CancellationTokenSource? _autoReconnectCts;
        private bool _enableAutoReconnect;
        
        // 重连策略相关字段
        private int _reconnectAttemptCount = 0;
        private ReconnectStrategySettings? _reconnectStrategy;
        private HeartbeatSettings? _heartbeatSettings;
        private Task? _heartbeatTask;
        private CancellationTokenSource? _heartbeatCts;
        private int _consecutiveHeartbeatFailures = 0;
        private DateTime _lastSuccessfulHeartbeat = DateTime.MinValue;

        public ModbusRtuClientService(ILoggerService logger)
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }
        
        /// <summary>
        /// 设置重连策略配置
        /// </summary>
        public void SetReconnectStrategy(ReconnectStrategySettings? strategy)
        {
            _reconnectStrategy = strategy ?? new ReconnectStrategySettings();
        }
        
        /// <summary>
        /// 设置心跳检测配置
        /// </summary>
        public void SetHeartbeatSettings(HeartbeatSettings? settings)
        {
            _heartbeatSettings = settings ?? new HeartbeatSettings();
        }

        public Task<bool> ConnectTcpAsync(string ipAddress, int port, byte slaveId, CancellationToken cancellationToken = default)
        {
            // RTU 服务不支持 TCP 连接
            throw new NotSupportedException("ModbusRtuClientService 不支持 TCP 连接，请使用 ModbusTcpClientService");
        }

        public async Task<bool> ConnectRtuAsync(string portName, int baudRate, int dataBits, StopBits stopBits, Parity parity, byte slaveId, CancellationToken cancellationToken = default)
        {
            await _connectionLock.WaitAsync(cancellationToken);
            try
            {
                if (_isDisposed)
                    return false;

                await DisconnectAsync();

                _portName = portName;
                _baudRate = baudRate;
                _dataBits = dataBits;
                _stopBits = stopBits;
                _parity = parity;
                _slaveId = slaveId;

                int retryCount = 0;
                const int maxRetries = 3;

                while (retryCount < maxRetries)
                {
                    try
                    {
                        _serialPort = new SerialPort(portName, baudRate, parity, dataBits, stopBits)
                        {
                            ReadTimeout = 2000,
                            WriteTimeout = 2000
                        };

                        // 打开串口
                        await Task.Run(() => _serialPort.Open(), cancellationToken);

                        if (_serialPort == null)
                        {
                            throw new InvalidOperationException("串口未初始化");
                        }

                        // 使用 NModbus4 的 ModbusSerialMaster 创建 RTU 主站（不再需要适配器）
                        _modbusMaster = ModbusSerialMaster.CreateRtu(_serialPort);

                        Status = ConnectionStatus.Connected;
                        _reconnectAttemptCount = 0; // 重置重连计数
                        _consecutiveHeartbeatFailures = 0; // 重置心跳失败计数
                        _lastSuccessfulHeartbeat = DateTime.Now;
                        _logger.Info($"成功连接到 Modbus RTU 设备 {portName} (波特率: {baudRate})");
                        return true;
                    }
                    catch (Exception ex)
                    {
                        retryCount++;
                        _logger.Warning($"连接失败 (尝试 {retryCount}/{maxRetries}): {ex.Message}");

                        _serialPort?.Close();
                        _serialPort?.Dispose();
                        _serialPort = null;
                        _modbusMaster = null;

                        if (retryCount >= maxRetries)
                        {
                            Status = ConnectionStatus.Disconnected;
                            var errorMsg = $"连接失败，已重试 {maxRetries} 次: {ex.Message}";
                            _logger.Error(errorMsg);
                            ErrorOccurred?.Invoke(this, errorMsg);
                            return false;
                        }

                        await Task.Delay(1000, cancellationToken);
                    }
                }

                return false;
            }
            finally
            {
                _connectionLock.Release();
            }
        }

        public async Task DisconnectAsync()
        {
            // 停止自动重连
            _enableAutoReconnect = false;
            StopAutoReconnect();
            StopHeartbeat();
            
            await StopPollingAsync();

            if (_serialPort != null)
            {
                try
                {
                    if (_serialPort.IsOpen)
                    {
                        _serialPort.Close();
                    }
                    _serialPort.Dispose();
                }
                catch (Exception ex)
                {
                    _logger.Warning($"断开连接时出错: {ex.Message}");
                }
                finally
                {
                    _serialPort = null;
                    _modbusMaster = null;
                    Status = ConnectionStatus.Disconnected;
                }
            }
        }

        public async Task StartPollingAsync(ushort temperatureRegister, ushort humidityRegister, int intervalSeconds, int timeoutSeconds, CancellationToken cancellationToken = default)
        {
            await StopPollingAsync();

            if (Status != ConnectionStatus.Connected || _modbusMaster == null)
            {
                throw new InvalidOperationException("Modbus 设备未连接");
            }

            // 启动心跳检测
            StartHeartbeat(temperatureRegister);

            _pollingCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _pollingTask = Task.Run(async () =>
            {
                await PollingLoopAsync(temperatureRegister, humidityRegister, intervalSeconds, timeoutSeconds, _pollingCts.Token);
            }, _pollingCts.Token);

            _logger.Info($"开始轮询，间隔: {intervalSeconds} 秒");
        }

        public async Task StopPollingAsync()
        {
            if (_pollingCts != null)
            {
                _pollingCts.Cancel();
                _pollingCts.Dispose();
                _pollingCts = null;
            }

            if (_pollingTask != null)
            {
                try
                {
                    await _pollingTask;
                }
                catch (OperationCanceledException)
                {
                    // 正常取消，忽略
                }
                catch (Exception ex)
                {
                    _logger.Warning($"停止轮询时出错: {ex.Message}");
                }
                finally
                {
                    _pollingTask = null;
                }
            }

            _logger.Info("停止轮询");
        }

        private async Task PollingLoopAsync(ushort temperatureRegister, ushort humidityRegister, int intervalSeconds, int timeoutSeconds, CancellationToken cancellationToken)
        {
            // 启用自动重连（轮询循环运行期间始终启用）
            _enableAutoReconnect = true;
            _logger.Info("轮询循环启动，自动重连已启用");
            StartAutoReconnect(temperatureRegister, humidityRegister, intervalSeconds, timeoutSeconds);

            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    // 检查连接状态 - 通过实际读取来验证通信有效性
                    bool isCommunicationValid = await ValidateConnectionAsync(temperatureRegister);

                    if (!isCommunicationValid || _modbusMaster == null || _serialPort == null || !_serialPort.IsOpen)
                    {
                        // 通信无效，检查是否应该启用自动重连
                        // 如果轮询循环还在运行（即轮询循环没有退出），应该启用自动重连
                        if (!_enableAutoReconnect)
                        {
                            // 自动重连被禁用，但轮询循环还在运行，说明可能是意外断开
                            // 重新启用自动重连并启动自动重连任务
                            _enableAutoReconnect = true;
                            StartAutoReconnect(temperatureRegister, humidityRegister, intervalSeconds, timeoutSeconds);
                            _logger.Warning("轮询循环检测到异常但自动重连已禁用，重新启用自动重连机制");
                        }
                        
                        // 如果自动重连已启用，直接进入连接中状态
                        if (_enableAutoReconnect)
                        {
                            // 自动重连已启用，强制进入连接中状态，保持重连状态
                            Status = ConnectionStatus.Connecting;
                            _logger.Warning($"检测到通信异常（当前状态已设为连接中），进入自动重连状态（自动重连已启用: {_enableAutoReconnect}）");
                        }
                        else
                        {
                            // 自动重连未启用（手动断开），设置为断开状态
                            Status = ConnectionStatus.Disconnected;
                            _logger.Warning($"检测到通信异常，连接已断开（自动重连已禁用: {_enableAutoReconnect}）");
                        }
                        await Task.Delay(intervalSeconds * 1000, cancellationToken);
                        continue;
                    }

                    // 通信有效，确保状态为已连接
                    if (Status != ConnectionStatus.Connected)
                    {
                        Status = ConnectionStatus.Connected;
                        _logger.Info("通信验证成功，连接已恢复");
                    }

                    try
                    {
                        // 读取温度寄存器
                        ushort[] tempRegisters = _modbusMaster.ReadHoldingRegisters(_slaveId, temperatureRegister, 1);
                        
                        // 读取湿度寄存器
                        ushort[] humRegisters = _modbusMaster.ReadHoldingRegisters(_slaveId, humidityRegister, 1);

                        // 仅当成功读取时才更新数据
                        if (tempRegisters != null && tempRegisters.Length > 0 && 
                            humRegisters != null && humRegisters.Length > 0)
                        {
                            // Modbus 寄存器值通常是 16 位整数，需要转换为实际值
                            // 假设寄存器值 = 实际值 * 10（例如：250 表示 25.0℃）
                            decimal temperature = tempRegisters[0] / 10.0m;
                            decimal humidity = humRegisters[0] / 10.0m;

                            DataReceived?.Invoke(this, (temperature, humidity));
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.Error($"读取 Modbus 寄存器时出错: {ex.Message}");
                        // 读取失败，如果自动重连已启用，进入连接中状态
                        if (_enableAutoReconnect)
                        {
                            Status = ConnectionStatus.Connecting;
                            _logger.Warning($"读取失败，进入自动重连状态（自动重连已启用: {_enableAutoReconnect}）");
                        }
                        else
                        {
                            Status = ConnectionStatus.Disconnected;
                        }
                        throw;
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.Error($"轮询过程中出错: {ex.Message}");
                    ErrorOccurred?.Invoke(this, $"读取失败: {ex.Message}");
                    // 异常时，如果自动重连已启用，进入连接中状态
                    if (_enableAutoReconnect)
                    {
                        Status = ConnectionStatus.Connecting;
                        _logger.Warning($"轮询异常，进入自动重连状态（自动重连已启用: {_enableAutoReconnect}）");
                    }
                    else
                    {
                        Status = ConnectionStatus.Disconnected;
                        _logger.Warning($"轮询异常，连接已断开（自动重连已禁用: {_enableAutoReconnect}）");
                    }
                }

                await Task.Delay(intervalSeconds * 1000, cancellationToken);
            }

            // 停止自动重连
            _enableAutoReconnect = false;
            StopAutoReconnect();
        }

        /// <summary>
        /// 验证连接有效性（通过实际读取来检测）
        /// </summary>
        private async Task<bool> ValidateConnectionAsync(ushort testRegister)
        {
            try
            {
                // 检查串口状态
                // 检查串口状态
                if (_serialPort == null)
                    return false;
                
                try
                {
                    if (!_serialPort.IsOpen)
                        return false;
                }
                catch
                {
                    return false;
                }

                // 检查 Modbus Master
                if (_modbusMaster == null)
                    return false;

                // 尝试读取一个寄存器来验证通信有效性（使用超时）
                var readTask = Task.Run(() =>
                {
                    try
                    {
                        _modbusMaster.ReadHoldingRegisters(_slaveId, testRegister, 1);
                        return true;
                    }
                    catch
                    {
                        return false;
                    }
                });

                var timeoutTask = Task.Delay(2000); // 2秒超时
                var completedTask = await Task.WhenAny(readTask, timeoutTask);

                if (completedTask == timeoutTask)
                {
                    _logger.Warning("连接验证超时");
                    return false;
                }

                return await readTask;
            }
            catch (Exception ex)
            {
                _logger.Warning($"连接验证失败: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// 启动自动重连机制
        /// </summary>
        private void StartAutoReconnect(ushort temperatureRegister, ushort humidityRegister, int intervalSeconds, int timeoutSeconds)
        {
            // 先停止之前的自动重连任务，但不重置标志（标志应该由调用者控制）
            bool wasEnabled = _enableAutoReconnect;
            StopAutoReconnect();
            // 如果之前是启用的，恢复标志
            _enableAutoReconnect = wasEnabled;

            _autoReconnectCts = new CancellationTokenSource();
            _autoReconnectTask = Task.Run(async () =>
            {
                while (_enableAutoReconnect && !_autoReconnectCts.Token.IsCancellationRequested)
                {
                    try
                    {
                        // 在断开或连接中状态时尝试重连（连接中状态表示需要重连）
                        if (Status == ConnectionStatus.Disconnected || Status == ConnectionStatus.Connecting)
                        {
                            // 如果当前是 Disconnected，设置为 Connecting
                            if (Status == ConnectionStatus.Disconnected)
                            {
                                Status = ConnectionStatus.Connecting;
                                _logger.Info("开始自动重连...");
                            }
                            else
                            {
                                _logger.Info("继续自动重连...");
                            }

                            var success = await ConnectRtuAsync(_portName, _baudRate, _dataBits, _stopBits, _parity, _slaveId, _autoReconnectCts.Token);
                            
                            if (success)
                            {
                                Status = ConnectionStatus.Connected;
                                _reconnectAttemptCount = 0; // 重置重连计数
                                _consecutiveHeartbeatFailures = 0; // 重置心跳失败计数
                                _lastSuccessfulHeartbeat = DateTime.Now;
                                _logger.Info("自动重连成功");
                                
                                // 启动心跳检测
                                StartHeartbeat(temperatureRegister);
                                
                                // 重连成功后重新开始轮询（如果之前有轮询）
                                if (_pollingTask == null || _pollingTask.IsCompleted)
                                {
                                    _ = Task.Run(async () =>
                                    {
                                        try
                                        {
                                            await StartPollingAsync(temperatureRegister, humidityRegister, intervalSeconds, timeoutSeconds, _autoReconnectCts.Token);
                                        }
                                        catch (Exception ex)
                                        {
                                            _logger.Error($"重连后启动轮询失败: {ex.Message}", ex);
                                        }
                                    });
                                }
                            }
                            else
                            {
                                // 重连失败，增加重连计数
                                _reconnectAttemptCount++;
                                Status = ConnectionStatus.Disconnected;
                                _logger.Warning($"自动重连失败（第 {_reconnectAttemptCount} 次），稍后重试");
                            }
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        _logger.Error($"自动重连过程中出错: {ex.Message}", ex);
                        _reconnectAttemptCount++;
                        Status = ConnectionStatus.Disconnected;
                    }

                    // 计算重连延迟（指数退避）
                    int delayMs = CalculateReconnectDelay();
                    await Task.Delay(delayMs, _autoReconnectCts.Token);
                }
            }, _autoReconnectCts.Token);
        }

        /// <summary>
        /// 计算重连延迟（指数退避）
        /// </summary>
        private int CalculateReconnectDelay()
        {
            var strategy = _reconnectStrategy ?? new ReconnectStrategySettings();
            
            if (!strategy.EnableExponentialBackoff)
            {
                return strategy.InitialIntervalSeconds * 1000;
            }
            
            // 指数退避：delay = initial * (multiplier ^ attemptCount)，但不超过最大值
            double delaySeconds = strategy.InitialIntervalSeconds * Math.Pow(strategy.BackoffMultiplier, _reconnectAttemptCount);
            delaySeconds = Math.Min(delaySeconds, strategy.MaxIntervalSeconds);
            
            return (int)(delaySeconds * 1000);
        }
        
        /// <summary>
        /// 启动心跳检测
        /// </summary>
        private void StartHeartbeat(ushort temperatureRegister)
        {
            var settings = _heartbeatSettings ?? new HeartbeatSettings();
            if (!settings.Enabled)
                return;
            
            StopHeartbeat();
            
            _heartbeatCts = new CancellationTokenSource();
            _heartbeatTask = Task.Run(async () =>
            {
                while (!_heartbeatCts.Token.IsCancellationRequested && Status == ConnectionStatus.Connected)
                {
                    try
                    {
                        await Task.Delay(settings.IntervalSeconds * 1000, _heartbeatCts.Token);
                        
                        if (Status != ConnectionStatus.Connected)
                            break;
                        
                        // 执行心跳检测（读取寄存器验证连接）
                        bool heartbeatSuccess = await ValidateConnectionAsync(temperatureRegister);
                        
                        if (heartbeatSuccess)
                        {
                            _consecutiveHeartbeatFailures = 0;
                            _lastSuccessfulHeartbeat = DateTime.Now;
                            _logger.Info("心跳检测成功");
                        }
                        else
                        {
                            _consecutiveHeartbeatFailures++;
                            _logger.Warning($"心跳检测失败（连续失败 {_consecutiveHeartbeatFailures} 次）");
                            
                            // 如果连续失败次数超过阈值，触发重连
                            if (_consecutiveHeartbeatFailures >= settings.MaxConsecutiveFailures)
                            {
                                _logger.Error($"心跳检测连续失败 {_consecutiveHeartbeatFailures} 次，触发重连");
                                Status = ConnectionStatus.Connecting;
                            }
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        _logger.Error($"心跳检测过程中出错: {ex.Message}", ex);
                        _consecutiveHeartbeatFailures++;
                    }
                }
            }, _heartbeatCts.Token);
        }
        
        /// <summary>
        /// 停止心跳检测
        /// </summary>
        private void StopHeartbeat()
        {
            _heartbeatCts?.Cancel();
            
            if (_heartbeatTask != null)
            {
                try
                {
                    _heartbeatTask.Wait(TimeSpan.FromSeconds(2));
                }
                catch (Exception ex)
                {
                    _logger.Warning($"停止心跳检测时出错: {ex.Message}");
                }
                finally
                {
                    _heartbeatTask = null;
                }
            }
            
            _heartbeatCts?.Dispose();
            _heartbeatCts = null;
        }

        /// <summary>
        /// 停止自动重连机制
        /// </summary>
        private void StopAutoReconnect()
        {
            _enableAutoReconnect = false;
            StopHeartbeat();
            _autoReconnectCts?.Cancel();
            
            if (_autoReconnectTask != null)
            {
                try
                {
                    _autoReconnectTask.Wait(TimeSpan.FromSeconds(2));
                }
                catch (Exception ex)
                {
                    _logger.Warning($"停止自动重连时出错: {ex.Message}");
                }
                finally
                {
                    _autoReconnectTask = null;
                }
            }

            _autoReconnectCts?.Dispose();
            _autoReconnectCts = null;
        }

        public void Dispose()
        {
            if (_isDisposed)
                return;

            _isDisposed = true;
            
            try
            {
                _enableAutoReconnect = false;
                StopAutoReconnect();
                StopHeartbeat();
                
                // 停止轮询
                try
                {
                    StopPollingAsync().Wait(TimeSpan.FromSeconds(2));
                }
                catch (Exception ex)
                {
                    _logger.Warning($"停止轮询时出错: {ex.Message}");
                }
                
                // 断开连接
                try
                {
                    DisconnectAsync().Wait(TimeSpan.FromSeconds(2));
                }
                catch (Exception ex)
                {
                    _logger.Warning($"断开连接时出错: {ex.Message}");
                }
                
                // 释放串口
                try
                {
                    if (_serialPort != null)
                    {
                        if (_serialPort.IsOpen)
                        {
                            _serialPort.Close();
                        }
                        _serialPort.Dispose();
                        _serialPort = null;
                    }
                }
                catch (Exception ex)
                {
                    _logger.Warning($"释放串口时出错: {ex.Message}");
                }
                
                // 释放 Modbus Master
                try
                {
                    if (_modbusMaster is IDisposable disposable)
                    {
                        disposable.Dispose();
                    }
                    _modbusMaster = null;
                }
                catch (Exception ex)
                {
                    _logger.Warning($"释放 Modbus Master 时出错: {ex.Message}");
                }
            }
            finally
            {
                // 确保释放锁和取消令牌
                _connectionLock?.Dispose();
                _pollingCts?.Dispose();
            }
        }
    }
}

