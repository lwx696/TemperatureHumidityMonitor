using System;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using TemperatureHumidityMonitor.Models;
using TemperatureHumidityMonitor.Services;

namespace TemperatureHumidityMonitor.Services
{
    /// <summary>
    /// 数据归档服务
    /// 负责将旧数据归档到历史表，减少主表数据量，提升查询性能
    /// </summary>
    public class DataArchiveService : IDisposable
    {
        private readonly DatabaseConnectionManager _connectionManager;
        private readonly DataArchiveSettings _settings;
        private readonly ILoggerService _logger;
        private Timer? _archiveTimer;
        private bool _isDisposed;
        private readonly object _archiveLock = new();

        public DataArchiveService(
            DatabaseConnectionManager connectionManager,
            DataArchiveSettings settings,
            ILoggerService logger)
        {
            _connectionManager = connectionManager ?? throw new ArgumentNullException(nameof(connectionManager));
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));

            if (_settings.Enabled)
            {
                StartAutoArchive();
                _logger.Info($"数据归档已启动，归档间隔: {_settings.ArchiveIntervalHours}小时, 保留天数: {_settings.RetentionDays}天");
            }
        }

        /// <summary>
        /// 启动自动归档定时器
        /// </summary>
        private void StartAutoArchive()
        {
            if (_archiveTimer != null)
            {
                _archiveTimer.Dispose();
            }

            var interval = TimeSpan.FromHours(_settings.ArchiveIntervalHours);
            _archiveTimer = new Timer(async _ => await ArchiveDataAsync(), null, interval, interval);
        }

        /// <summary>
        /// 归档数据
        /// </summary>
        public async Task ArchiveDataAsync()
        {
            if (!Monitor.TryEnter(_archiveLock, TimeSpan.FromSeconds(1)))
            {
                _logger.Warning("数据归档正在执行中，跳过本次归档");
                return;
            }

            try
            {
                _logger.Info("开始执行数据归档...");
                var stopwatch = System.Diagnostics.Stopwatch.StartNew();

                await _connectionManager.ExecuteWithHealthCheckAsync(async connection =>
                {
                    // 确保归档表存在
                    await EnsureArchiveTablesExistAsync(connection);

                    // 计算归档日期（保留指定天数内的数据）
                    var archiveDate = DateTime.Now.AddDays(-_settings.RetentionDays);
                    _logger.Info($"归档日期阈值: {archiveDate:yyyy-MM-dd HH:mm:ss}，将归档此日期之前的数据");

                    // 归档传感器数据
                    var sensorDataCount = await ArchiveSensorDataAsync(connection, archiveDate);
                    _logger.Info($"已归档 {sensorDataCount} 条传感器数据");

                    // 归档报警日志
                    var alarmLogCount = await ArchiveAlarmLogAsync(connection, archiveDate);
                    _logger.Info($"已归档 {alarmLogCount} 条报警日志");

                    stopwatch.Stop();
                    _logger.Info($"数据归档完成，总耗时: {stopwatch.ElapsedMilliseconds}ms");

                    return 0;
                });
            }
            catch (Exception ex)
            {
                _logger.Error($"数据归档失败: {ex.Message}", ex);
            }
            finally
            {
                Monitor.Exit(_archiveLock);
            }
        }

        /// <summary>
        /// 确保归档表存在
        /// </summary>
        private async Task EnsureArchiveTablesExistAsync(SqlConnection connection)
        {
            // 创建 SensorDataArchive 表
            var createSensorDataArchiveTable = @"
                IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[SensorDataArchive]') AND type in (N'U'))
                BEGIN
                    CREATE TABLE [dbo].[SensorDataArchive] (
                        [Id] INT NOT NULL,
                        [DeviceId] NVARCHAR(50) NULL,
                        [Temperature] DECIMAL(5,2) NOT NULL,
                        [Humidity] DECIMAL(5,2) NOT NULL,
                        [Timestamp] DATETIME2 NOT NULL,
                        [RawData] NVARCHAR(MAX) NULL,
                        [QualityFlag] NVARCHAR(50) NULL,
                        [ArchiveDate] DATETIME2 NOT NULL DEFAULT GETDATE(),
                        PRIMARY KEY ([Id], [ArchiveDate])
                    );
                    CREATE INDEX [IX_SensorDataArchive_Timestamp] ON [dbo].[SensorDataArchive]([Timestamp] DESC);
                    PRINT 'SensorDataArchive 表创建成功';
                END";

            using var cmd1 = new SqlCommand(createSensorDataArchiveTable, connection);
            await cmd1.ExecuteNonQueryAsync();

            // 创建 AlarmLogArchive 表
            var createAlarmLogArchiveTable = @"
                IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[AlarmLogArchive]') AND type in (N'U'))
                BEGIN
                    CREATE TABLE [dbo].[AlarmLogArchive] (
                        [Id] INT NOT NULL,
                        [DeviceId] NVARCHAR(50) NULL,
                        [Time] DATETIME2 NOT NULL,
                        [AlarmType] NVARCHAR(50) NULL,
                        [Level] NVARCHAR(50) NULL,
                        [Message] NVARCHAR(255) NOT NULL,
                        [Value] DECIMAL(10,2) NULL,
                        [Threshold] DECIMAL(10,2) NULL,
                        [IsAcknowledged] BIT NOT NULL DEFAULT 0,
                        [AcknowledgeTime] DATETIME2 NULL,
                        [AcknowledgeUser] NVARCHAR(50) NULL,
                        [ArchiveDate] DATETIME2 NOT NULL DEFAULT GETDATE(),
                        PRIMARY KEY ([Id], [ArchiveDate])
                    );
                    CREATE INDEX [IX_AlarmLogArchive_Time] ON [dbo].[AlarmLogArchive]([Time] DESC);
                    PRINT 'AlarmLogArchive 表创建成功';
                END";

            using var cmd2 = new SqlCommand(createAlarmLogArchiveTable, connection);
            await cmd2.ExecuteNonQueryAsync();
        }

        /// <summary>
        /// 归档传感器数据
        /// </summary>
        private async Task<int> ArchiveSensorDataAsync(SqlConnection connection, DateTime archiveDate)
        {
            var archiveSql = @"
                INSERT INTO SensorDataArchive (Id, DeviceId, Temperature, Humidity, Timestamp, RawData, QualityFlag, ArchiveDate)
                SELECT Id, DeviceId, Temperature, Humidity, Timestamp, RawData, QualityFlag, GETDATE()
                FROM SensorData
                WHERE Timestamp < @ArchiveDate";

            using var archiveCmd = new SqlCommand(archiveSql, connection);
            archiveCmd.Parameters.AddWithValue("@ArchiveDate", archiveDate);
            await archiveCmd.ExecuteNonQueryAsync();

            // 删除已归档的数据
            var deleteSql = @"
                DELETE FROM SensorData
                WHERE Timestamp < @ArchiveDate";

            using var deleteCmd = new SqlCommand(deleteSql, connection);
            deleteCmd.Parameters.AddWithValue("@ArchiveDate", archiveDate);
            var deletedCount = await deleteCmd.ExecuteNonQueryAsync();

            return deletedCount;
        }

        /// <summary>
        /// 归档报警日志
        /// </summary>
        private async Task<int> ArchiveAlarmLogAsync(SqlConnection connection, DateTime archiveDate)
        {
            var archiveSql = @"
                INSERT INTO AlarmLogArchive (Id, DeviceId, Time, AlarmType, Level, Message, Value, Threshold, IsAcknowledged, AcknowledgeTime, AcknowledgeUser, ArchiveDate)
                SELECT Id, DeviceId, Time, AlarmType, Level, Message, Value, Threshold, IsAcknowledged, AcknowledgeTime, AcknowledgeUser, GETDATE()
                FROM AlarmLog
                WHERE Time < @ArchiveDate";

            using var archiveCmd = new SqlCommand(archiveSql, connection);
            archiveCmd.Parameters.AddWithValue("@ArchiveDate", archiveDate);
            await archiveCmd.ExecuteNonQueryAsync();

            // 删除已归档的数据
            var deleteSql = @"
                DELETE FROM AlarmLog
                WHERE Time < @ArchiveDate";

            using var deleteCmd = new SqlCommand(deleteSql, connection);
            deleteCmd.Parameters.AddWithValue("@ArchiveDate", archiveDate);
            var deletedCount = await deleteCmd.ExecuteNonQueryAsync();

            return deletedCount;
        }

        /// <summary>
        /// 手动触发归档
        /// </summary>
        public async Task ManualArchiveAsync()
        {
            await ArchiveDataAsync();
        }

        public void Dispose()
        {
            if (_isDisposed)
                return;

            _isDisposed = true;
            _archiveTimer?.Dispose();
        }
    }
}

