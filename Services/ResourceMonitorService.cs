using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TemperatureHumidityMonitor.Models;

namespace TemperatureHumidityMonitor.Services
{
    /// <summary>
    /// 资源监控服务
    /// 监控内存、连接、文件句柄等资源使用情况
    /// </summary>
    public class ResourceMonitorService : IDisposable
    {
        private readonly ILoggerService _logger;
        private readonly ResourceMonitorSettings _settings;
        private Timer? _monitorTimer;
        private bool _isDisposed;
        private readonly List<ResourceSnapshot> _snapshots = new();
        private readonly object _snapshotsLock = new();
        private DateTime _lastGcTime = DateTime.MinValue;

        public ResourceMonitorService(ILoggerService logger, ResourceMonitorSettings? settings = null)
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _settings = settings ?? new ResourceMonitorSettings();
        }

        /// <summary>
        /// 资源使用情况
        /// </summary>
        public class ResourceUsage
        {
            public long MemoryBytes { get; set; }
            public long MemoryMB => MemoryBytes / (1024 * 1024);
            public int GcGen0Collections { get; set; }
            public int GcGen1Collections { get; set; }
            public int GcGen2Collections { get; set; }
            public int ThreadCount { get; set; }
            public int HandleCount { get; set; }
            public TimeSpan Uptime { get; set; }
            public double MemoryGrowthRateMB { get; set; }
            public bool IsMemoryLeakSuspected { get; set; }
        }

        /// <summary>
        /// 资源快照
        /// </summary>
        private class ResourceSnapshot
        {
            public DateTime Timestamp { get; set; }
            public long MemoryBytes { get; set; }
            public int GcGen0Collections { get; set; }
            public int GcGen1Collections { get; set; }
            public int GcGen2Collections { get; set; }
        }

        /// <summary>
        /// 资源使用告警事件
        /// </summary>
        public event EventHandler<ResourceAlertEventArgs>? ResourceAlert;

        /// <summary>
        /// 启动资源监控
        /// </summary>
        public void StartMonitoring()
        {
            if (_monitorTimer != null)
                return;

            _monitorTimer = new Timer(async _ =>
            {
                try
                {
                    await MonitorResourcesAsync();
                }
                catch (Exception ex)
                {
                    _logger.Error($"资源监控失败: {ex.Message}", ex);
                }
            }, null, TimeSpan.Zero, TimeSpan.FromSeconds(_settings.MonitorIntervalSeconds));

            _logger.Info($"资源监控已启动，监控间隔: {_settings.MonitorIntervalSeconds} 秒");
        }

        /// <summary>
        /// 停止资源监控
        /// </summary>
        public void StopMonitoring()
        {
            _monitorTimer?.Dispose();
            _monitorTimer = null;
        }

        /// <summary>
        /// 获取当前资源使用情况
        /// </summary>
        public ResourceUsage GetCurrentUsage()
        {
            var process = Process.GetCurrentProcess();
            var memoryBytes = process.WorkingSet64;
            var threadCount = process.Threads.Count;
            var handleCount = process.HandleCount;
            var uptime = DateTime.Now - process.StartTime;

            // GC 统计
            var gen0Collections = GC.CollectionCount(0);
            var gen1Collections = GC.CollectionCount(1);
            var gen2Collections = GC.CollectionCount(2);

            // 计算内存增长率
            double memoryGrowthRateMB = 0;
            bool isMemoryLeakSuspected = false;

            lock (_snapshotsLock)
            {
                if (_snapshots.Count > 0)
                {
                    var oldestSnapshot = _snapshots[0];
                    var timeSpan = DateTime.Now - oldestSnapshot.Timestamp;
                    if (timeSpan.TotalMinutes > 0)
                    {
                        var memoryGrowth = memoryBytes - oldestSnapshot.MemoryBytes;
                        memoryGrowthRateMB = (memoryGrowth / (1024.0 * 1024.0)) / timeSpan.TotalMinutes;
                        
                        // 如果内存增长率超过阈值，怀疑内存泄漏
                        if (memoryGrowthRateMB > _settings.MemoryLeakThresholdMBPerMinute)
                        {
                            isMemoryLeakSuspected = true;
                        }
                    }
                }
            }

            return new ResourceUsage
            {
                MemoryBytes = memoryBytes,
                GcGen0Collections = gen0Collections,
                GcGen1Collections = gen1Collections,
                GcGen2Collections = gen2Collections,
                ThreadCount = threadCount,
                HandleCount = handleCount,
                Uptime = uptime,
                MemoryGrowthRateMB = memoryGrowthRateMB,
                IsMemoryLeakSuspected = isMemoryLeakSuspected
            };
        }

        /// <summary>
        /// 监控资源
        /// </summary>
        private async Task MonitorResourcesAsync()
        {
            var usage = GetCurrentUsage();

            // 记录快照
            lock (_snapshotsLock)
            {
                _snapshots.Add(new ResourceSnapshot
                {
                    Timestamp = DateTime.Now,
                    MemoryBytes = usage.MemoryBytes,
                    GcGen0Collections = usage.GcGen0Collections,
                    GcGen1Collections = usage.GcGen1Collections,
                    GcGen2Collections = usage.GcGen2Collections
                });

                // 只保留最近的快照（根据评估窗口）
                var maxSnapshots = (_settings.EvaluationWindowMinutes * 60) / _settings.MonitorIntervalSeconds;
                if (_snapshots.Count > maxSnapshots)
                {
                    _snapshots.RemoveAt(0);
                }
            }

            // 检查告警条件
            await CheckAlertsAsync(usage);

            // 如果怀疑内存泄漏，触发 GC
            if (usage.IsMemoryLeakSuspected && _settings.AutoGcOnLeakSuspected)
            {
                var timeSinceLastGc = DateTime.Now - _lastGcTime;
                if (timeSinceLastGc.TotalMinutes >= _settings.MinGcIntervalMinutes)
                {
                    _logger.Warning($"检测到可能的内存泄漏（内存增长率: {usage.MemoryGrowthRateMB:F2} MB/分钟），触发 GC");
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();
                    _lastGcTime = DateTime.Now;
                }
            }

            // 记录资源使用情况（仅在启用详细日志时）
            if (_settings.EnableDetailedLogging)
            {
                _logger.Info($"资源使用: 内存={usage.MemoryMB} MB, 线程={usage.ThreadCount}, 句柄={usage.HandleCount}, " +
                           $"GC(0/1/2)={usage.GcGen0Collections}/{usage.GcGen1Collections}/{usage.GcGen2Collections}, " +
                           $"运行时间={usage.Uptime.TotalHours:F1} 小时");
            }
        }

        /// <summary>
        /// 检查告警条件
        /// </summary>
        private Task CheckAlertsAsync(ResourceUsage usage)
        {
            var alerts = new List<string>();

            // 内存告警
            if (usage.MemoryMB > _settings.MemoryAlertThresholdMB)
            {
                alerts.Add($"内存使用过高: {usage.MemoryMB} MB (阈值: {_settings.MemoryAlertThresholdMB} MB)");
            }

            // 线程告警
            if (usage.ThreadCount > _settings.ThreadAlertThreshold)
            {
                alerts.Add($"线程数过多: {usage.ThreadCount} (阈值: {_settings.ThreadAlertThreshold})");
            }

            // 句柄告警
            if (usage.HandleCount > _settings.HandleAlertThreshold)
            {
                alerts.Add($"句柄数过多: {usage.HandleCount} (阈值: {_settings.HandleAlertThreshold})");
            }

            // 内存泄漏告警
            if (usage.IsMemoryLeakSuspected)
            {
                alerts.Add($"疑似内存泄漏: 内存增长率 {usage.MemoryGrowthRateMB:F2} MB/分钟 (阈值: {_settings.MemoryLeakThresholdMBPerMinute} MB/分钟)");
            }

            // 触发告警事件
            if (alerts.Count > 0)
            {
                var alertMessage = string.Join("; ", alerts);
                _logger.Warning($"资源告警: {alertMessage}");
                
                ResourceAlert?.Invoke(this, new ResourceAlertEventArgs
                {
                    AlertMessage = alertMessage,
                    ResourceUsage = usage,
                    AlertTime = DateTime.Now
                });
            }

            return Task.CompletedTask;
        }

        /// <summary>
        /// 强制 GC
        /// </summary>
        public void ForceGc()
        {
            _logger.Info("手动触发 GC");
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            _lastGcTime = DateTime.Now;
        }

        /// <summary>
        /// 清理快照数据
        /// </summary>
        public void ClearSnapshots()
        {
            lock (_snapshotsLock)
            {
                _snapshots.Clear();
            }
        }

        public void Dispose()
        {
            if (_isDisposed)
                return;

            _isDisposed = true;
            StopMonitoring();
            ClearSnapshots();
        }
    }

    /// <summary>
    /// 资源告警事件参数
    /// </summary>
    public class ResourceAlertEventArgs : EventArgs
    {
        public string AlertMessage { get; set; } = string.Empty;
        public ResourceMonitorService.ResourceUsage ResourceUsage { get; set; } = null!;
        public DateTime AlertTime { get; set; }
    }
}

