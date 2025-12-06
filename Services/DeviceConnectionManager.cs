using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TemperatureHumidityMonitor.Models;

namespace TemperatureHumidityMonitor.Services
{
    /// <summary>
    /// 多设备连接管理器
    /// 支持同时管理多个设备连接
    /// </summary>
    public class DeviceConnectionManager : IDisposable
    {
        private readonly ConcurrentDictionary<string, DeviceConnection> _activeConnections = new();
        private readonly Func<string, IModbusCommunicationService> _serviceFactory;
        private readonly IDatabaseService _databaseService;
        private readonly ILoggerService _logger;
        private bool _isDisposed;
        private Timer? _statusMonitorTimer;

        /// <summary>
        /// 设备连接状态
        /// </summary>
        public class DeviceConnection
        {
            public string DeviceId { get; set; } = string.Empty;
            public Device Device { get; set; } = null!;
            public IModbusCommunicationService Service { get; set; } = null!;
            public bool IsConnected { get; set; }
            public bool IsPolling { get; set; }
            public DateTime LastCommunicationTime { get; set; }
            public string Status { get; set; } = "离线";
            public int FailureCount { get; set; }
            public decimal? LastTemperature { get; set; }
            public decimal? LastHumidity { get; set; }
        }

        /// <summary>
        /// 设备数据接收事件
        /// </summary>
        public event EventHandler<DeviceDataEventArgs>? DeviceDataReceived;

        public class DeviceDataEventArgs : EventArgs
        {
            public string DeviceId { get; set; } = string.Empty;
            public string DeviceName { get; set; } = string.Empty;
            public decimal Temperature { get; set; }
            public decimal Humidity { get; set; }
            public DateTime Timestamp { get; set; }
        }

        public DeviceConnectionManager(
            Func<string, IModbusCommunicationService> serviceFactory,
            IDatabaseService databaseService,
            ILoggerService logger)
        {
            _serviceFactory = serviceFactory ?? throw new ArgumentNullException(nameof(serviceFactory));
            _databaseService = databaseService ?? throw new ArgumentNullException(nameof(databaseService));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));

            StartStatusMonitor();
        }

        /// <summary>
        /// 连接设备
        /// </summary>
        public async Task<bool> ConnectDeviceAsync(Device device)
        {
            try
            {
                if (_activeConnections.ContainsKey(device.DeviceId))
                {
                    _logger.Warning($"设备已连接: {device.DeviceId}");
                    return true;
                }

                // 创建通信服务
                var service = _serviceFactory(device.Protocol ?? "TCP");
                
                // 连接设备
                bool connected = false;
                if (device.Protocol?.ToUpper() == "TCP")
                {
                    connected = await service.ConnectTcpAsync(
                        device.IpAddress ?? "127.0.0.1",
                        device.Port ?? 502,
                        (byte)(device.SlaveId ?? 1));
                }
                else // RTU
                {
                    // RTU 连接逻辑（需要补充参数）
                    _logger.Warning("RTU 连接暂不支持批量连接");
                    return false;
                }

                if (connected)
                {
                    var connection = new DeviceConnection
                    {
                        DeviceId = device.DeviceId,
                        Device = device,
                        Service = service,
                        IsConnected = true,
                        LastCommunicationTime = DateTime.Now,
                        Status = "在线"
                    };

                    _activeConnections.TryAdd(device.DeviceId, connection);

                    // 订阅数据接收事件
                    service.DataReceived += (s, e) =>
                    {
                        OnDeviceDataReceived(device, e.temperature, e.humidity);
                    };

                    _logger.Info($"设备连接成功: {device.DeviceId} ({device.Name})");
                    return true;
                }

                return false;
            }
            catch (Exception ex)
            {
                _logger.Error($"连接设备失败: {device.DeviceId}, {ex.Message}", ex);
                return false;
            }
        }

        /// <summary>
        /// 断开设备
        /// </summary>
        public async Task DisconnectDeviceAsync(string deviceId)
        {
            if (_activeConnections.TryRemove(deviceId, out var connection))
            {
                try
                {
                    if (connection.IsPolling)
                    {
                        await connection.Service.StopPollingAsync();
                    }

                    await connection.Service.DisconnectAsync();
                    connection.Service.Dispose();

                    _logger.Info($"设备已断开: {deviceId}");
                }
                catch (Exception ex)
                {
                    _logger.Error($"断开设备失败: {deviceId}, {ex.Message}", ex);
                }
            }
        }

        /// <summary>
        /// 开始轮询设备
        /// </summary>
        public async Task<bool> StartPollingAsync(string deviceId, int intervalMs = 1000)
        {
            if (_activeConnections.TryGetValue(deviceId, out var connection))
            {
                try
                {
                    var device = connection.Device;
                    await connection.Service.StartPollingAsync(
                        (ushort)(device.RegisterAddress ?? 0),
                        (ushort)((device.RegisterAddress ?? 0) + 1),
                        intervalMs,
                        timeoutSeconds: 5);

                    connection.IsPolling = true;
                    _logger.Info($"设备轮询已启动: {deviceId}, 间隔: {intervalMs}ms");
                    return true;
                }
                catch (Exception ex)
                {
                    _logger.Error($"启动设备轮询失败: {deviceId}, {ex.Message}", ex);
                    return false;
                }
            }

            return false;
        }

        /// <summary>
        /// 停止轮询设备
        /// </summary>
        public async Task StopPollingAsync(string deviceId)
        {
            if (_activeConnections.TryGetValue(deviceId, out var connection))
            {
                try
                {
                    await connection.Service.StopPollingAsync();
                    connection.IsPolling = false;
                    _logger.Info($"设备轮询已停止: {deviceId}");
                }
                catch (Exception ex)
                {
                    _logger.Error($"停止设备轮询失败: {deviceId}, {ex.Message}", ex);
                }
            }
        }

        /// <summary>
        /// 获取所有活跃连接
        /// </summary>
        public List<DeviceConnection> GetActiveConnections()
        {
            return _activeConnections.Values.ToList();
        }

        /// <summary>
        /// 获取设备连接状态
        /// </summary>
        public DeviceConnection? GetDeviceConnection(string deviceId)
        {
            _activeConnections.TryGetValue(deviceId, out var connection);
            return connection;
        }

        /// <summary>
        /// 批量连接设备
        /// </summary>
        public async Task<Dictionary<string, bool>> ConnectMultipleDevicesAsync(List<Device> devices)
        {
            var results = new Dictionary<string, bool>();
            var tasks = new List<Task<(string DeviceId, bool Success)>>();

            foreach (var device in devices.Where(d => d.Enabled))
            {
                tasks.Add(Task.Run(async () =>
                {
                    var success = await ConnectDeviceAsync(device);
                    return (device.DeviceId, success);
                }));
            }

            var taskResults = await Task.WhenAll(tasks);
            foreach (var result in taskResults)
            {
                results[result.DeviceId] = result.Success;
            }

            _logger.Info($"批量连接完成: 成功 {results.Count(r => r.Value)}/{results.Count}");
            return results;
        }

        /// <summary>
        /// 断开所有设备
        /// </summary>
        public async Task DisconnectAllDevicesAsync()
        {
            var tasks = _activeConnections.Keys.Select(deviceId => DisconnectDeviceAsync(deviceId)).ToList();
            await Task.WhenAll(tasks);
            _logger.Info("所有设备已断开");
        }

        /// <summary>
        /// 启动状态监控
        /// </summary>
        private void StartStatusMonitor()
        {
            _statusMonitorTimer = new Timer(async _ =>
            {
                try
                {
                    await MonitorDeviceStatusAsync();
                }
                catch (Exception ex)
                {
                    _logger.Error($"设备状态监控异常: {ex.Message}", ex);
                }
            }, null, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10));

            _logger.Info("设备状态监控已启动");
        }

        /// <summary>
        /// 监控设备状态
        /// </summary>
        private async Task MonitorDeviceStatusAsync()
        {
            foreach (var kvp in _activeConnections)
            {
                var connection = kvp.Value;
                var timeSinceLastComm = DateTime.Now - connection.LastCommunicationTime;

                // 超过30秒无通信，标记为离线
                if (timeSinceLastComm.TotalSeconds > 30)
                {
                    if (connection.Status != "离线")
                    {
                        connection.Status = "离线";
                        _logger.Warning($"设备离线: {connection.DeviceId}, 最后通信: {connection.LastCommunicationTime:yyyy-MM-dd HH:mm:ss}");
                    }

                    // 尝试重连
                    if (connection.FailureCount < 3)
                    {
                        _logger.Info($"尝试重连设备: {connection.DeviceId}");
                        await Task.Delay(1000);
                        // 重连逻辑（可选）
                        connection.FailureCount++;
                    }
                }

                // 更新数据库中的设备状态
                try
                {
                    connection.Device.Status = connection.Status;
                    connection.Device.LastSeen = connection.LastCommunicationTime;
                    await _databaseService.UpdateDeviceAsync(connection.Device);
                }
                catch (Exception ex)
                {
                    _logger.Warning($"更新设备状态失败: {connection.DeviceId}, {ex.Message}");
                }
            }
        }

        /// <summary>
        /// 设备数据接收处理
        /// </summary>
        private void OnDeviceDataReceived(Device device, decimal temperature, decimal humidity)
        {
            if (_activeConnections.TryGetValue(device.DeviceId, out var connection))
            {
                connection.LastCommunicationTime = DateTime.Now;
                connection.LastTemperature = temperature;
                connection.LastHumidity = humidity;
                connection.Status = "在线";
                connection.FailureCount = 0;

                DeviceDataReceived?.Invoke(this, new DeviceDataEventArgs
                {
                    DeviceId = device.DeviceId,
                    DeviceName = device.Name ?? device.DeviceId,
                    Temperature = temperature,
                    Humidity = humidity,
                    Timestamp = DateTime.Now
                });
            }
        }

        public void Dispose()
        {
            if (_isDisposed)
                return;

            _isDisposed = true;

            _statusMonitorTimer?.Dispose();

            // 断开所有设备
            DisconnectAllDevicesAsync().Wait(TimeSpan.FromSeconds(5));

            _activeConnections.Clear();

            _logger.Info("多设备连接管理器已释放");
        }
    }
}
