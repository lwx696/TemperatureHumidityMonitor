namespace TemperatureHumidityMonitor.Models
{
    /// <summary>
    /// 资源监控配置
    /// </summary>
    public class ResourceMonitorSettings
    {
        /// <summary>
        /// 是否启用资源监控（默认 true）
        /// </summary>
        public bool Enabled { get; set; } = true;

        /// <summary>
        /// 监控间隔（秒，默认 60）
        /// </summary>
        public int MonitorIntervalSeconds { get; set; } = 60;

        /// <summary>
        /// 评估窗口（分钟，默认 30）
        /// </summary>
        public int EvaluationWindowMinutes { get; set; } = 30;

        /// <summary>
        /// 内存告警阈值（MB，默认 1024）
        /// </summary>
        public long MemoryAlertThresholdMB { get; set; } = 1024;

        /// <summary>
        /// 线程告警阈值（默认 100）
        /// </summary>
        public int ThreadAlertThreshold { get; set; } = 100;

        /// <summary>
        /// 句柄告警阈值（默认 1000）
        /// </summary>
        public int HandleAlertThreshold { get; set; } = 1000;

        /// <summary>
        /// 内存泄漏阈值（MB/分钟，默认 10）
        /// </summary>
        public double MemoryLeakThresholdMBPerMinute { get; set; } = 10.0;

        /// <summary>
        /// 检测到内存泄漏时自动触发 GC（默认 true）
        /// </summary>
        public bool AutoGcOnLeakSuspected { get; set; } = true;

        /// <summary>
        /// 最小 GC 间隔（分钟，默认 5）
        /// </summary>
        public int MinGcIntervalMinutes { get; set; } = 5;

        /// <summary>
        /// 是否启用详细日志（默认 false）
        /// </summary>
        public bool EnableDetailedLogging { get; set; } = false;
    }
}

