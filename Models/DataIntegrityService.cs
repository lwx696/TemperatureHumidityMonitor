using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using TemperatureHumidityMonitor.Services;

namespace TemperatureHumidityMonitor.Models
{
    /// <summary>
    /// 数据完整性服务
    /// 负责批量插入、事务管理、数据校验、备份和恢复
    /// </summary>
    public class DataIntegrityService : IDisposable
    {
        private readonly DatabaseConnectionManager _connectionManager;
        private readonly DataIntegritySettings _settings;
        private readonly ILoggerService _logger;
        private readonly System.Collections.Concurrent.ConcurrentQueue<SensorDataRecord> _sensorDataBuffer = new();
        private readonly System.Collections.Concurrent.ConcurrentQueue<AlarmLogRecord> _alarmLogBuffer = new();
        private readonly SemaphoreSlim _flushLock = new(1, 1);
        private Timer? _flushTimer;
        private bool _isDisposed;
        private int _sensorDataBufferCount = 0; // 缓冲区计数器（线程安全）
        private int _alarmLogBufferCount = 0; // 缓冲区计数器（线程安全）
        private readonly object _sensorBufferCountLock = new object(); // 用于重置计数器
        private readonly object _alarmBufferCountLock = new object(); // 用于重置计数器

        public DataIntegrityService(
            DatabaseConnectionManager connectionManager,
            DataIntegritySettings settings,
            ILoggerService logger)
        {
            _connectionManager = connectionManager ?? throw new ArgumentNullException(nameof(connectionManager));
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));

            if (_settings.EnableBatchInsert)
            {
                StartFlushTimer();
                _logger.Info($"批量插入已启用，缓冲区大小: {_settings.BatchInsertSize}, 刷新间隔: {_settings.BatchInsertFlushIntervalSeconds}秒");
            }

            if (_settings.Backup.Enabled)
            {
                StartAutoBackup();
            }
        }

        /// <summary>
        /// 传感器数据记录
        /// </summary>
        private class SensorDataRecord
        {
            public string? DeviceId { get; set; }
            public decimal Temperature { get; set; }
            public decimal Humidity { get; set; }
            public DateTime Timestamp { get; set; }
            public string? RawData { get; set; }
            public string? QualityFlag { get; set; }
        }

        /// <summary>
        /// 报警记录
        /// </summary>
        private class AlarmLogRecord
        {
            public string? DeviceId { get; set; }
            public string Message { get; set; } = string.Empty;
            public DateTime Time { get; set; }
            public string? AlarmType { get; set; }
            public string? Level { get; set; }
            public decimal? Value { get; set; }
            public decimal? Threshold { get; set; }
        }

        /// <summary>
        /// 数据校验结果
        /// </summary>
        public class ValidationResult
        {
            public bool IsValid { get; set; }
            public string? ErrorMessage { get; set; }
        }

        /// <summary>
        /// 批量保存传感器数据
        /// </summary>
        public async Task SaveSensorDataAsync(decimal temperature, decimal humidity, string? deviceId = null, string? rawData = null, string? qualityFlag = null)
        {
            // 数据校验
            var validation = ValidateSensorData(temperature, humidity);
            if (!validation.IsValid)
            {
                _logger.Warning($"传感器数据校验失败: {validation.ErrorMessage}");
                return;
            }

            if (!_settings.EnableBatchInsert)
            {
                // 单条插入模式
                await SaveSingleSensorDataAsync(temperature, humidity, deviceId, rawData, qualityFlag);
                return;
            }

            // 批量插入模式 - 使用ConcurrentQueue，无需锁
            var record = new SensorDataRecord
            {
                DeviceId = deviceId,
                Temperature = temperature,
                Humidity = humidity,
                Timestamp = DateTime.Now,
                RawData = rawData,
                QualityFlag = qualityFlag
            };
            
            _sensorDataBuffer.Enqueue(record);
            var count = System.Threading.Interlocked.Increment(ref _sensorDataBufferCount);

            // 如果缓冲区已满，立即触发刷新（异步，不阻塞）
            if (count >= _settings.BatchInsertSize)
            {
                _ = Task.Run(async () => await FlushSensorDataBufferAsync());
            }
        }

        /// <summary>
        /// 保存单条传感器数据
        /// </summary>
        private async Task SaveSingleSensorDataAsync(decimal temperature, decimal humidity, string? deviceId = null, string? rawData = null, string? qualityFlag = null)
        {
            await _connectionManager.ExecuteWithHealthCheckAsync(async connection =>
            {
                if (_settings.EnableTransaction)
                {
                    using var transaction = connection.BeginTransaction();
                    try
                    {
                        await InsertSensorDataAsync(connection, transaction, temperature, humidity, deviceId, rawData, qualityFlag);
                        transaction.Commit();
                    }
                    catch
                    {
                        transaction.Rollback();
                        throw;
                    }
                }
                else
                {
                    await InsertSensorDataAsync(connection, null, temperature, humidity, deviceId, rawData, qualityFlag);
                }
                return 0;
            });
        }

        /// <summary>
        /// 批量保存报警记录
        /// </summary>
        public async Task SaveAlarmLogAsync(string message, string? deviceId = null, string? alarmType = null, string? level = null, decimal? value = null, decimal? threshold = null)
        {
            if (!_settings.EnableBatchInsert)
            {
                await SaveSingleAlarmLogAsync(message, deviceId, alarmType, level, value, threshold);
                return;
            }

            // 批量插入模式 - 使用ConcurrentQueue，无需锁
            var record = new AlarmLogRecord
            {
                DeviceId = deviceId,
                Message = message ?? string.Empty,
                Time = DateTime.Now,
                AlarmType = alarmType,
                Level = level,
                Value = value,
                Threshold = threshold
            };
            
            _alarmLogBuffer.Enqueue(record);
            var count = System.Threading.Interlocked.Increment(ref _alarmLogBufferCount);

            // 如果缓冲区已满，立即触发刷新（异步，不阻塞）
            if (count >= _settings.BatchInsertSize)
            {
                _ = Task.Run(async () => await FlushAlarmLogBufferAsync());
            }
        }

        /// <summary>
        /// 保存单条报警记录
        /// </summary>
        private async Task SaveSingleAlarmLogAsync(string message, string? deviceId = null, string? alarmType = null, string? level = null, decimal? value = null, decimal? threshold = null)
        {
            await _connectionManager.ExecuteWithHealthCheckAsync(async connection =>
            {
                if (_settings.EnableTransaction)
                {
                    using var transaction = connection.BeginTransaction();
                    try
                    {
                        await InsertAlarmLogAsync(connection, transaction, message, deviceId, alarmType, level, value, threshold);
                        transaction.Commit();
                    }
                    catch
                    {
                        transaction.Rollback();
                        throw;
                    }
                }
                else
                {
                    await InsertAlarmLogAsync(connection, null, message, deviceId, alarmType, level, value, threshold);
                }
                return 0;
            });
        }

        /// <summary>
        /// 数据校验
        /// </summary>
        public ValidationResult ValidateSensorData(decimal temperature, decimal humidity)
        {
            if (!_settings.Validation.Enabled)
                return new ValidationResult { IsValid = true };

            var errors = new List<string>();

            if (temperature < _settings.Validation.TemperatureMin || temperature > _settings.Validation.TemperatureMax)
            {
                errors.Add($"温度值 {temperature} 超出有效范围 [{_settings.Validation.TemperatureMin}, {_settings.Validation.TemperatureMax}]");
            }

            if (humidity < _settings.Validation.HumidityMin || humidity > _settings.Validation.HumidityMax)
            {
                errors.Add($"湿度值 {humidity} 超出有效范围 [{_settings.Validation.HumidityMin}, {_settings.Validation.HumidityMax}]");
            }

            return new ValidationResult
            {
                IsValid = errors.Count == 0,
                ErrorMessage = errors.Count > 0 ? string.Join("; ", errors) : null
            };
        }

        /// <summary>
        /// 刷新传感器数据缓冲区
        /// </summary>
        public async Task FlushSensorDataBufferAsync()
        {
            if (!await _flushLock.WaitAsync(100))
            {
                _logger.Info("刷新操作正在进行中，跳过本次刷新");
                return;
            }

            try
            {
                // 从 ConcurrentQueue 中取出所有数据（原子操作）
                List<SensorDataRecord> recordsToInsert = new List<SensorDataRecord>();
                while (_sensorDataBuffer.TryDequeue(out var record))
                {
                    recordsToInsert.Add(record);
                }

                // 重置计数器
                lock (_sensorBufferCountLock)
                {
                    System.Threading.Interlocked.Exchange(ref _sensorDataBufferCount, 0);
                }

                if (recordsToInsert.Count == 0)
                    return;

                await _connectionManager.ExecuteWithHealthCheckAsync(async connection =>
                {
                    if (_settings.EnableTransaction)
                    {
                        using var transaction = connection.BeginTransaction();
                        try
                        {
                            await BatchInsertSensorDataAsync(connection, transaction, recordsToInsert);
                            transaction.Commit();
                            _logger.Info($"批量插入 {recordsToInsert.Count} 条传感器数据成功");
                        }
                        catch (Exception ex)
                        {
                            transaction.Rollback();
                            _logger.Error($"批量插入传感器数据失败，已回滚: {ex.Message}", ex);
                            throw;
                        }
                    }
                    else
                    {
                        await BatchInsertSensorDataAsync(connection, null, recordsToInsert);
                        _logger.Info($"批量插入 {recordsToInsert.Count} 条传感器数据成功");
                    }
                    return 0;
                });
            }
            catch (Exception ex)
            {
                _logger.Error($"刷新传感器数据缓冲区失败: {ex.Message}", ex);
            }
            finally
            {
                _flushLock.Release();
            }
        }

        /// <summary>
        /// 刷新报警记录缓冲区
        /// </summary>
        public async Task FlushAlarmLogBufferAsync()
        {
            if (!await _flushLock.WaitAsync(100))
            {
                _logger.Info("刷新操作正在进行中，跳过本次刷新");
                return;
            }

            try
            {
                // 从 ConcurrentQueue 中取出所有数据（原子操作）
                List<AlarmLogRecord> recordsToInsert = new List<AlarmLogRecord>();
                while (_alarmLogBuffer.TryDequeue(out var record))
                {
                    recordsToInsert.Add(record);
                }

                // 重置计数器
                lock (_alarmBufferCountLock)
                {
                    System.Threading.Interlocked.Exchange(ref _alarmLogBufferCount, 0);
                }

                if (recordsToInsert.Count == 0)
                    return;

                await _connectionManager.ExecuteWithHealthCheckAsync(async connection =>
                {
                    if (_settings.EnableTransaction)
                    {
                        using var transaction = connection.BeginTransaction();
                        try
                        {
                            await BatchInsertAlarmLogAsync(connection, transaction, recordsToInsert);
                            transaction.Commit();
                            _logger.Info($"批量插入 {recordsToInsert.Count} 条报警记录成功");
                        }
                        catch (Exception ex)
                        {
                            transaction.Rollback();
                            _logger.Error($"批量插入报警记录失败，已回滚: {ex.Message}", ex);
                            throw;
                        }
                    }
                    else
                    {
                        await BatchInsertAlarmLogAsync(connection, null, recordsToInsert);
                        _logger.Info($"批量插入 {recordsToInsert.Count} 条报警记录成功");
                    }
                    return 0;
                });
            }
            catch (Exception ex)
            {
                _logger.Error($"刷新报警记录缓冲区失败: {ex.Message}", ex);
            }
            finally
            {
                _flushLock.Release();
            }
        }

        /// <summary>
        /// 启动刷新定时器
        /// </summary>
        private void StartFlushTimer()
        {
            _flushTimer = new Timer(async _ =>
            {
                try
                {
                    await FlushSensorDataBufferAsync();
                    await FlushAlarmLogBufferAsync();
                }
                catch (Exception ex)
                {
                    _logger.Error($"定时刷新缓冲区失败: {ex.Message}", ex);
                }
            }, null, TimeSpan.FromSeconds(_settings.BatchInsertFlushIntervalSeconds),
                TimeSpan.FromSeconds(_settings.BatchInsertFlushIntervalSeconds));
        }

        /// <summary>
        /// 插入单条传感器数据
        /// </summary>
        private async Task InsertSensorDataAsync(SqlConnection connection, SqlTransaction? transaction, decimal temperature, decimal humidity, string? deviceId = null, string? rawData = null, string? qualityFlag = null)
        {
            const string sql = @"
                INSERT INTO SensorData (DeviceId, Temperature, Humidity, Timestamp, RawData, QualityFlag)
                VALUES (@DeviceId, @Temperature, @Humidity, @Timestamp, @RawData, @QualityFlag)";

            using var cmd = new SqlCommand(sql, connection, transaction);
            cmd.Parameters.AddWithValue("@Temperature", temperature);
            cmd.Parameters.AddWithValue("@Humidity", humidity);
            cmd.Parameters.AddWithValue("@Timestamp", DateTime.Now);
            
            // 处理可空字段
            cmd.Parameters.AddWithValue("@DeviceId", (object?)deviceId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@RawData", (object?)rawData ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@QualityFlag", (object?)qualityFlag ?? DBNull.Value);
            
            await cmd.ExecuteNonQueryAsync();
        }

        /// <summary>
        /// 批量插入传感器数据（使用 Table-Valued Parameters）
        /// </summary>
        private async Task BatchInsertSensorDataAsync(SqlConnection connection, SqlTransaction? transaction, List<SensorDataRecord> records)
        {
            if (records == null || records.Count == 0)
                return;

            // 创建 DataTable 作为 Table-Valued Parameter
            var dataTable = new DataTable();
            dataTable.Columns.Add("DeviceId", typeof(string));
            dataTable.Columns.Add("Temperature", typeof(decimal));
            dataTable.Columns.Add("Humidity", typeof(decimal));
            dataTable.Columns.Add("Timestamp", typeof(DateTime));
            dataTable.Columns.Add("RawData", typeof(string));
            dataTable.Columns.Add("QualityFlag", typeof(string));

            // 填充数据
            foreach (var record in records)
            {
                dataTable.Rows.Add(
                    record.DeviceId ?? (object)DBNull.Value,
                    record.Temperature,
                    record.Humidity,
                    record.Timestamp,
                    record.RawData ?? (object)DBNull.Value,
                    record.QualityFlag ?? (object)DBNull.Value);
            }

            // 使用存储过程和 Table-Valued Parameter 进行批量插入
            using var cmd = new SqlCommand("sp_BatchInsertSensorData", connection, transaction)
            {
                CommandType = System.Data.CommandType.StoredProcedure,
                CommandTimeout = 30 // 批量插入使用30秒超时
            };
            
            var tvpParam = cmd.Parameters.AddWithValue("@Data", dataTable);
            tvpParam.SqlDbType = System.Data.SqlDbType.Structured;
            tvpParam.TypeName = "dbo.SensorDataTableType";

            await cmd.ExecuteNonQueryAsync();
        }

        /// <summary>
        /// 插入单条报警记录
        /// </summary>
        private async Task InsertAlarmLogAsync(SqlConnection connection, SqlTransaction? transaction, string message, string? deviceId = null, string? alarmType = null, string? level = null, decimal? value = null, decimal? threshold = null)
        {
            const string sql = @"
                INSERT INTO AlarmLog (DeviceId, Message, Time, AlarmType, Level, Value, Threshold)
                VALUES (@DeviceId, @Message, @Time, @AlarmType, @Level, @Value, @Threshold)";

            using var cmd = new SqlCommand(sql, connection, transaction);
            cmd.Parameters.AddWithValue("@Message", message ?? string.Empty);
            cmd.Parameters.AddWithValue("@Time", DateTime.Now);
            
            // 处理可空字段
            cmd.Parameters.AddWithValue("@DeviceId", (object?)deviceId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@AlarmType", (object?)alarmType ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@Level", (object?)level ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@Value", (object?)value ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@Threshold", (object?)threshold ?? DBNull.Value);
            
            await cmd.ExecuteNonQueryAsync();
        }

        /// <summary>
        /// 批量插入报警记录（使用 Table-Valued Parameters）
        /// </summary>
        private async Task BatchInsertAlarmLogAsync(SqlConnection connection, SqlTransaction? transaction, List<AlarmLogRecord> records)
        {
            if (records == null || records.Count == 0)
                return;

            // 创建 DataTable 作为 Table-Valued Parameter
            var dataTable = new DataTable();
            dataTable.Columns.Add("DeviceId", typeof(string));
            dataTable.Columns.Add("Message", typeof(string));
            dataTable.Columns.Add("Time", typeof(DateTime));
            dataTable.Columns.Add("AlarmType", typeof(string));
            dataTable.Columns.Add("Level", typeof(string));
            dataTable.Columns.Add("Value", typeof(decimal));
            dataTable.Columns.Add("Threshold", typeof(decimal));

            // 填充数据
            foreach (var record in records)
            {
                dataTable.Rows.Add(
                    record.DeviceId ?? (object)DBNull.Value,
                    record.Message,
                    record.Time,
                    record.AlarmType ?? (object)DBNull.Value,
                    record.Level ?? (object)DBNull.Value,
                    record.Value ?? (object)DBNull.Value,
                    record.Threshold ?? (object)DBNull.Value);
            }

            // 使用存储过程和 Table-Valued Parameter 进行批量插入
            using var cmd = new SqlCommand("sp_BatchInsertAlarmLog", connection, transaction)
            {
                CommandType = System.Data.CommandType.StoredProcedure,
                CommandTimeout = 30 // 批量插入使用30秒超时
            };
            
            var tvpParam = cmd.Parameters.AddWithValue("@Data", dataTable);
            tvpParam.SqlDbType = System.Data.SqlDbType.Structured;
            tvpParam.TypeName = "dbo.AlarmLogTableType";

            await cmd.ExecuteNonQueryAsync();
        }

        public void Dispose()
        {
            if (_isDisposed)
                return;

            _isDisposed = true;

            try
            {
                // 停止定时器
                _flushTimer?.Dispose();
                _flushTimer = null;
                _backupTimer?.Dispose();
                _backupTimer = null;

                // 刷新所有缓冲区
                try
                {
                    FlushSensorDataBufferAsync().GetAwaiter().GetResult();
                    FlushAlarmLogBufferAsync().GetAwaiter().GetResult();
                }
                catch (Exception ex)
                {
                    _logger.Warning($"释放时刷新缓冲区失败: {ex.Message}");
                }

                // 清空缓冲区（ConcurrentQueue清空）
                while (_sensorDataBuffer.TryDequeue(out _)) { }
                while (_alarmLogBuffer.TryDequeue(out _)) { }
            }
            finally
            {
                // 确保释放锁
                _flushLock?.Dispose();
            }
        }

        #region 数据备份和恢复

        private Timer? _backupTimer;

        /// <summary>
        /// 启动自动备份定时器
        /// </summary>
        public void StartAutoBackup()
        {
            if (!_settings.Backup.Enabled)
            {
                _logger.Info("自动备份未启用");
                return;
            }

            // 确保备份目录存在
            if (!Directory.Exists(_settings.Backup.BackupDirectory))
            {
                Directory.CreateDirectory(_settings.Backup.BackupDirectory);
                _logger.Info($"已创建备份目录: {_settings.Backup.BackupDirectory}");
            }

            _backupTimer = new Timer(async _ =>
            {
                try
                {
                    await CreateBackupAsync();
                }
                catch (Exception ex)
                {
                    _logger.Error($"自动备份失败: {ex.Message}", ex);
                }
            }, null, TimeSpan.FromHours(_settings.Backup.BackupIntervalHours),
                TimeSpan.FromHours(_settings.Backup.BackupIntervalHours));

            _logger.Info($"自动备份已启动，间隔: {_settings.Backup.BackupIntervalHours} 小时");
        }

        /// <summary>
        /// 创建数据备份
        /// </summary>
        public async Task<string> CreateBackupAsync()
        {
            if (_settings.Backup.BackupFormat.ToUpper() == "BAK")
            {
                return await CreateDatabaseBackupAsync();
            }
            else
            {
                return await CreateCsvBackupAsync();
            }
        }

        /// <summary>
        /// 创建数据库备份（BAK格式）
        /// </summary>
        private async Task<string> CreateDatabaseBackupAsync()
        {
            var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var backupFileName = $"TemperatureHumidityMonitor_{timestamp}.bak";
            var backupPath = Path.Combine(_settings.Backup.BackupDirectory, backupFileName);

            await _connectionManager.ExecuteWithHealthCheckAsync(async connection =>
            {
                var sql = $@"
                    BACKUP DATABASE [{connection.Database}] 
                    TO DISK = '{backupPath.Replace("'", "''")}'
                    WITH FORMAT, COMPRESSION, CHECKSUM";

                using var cmd = new SqlCommand(sql, connection)
                {
                    CommandTimeout = 300 // 5分钟超时
                };
                await cmd.ExecuteNonQueryAsync();
                return 0;
            });

            // 清理旧备份
            CleanupOldBackups();

            _logger.Info($"数据库备份创建成功: {backupPath}");
            return backupPath;
        }

        /// <summary>
        /// 创建CSV格式备份
        /// </summary>
        private async Task<string> CreateCsvBackupAsync()
        {
            var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var backupFileName = $"TemperatureHumidityMonitor_{timestamp}.zip";
            var backupPath = Path.Combine(_settings.Backup.BackupDirectory, backupFileName);

            // 导出传感器数据
            var sensorDataFile = Path.Combine(_settings.Backup.BackupDirectory, $"SensorData_{timestamp}.csv");
            await ExportSensorDataToCsvAsync(sensorDataFile);

            // 导出报警记录
            var alarmLogFile = Path.Combine(_settings.Backup.BackupDirectory, $"AlarmLog_{timestamp}.csv");
            await ExportAlarmLogToCsvAsync(alarmLogFile);

            // TODO: 如果需要，可以压缩成ZIP文件

            _logger.Info($"CSV备份创建成功: {backupPath}");
            return backupPath;
        }

        /// <summary>
        /// 导出传感器数据到CSV
        /// </summary>
        private async Task ExportSensorDataToCsvAsync(string filePath)
        {
            await _connectionManager.ExecuteWithHealthCheckAsync(async connection =>
            {
                const string sql = "SELECT Id, Temperature, Humidity, Timestamp FROM SensorData ORDER BY Timestamp";
                
                using var cmd = new SqlCommand(sql, connection);
                using var reader = await cmd.ExecuteReaderAsync();

                var csv = new StringBuilder();
                csv.AppendLine("Id,Temperature,Humidity,Timestamp");

                while (await reader.ReadAsync())
                {
                    var timestampText = reader.GetDateTime(3).ToString("yyyy-MM-dd HH:mm:ss");
                    csv.AppendLine($"{reader.GetInt32(0)},{reader.GetDecimal(1)},{reader.GetDecimal(2)},'{timestampText}");
                }

                await File.WriteAllTextAsync(filePath, csv.ToString(), Encoding.UTF8);
                return 0;
            });
        }

        /// <summary>
        /// 导出报警记录到CSV
        /// </summary>
        private async Task ExportAlarmLogToCsvAsync(string filePath)
        {
            await _connectionManager.ExecuteWithHealthCheckAsync(async connection =>
            {
                const string sql = "SELECT Id, Message, Time FROM AlarmLog ORDER BY Time";
                
                using var cmd = new SqlCommand(sql, connection);
                using var reader = await cmd.ExecuteReaderAsync();

                var csv = new StringBuilder();
                csv.AppendLine("Id,Message,Time");

                while (await reader.ReadAsync())
                {
                    var message = reader.GetString(1).Replace("\"", "\"\"");
                    var timeText = reader.GetDateTime(2).ToString("yyyy-MM-dd HH:mm:ss");
                    csv.AppendLine($"{reader.GetInt32(0)},\"{message}\",'{timeText}");
                }

                await File.WriteAllTextAsync(filePath, csv.ToString(), Encoding.UTF8);
                return 0;
            });
        }

        /// <summary>
        /// 清理旧备份
        /// </summary>
        private void CleanupOldBackups()
        {
            try
            {
                var backupFiles = Directory.GetFiles(_settings.Backup.BackupDirectory, "*.*")
                    .Where(f => f.EndsWith(".bak") || f.EndsWith(".zip"))
                    .OrderByDescending(f => File.GetCreationTime(f))
                    .ToList();

                if (backupFiles.Count > _settings.Backup.RetentionCount)
                {
                    var filesToDelete = backupFiles.Skip(_settings.Backup.RetentionCount);
                    foreach (var file in filesToDelete)
                    {
                        try
                        {
                            File.Delete(file);
                            _logger.Info($"已删除旧备份: {file}");
                        }
                        catch (Exception ex)
                        {
                            _logger.Warning($"删除旧备份失败: {file}, 错误: {ex.Message}");
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.Warning($"清理旧备份失败: {ex.Message}");
            }
        }

        /// <summary>
        /// 恢复数据库备份
        /// </summary>
        public async Task RestoreDatabaseAsync(string backupPath)
        {
            if (!File.Exists(backupPath))
            {
                throw new FileNotFoundException($"备份文件不存在: {backupPath}");
            }

            await _connectionManager.ExecuteWithHealthCheckAsync(async connection =>
            {
                // 设置为单用户模式
                var setSingleUserSql = $@"
                    ALTER DATABASE [{connection.Database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE";

                using var singleUserCmd = new SqlCommand(setSingleUserSql, connection);
                await singleUserCmd.ExecuteNonQueryAsync();

                try
                {
                    // 恢复数据库
                    var restoreSql = $@"
                        RESTORE DATABASE [{connection.Database}] 
                        FROM DISK = '{backupPath.Replace("'", "''")}'
                        WITH REPLACE, RECOVERY";

                    using var restoreCmd = new SqlCommand(restoreSql, connection)
                    {
                        CommandTimeout = 300
                    };
                    await restoreCmd.ExecuteNonQueryAsync();
                }
                finally
                {
                    // 恢复多用户模式
                    var setMultiUserSql = $@"
                        ALTER DATABASE [{connection.Database}] SET MULTI_USER";

                    using var multiUserCmd = new SqlCommand(setMultiUserSql, connection);
                    await multiUserCmd.ExecuteNonQueryAsync();
                }

                return 0;
            });

            _logger.Info($"数据库恢复成功: {backupPath}");
        }

        #endregion
    }
}
