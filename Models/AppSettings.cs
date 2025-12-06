using System;
using System.Collections.Generic;
using System.IO.Ports;

namespace TemperatureHumidityMonitor.Models
{
    /// <summary>
    /// 应用程序配置模型
    /// </summary>
    public class AppSettings
    {
        public string CommunicationType { get; set; } = "TCP"; // TCP 或 RTU
        public ModbusTcpSettings? ModbusTcp { get; set; } = new();
        public ModbusRtuSettings? ModbusRtu { get; set; } = new();
        public DatabaseSettings Database { get; set; } = new();
        public ThresholdSettings Thresholds { get; set; } = new();
        public int PollingIntervalSeconds { get; set; } = 1;
        public List<ThresholdPreset> ThresholdPresets { get; set; } = new List<ThresholdPreset>();
        
        /// <summary>
        /// 资源监控配置
        /// </summary>
        public ResourceMonitorSettings ResourceMonitor { get; set; } = new ResourceMonitorSettings();
        
        /// <summary>
        /// GC 优化配置
        /// </summary>
        public GcOptimizationSettings GcOptimization { get; set; } = new GcOptimizationSettings();

        // 向后兼容的属性
        [System.Obsolete("请使用 ModbusTcp 或 ModbusRtu")]
        public ModbusSettings? Modbus
        {
            get => ModbusTcp != null ? new ModbusSettings
            {
                IpAddress = ModbusTcp.IpAddress,
                Port = ModbusTcp.Port,
                SlaveId = ModbusTcp.SlaveId,
                TemperatureRegisterAddress = ModbusTcp.TemperatureRegisterAddress,
                HumidityRegisterAddress = ModbusTcp.HumidityRegisterAddress,
                TimeoutSeconds = ModbusTcp.TimeoutSeconds,
                MaxRetryCount = ModbusTcp.MaxRetryCount
            } : null;
            set
            {
                if (value != null)
                {
                    ModbusTcp = new ModbusTcpSettings
                    {
                        IpAddress = value.IpAddress,
                        Port = value.Port,
                        SlaveId = value.SlaveId,
                        TemperatureRegisterAddress = value.TemperatureRegisterAddress,
                        HumidityRegisterAddress = value.HumidityRegisterAddress,
                        TimeoutSeconds = value.TimeoutSeconds,
                        MaxRetryCount = value.MaxRetryCount
                    };
                }
            }
        }
    }

    /// <summary>
    /// Modbus TCP 设置
    /// </summary>
    public class ModbusTcpSettings
    {
        public string IpAddress { get; set; } = "127.0.0.1";
        public int Port { get; set; } = 502;
        public byte SlaveId { get; set; } = 1;
        public ushort TemperatureRegisterAddress { get; set; } = 0;
        public ushort HumidityRegisterAddress { get; set; } = 1;
        public int TimeoutSeconds { get; set; } = 2;
        public int MaxRetryCount { get; set; } = 3;
        
        /// <summary>
        /// 重连策略配置
        /// </summary>
        public ReconnectStrategySettings ReconnectStrategy { get; set; } = new ReconnectStrategySettings();
        
        /// <summary>
        /// 心跳检测配置
        /// </summary>
        public HeartbeatSettings Heartbeat { get; set; } = new HeartbeatSettings();
    }

    /// <summary>
    /// Modbus RTU 串口设置
    /// </summary>
    public class ModbusRtuSettings
    {
        public string PortName { get; set; } = "COM1";
        public int BaudRate { get; set; } = 9600;
        public int DataBits { get; set; } = 8;
        public StopBits StopBits { get; set; } = StopBits.One;
        public Parity Parity { get; set; } = Parity.None;
        public byte SlaveId { get; set; } = 1;
        public ushort TemperatureRegisterAddress { get; set; } = 0;
        public ushort HumidityRegisterAddress { get; set; } = 1;
        public int TimeoutSeconds { get; set; } = 2;
        public int MaxRetryCount { get; set; } = 3;
        
        /// <summary>
        /// 重连策略配置
        /// </summary>
        public ReconnectStrategySettings ReconnectStrategy { get; set; } = new ReconnectStrategySettings();
        
        /// <summary>
        /// 心跳检测配置
        /// </summary>
        public HeartbeatSettings Heartbeat { get; set; } = new HeartbeatSettings();
    }

    /// <summary>
    /// 向后兼容的 Modbus 设置（已废弃）
    /// </summary>
    [System.Obsolete("请使用 ModbusTcpSettings 或 ModbusRtuSettings")]
    public class ModbusSettings
    {
        public string IpAddress { get; set; } = "127.0.0.1";
        public int Port { get; set; } = 502;
        public byte SlaveId { get; set; } = 1;
        public ushort TemperatureRegisterAddress { get; set; } = 0;
        public ushort HumidityRegisterAddress { get; set; } = 1;
        public int TimeoutSeconds { get; set; } = 2;
        public int MaxRetryCount { get; set; } = 3;
    }

    public class DatabaseSettings
    {
        public string ConnectionString { get; set; } = "Server=DESKTOP-H3K4GLR\\KING;AttachDbFilename=C:\\DB\\THMDB\\TemperatureHumidityMonitor.mdf;Database=TemperatureHumidityMonitor;Integrated Security=true;TrustServerCertificate=true;";
        
        /// <summary>
        /// 连接池配置
        /// </summary>
        public ConnectionPoolSettings ConnectionPool { get; set; } = new ConnectionPoolSettings();
        
        /// <summary>
        /// 数据完整性配置
        /// </summary>
        public DataIntegritySettings DataIntegrity { get; set; } = new DataIntegritySettings();
        
        /// <summary>
        /// 数据归档配置
        /// </summary>
        public DataArchiveSettings DataArchive { get; set; } = new DataArchiveSettings();
    }

    /// <summary>
    /// 数据库连接池配置
    /// </summary>
    public class ConnectionPoolSettings
    {
        /// <summary>
        /// 是否启用连接池（默认 true）
        /// </summary>
        public bool Pooling { get; set; } = true;

        /// <summary>
        /// 最大连接池大小（默认 100）
        /// </summary>
        public int MaxPoolSize { get; set; } = 100;

        /// <summary>
        /// 最小连接池大小（默认 5）
        /// </summary>
        public int MinPoolSize { get; set; } = 5;

        /// <summary>
        /// 连接超时时间（秒，默认 30）
        /// </summary>
        public int ConnectTimeout { get; set; } = 30;

        /// <summary>
        /// 命令执行超时时间（秒，默认 30）
        /// </summary>
        public int CommandTimeout { get; set; } = 30;

        /// <summary>
        /// 连接生命周期（秒，0表示无限制，默认 0）
        /// </summary>
        public int ConnectionLifetime { get; set; } = 0;

        /// <summary>
        /// 连接健康检查间隔（秒，默认 60）
        /// </summary>
        public int HealthCheckInterval { get; set; } = 60;

        /// <summary>
        /// 连接泄漏检测超时时间（秒，默认 300，即 5 分钟）
        /// </summary>
        public int LeakDetectionTimeout { get; set; } = 300;
    }

    /// <summary>
    /// 数据完整性配置
    /// </summary>
    public class DataIntegritySettings
    {
        /// <summary>
        /// 是否启用批量插入（默认 true）
        /// </summary>
        public bool EnableBatchInsert { get; set; } = true;

        /// <summary>
        /// 批量插入缓冲区大小（默认 100，建议范围：50-1000）
        /// </summary>
        public int BatchInsertSize { get; set; } = 100;

        /// <summary>
        /// 批量插入最小批量大小（默认 10，小于此值不会触发批量插入）
        /// </summary>
        public int BatchInsertMinSize { get; set; } = 10;

        /// <summary>
        /// 批量插入最大批量大小（默认 1000，超过此值会分批处理）
        /// </summary>
        public int BatchInsertMaxSize { get; set; } = 1000;

        /// <summary>
        /// 批量插入刷新间隔（秒，默认 10，建议范围：5-60）
        /// </summary>
        public int BatchInsertFlushIntervalSeconds { get; set; } = 10;

        /// <summary>
        /// 是否启用事务（默认 true）
        /// </summary>
        public bool EnableTransaction { get; set; } = true;

        /// <summary>
        /// 数据校验配置
        /// </summary>
        public DataValidationSettings Validation { get; set; } = new DataValidationSettings();

        /// <summary>
        /// 数据备份配置
        /// </summary>
        public DataBackupSettings Backup { get; set; } = new DataBackupSettings();
    }

    /// <summary>
    /// 数据校验配置
    /// </summary>
    public class DataValidationSettings
    {
        /// <summary>
        /// 是否启用数据校验（默认 true）
        /// </summary>
        public bool Enabled { get; set; } = true;

        /// <summary>
        /// 温度最小值（默认 -50）
        /// </summary>
        public decimal TemperatureMin { get; set; } = -50m;

        /// <summary>
        /// 温度最大值（默认 150）
        /// </summary>
        public decimal TemperatureMax { get; set; } = 150m;

        /// <summary>
        /// 湿度最小值（默认 0）
        /// </summary>
        public decimal HumidityMin { get; set; } = 0m;

        /// <summary>
        /// 湿度最大值（默认 100）
        /// </summary>
        public decimal HumidityMax { get; set; } = 100m;
    }

    /// <summary>
    /// 数据备份配置
    /// </summary>
    public class DataBackupSettings
    {
        /// <summary>
        /// 是否启用自动备份（默认 true）
        /// </summary>
        public bool Enabled { get; set; } = true;

        /// <summary>
        /// 备份目录路径（默认 C:\DB\THMDB\Backups）
        /// </summary>
        public string BackupDirectory { get; set; } = @"C:\DB\THMDB\Backups";

        /// <summary>
        /// 备份间隔（小时，默认 24）
        /// </summary>
        public int BackupIntervalHours { get; set; } = 24;

        /// <summary>
        /// 保留备份数量（默认 30）
        /// </summary>
        public int RetentionCount { get; set; } = 30;

        /// <summary>
        /// 备份格式（BAK 或 CSV，默认 BAK）
        /// </summary>
        public string BackupFormat { get; set; } = "BAK";
    }

    /// <summary>
    /// 数据归档配置
    /// </summary>
    public class DataArchiveSettings
    {
        /// <summary>
        /// 是否启用自动归档（默认 true）
        /// </summary>
        public bool Enabled { get; set; } = true;

        /// <summary>
        /// 数据保留天数（默认 90 天，超过此时间的数据将被归档）
        /// </summary>
        public int RetentionDays { get; set; } = 90;

        /// <summary>
        /// 归档检查间隔（小时，默认 24）
        /// </summary>
        public int ArchiveIntervalHours { get; set; } = 24;
    }

    public class ThresholdSettings
    {
        public decimal TemperatureThreshold { get; set; } = 30.0m;
        public decimal HumidityThreshold { get; set; } = 80.0m;
        public bool EnableSoundAlarm { get; set; } = true; // 声音报警开关
    }

    /// <summary>
    /// 阈值预设模型
    /// </summary>
    public class ThresholdPreset
    {
        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string Name { get; set; } = "";
        public decimal TemperatureThreshold { get; set; }
        public decimal HumidityThreshold { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.Now;
        public DateTime UpdatedAt { get; set; } = DateTime.Now;
    }

    /// <summary>
    /// 重连策略配置
    /// </summary>
    public class ReconnectStrategySettings
    {
        /// <summary>
        /// 是否启用指数退避（默认 true）
        /// </summary>
        public bool EnableExponentialBackoff { get; set; } = true;
        
        /// <summary>
        /// 初始重连间隔（秒，默认 2）
        /// </summary>
        public int InitialIntervalSeconds { get; set; } = 2;
        
        /// <summary>
        /// 最大重连间隔（秒，默认 60）
        /// </summary>
        public int MaxIntervalSeconds { get; set; } = 60;
        
        /// <summary>
        /// 退避倍数（默认 2.0）
        /// </summary>
        public double BackoffMultiplier { get; set; } = 2.0;
    }

    /// <summary>
    /// 心跳检测配置
    /// </summary>
    public class HeartbeatSettings
    {
        /// <summary>
        /// 是否启用心跳检测（默认 true）
        /// </summary>
        public bool Enabled { get; set; } = true;
        
        /// <summary>
        /// 心跳间隔（秒，默认 30）
        /// </summary>
        public int IntervalSeconds { get; set; } = 30;
        
        /// <summary>
        /// 心跳超时（秒，默认 5）
        /// </summary>
        public int TimeoutSeconds { get; set; } = 5;
        
        /// <summary>
        /// 最大连续失败次数（默认 3）
        /// </summary>
        public int MaxConsecutiveFailures { get; set; } = 3;
    }

    /// <summary>
    /// 网络质量评估配置
    /// </summary>
    public class NetworkQualitySettings
    {
        /// <summary>
        /// 是否启用网络质量评估（默认 true）
        /// </summary>
        public bool Enabled { get; set; } = true;
        
        /// <summary>
        /// 评估窗口大小（秒，默认 60）
        /// </summary>
        public int EvaluationWindowSeconds { get; set; } = 60;
        
        /// <summary>
        /// 延迟阈值（毫秒，默认 1000）
        /// </summary>
        public int LatencyThresholdMs { get; set; } = 1000;
        
        /// <summary>
        /// 丢包率阈值（百分比，默认 10）
        /// </summary>
        public double PacketLossThresholdPercent { get; set; } = 10.0;
    }

    /// <summary>
    /// GC 优化配置
    /// </summary>
    public class GcOptimizationSettings
    {
        /// <summary>
        /// 是否启用 GC 优化（默认 true）
        /// </summary>
        public bool Enabled { get; set; } = true;
        
        /// <summary>
        /// 服务器 GC 模式（默认 true，适用于长时间运行的服务）
        /// </summary>
        public bool ServerGc { get; set; } = true;
        
        /// <summary>
        /// 并发 GC（默认 true）
        /// </summary>
        public bool ConcurrentGc { get; set; } = true;
        
        /// <summary>
        /// 定期 GC 间隔（分钟，默认 30，0 表示不启用定期 GC）
        /// </summary>
        public int PeriodicGcIntervalMinutes { get; set; } = 30;
        
        /// <summary>
        /// 内存压力阈值（MB，超过此值触发 GC，默认 512）
        /// </summary>
        public long MemoryPressureThresholdMB { get; set; } = 512;
    }
}

