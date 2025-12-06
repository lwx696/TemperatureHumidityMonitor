using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using TemperatureHumidityMonitor.Services;

namespace TemperatureHumidityMonitor.Models
{
    /// <summary>
    /// SQL Server 数据库服务实现
    /// </summary>
    public class DatabaseService : IDatabaseService
    {
        private readonly string _baseConnectionString;
        private readonly ConnectionPoolSettings _poolSettings;
        private readonly DataIntegritySettings? _dataIntegritySettings;
        private readonly DataArchiveSettings? _dataArchiveSettings;
        private readonly ILoggerService _logger;
        private DatabaseConnectionManager? _connectionManager;
        private DataIntegrityService? _dataIntegrityService;
        private DataArchiveService? _dataArchiveService;
        private AlarmRuleService? _alarmRuleService;
        private AlarmRulePresetService? _alarmRulePresetService;
        private bool _isInitialized;
        private readonly object _initLock = new();

        public DatabaseService(string connectionString, ILoggerService logger, ConnectionPoolSettings? poolSettings = null, DataIntegritySettings? dataIntegritySettings = null, DataArchiveSettings? dataArchiveSettings = null)
        {
            _baseConnectionString = connectionString ?? throw new ArgumentNullException(nameof(connectionString));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _poolSettings = poolSettings ?? new ConnectionPoolSettings();
            _dataIntegritySettings = dataIntegritySettings ?? new DataIntegritySettings();
            _dataArchiveSettings = dataArchiveSettings ?? new DataArchiveSettings();
            
            // 初始化连接管理器
            _connectionManager = new DatabaseConnectionManager(_baseConnectionString, _poolSettings, _logger);
            
            // 初始化数据完整性服务
            if (_dataIntegritySettings != null)
            {
                _dataIntegrityService = new DataIntegrityService(_connectionManager, _dataIntegritySettings, _logger);
            }
            
            // 初始化数据归档服务（延迟到数据库初始化后）
            
            // 如果使用 AttachDbFilename，确保目录存在
            EnsureDatabaseDirectoryExists();
        }

        private void EnsureDatabaseDirectoryExists()
        {
            try
            {
                // 确保数据库目录存在（用于 SQL 脚本和备份等）
                const string dbDirectory = @"C:\DB\THMDB";
                if (!Directory.Exists(dbDirectory))
                {
                    Directory.CreateDirectory(dbDirectory);
                    _logger.Info($"已创建数据库目录: {dbDirectory}");
                }
            }
            catch (Exception ex)
            {
                _logger.Warning($"检查数据库目录时出错: {ex.Message}");
                // 不抛出异常，让后续连接尝试处理
            }
        }

        public async Task InitializeDatabaseAsync()
        {
            if (_isInitialized)
                return;

            lock (_initLock)
            {
                if (_isInitialized)
                    return;
            }

            try
            {
                var builder = new SqlConnectionStringBuilder(_baseConnectionString);
                var databaseName = builder.InitialCatalog ?? "TemperatureHumidityMonitor";
                var hasAttachDbFilename = !string.IsNullOrEmpty(builder.AttachDBFilename);
                
                _logger.Info($"开始初始化数据库: {databaseName}, AttachDbFilename: {hasAttachDbFilename}");
                
                // 如果使用 AttachDbFilename，确保数据库文件所在目录存在
                if (hasAttachDbFilename)
                {
                    var dbFilePath = builder.AttachDBFilename;
                    if (!string.IsNullOrEmpty(dbFilePath))
                    {
                        var directory = Path.GetDirectoryName(dbFilePath);
                        if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                        {
                            Directory.CreateDirectory(directory);
                            _logger.Info($"已创建数据库目录: {directory}");
                        }
                        
                        // 如果数据库文件不存在，需要先连接到 master 创建数据库
                        if (!File.Exists(dbFilePath))
                        {
                            _logger.Info($"数据库文件不存在，将创建新数据库: {dbFilePath}");
                            
                            // 构建连接到 master 数据库的连接字符串
                            var masterBuilder = new SqlConnectionStringBuilder(_baseConnectionString)
                            {
                                InitialCatalog = "master",
                                AttachDBFilename = "" // 移除 AttachDBFilename 以连接到 master
                            };
                            var masterConnectionString = masterBuilder.ConnectionString;
                            
                            try
                            {
                                // 设置连接超时（10秒）
                                var masterBuilderWithTimeout = new SqlConnectionStringBuilder(masterConnectionString)
                                {
                                    ConnectTimeout = 10
                                };
                                
                                await using var masterConnection = new SqlConnection(masterBuilderWithTimeout.ConnectionString);
                                
                                _logger.Info($"正在连接到 master 数据库: {masterBuilderWithTimeout.DataSource}...");
                                await masterConnection.OpenAsync();
                                _logger.Info("已成功连接到 master 数据库");
                                
                                // 检查数据库是否已在服务器上存在（避免重复创建）
                                var checkDbExistsSql = $@"
                                    SELECT COUNT(*) FROM sys.databases WHERE name = '{databaseName}'";
                                
                                await using var checkCmd = new SqlCommand(checkDbExistsSql, masterConnection);
                                var exists = (int)await checkCmd.ExecuteScalarAsync() > 0;
                                
                                if (!exists)
                                {
                                    // 检查日志文件路径
                                    var logFilePath = Path.Combine(
                                        Path.GetDirectoryName(dbFilePath) ?? @"C:\DB\THMDB",
                                        Path.GetFileNameWithoutExtension(dbFilePath) + "_Log.ldf");
                                    
                                    // 如果日志文件已存在但数据库文件不存在，可能是异常情况，记录警告
                                    if (File.Exists(logFilePath))
                                    {
                                        _logger.Warning($"发现孤立的日志文件: {logFilePath}，将重新创建数据库文件");
                                    }
                                    
                                    // 创建数据库（指定文件路径）
                                    var createDbSql = $@"
                                        IF NOT EXISTS (SELECT name FROM sys.databases WHERE name = '{databaseName}')
                                        BEGIN
                                            CREATE DATABASE [{databaseName}]
                                            ON 
                                            ( 
                                                NAME = '{databaseName}_Data',
                                                FILENAME = '{dbFilePath.Replace("'", "''")}',
                                                SIZE = 10MB,
                                                MAXSIZE = UNLIMITED,
                                                FILEGROWTH = 5MB
                                            )
                                            LOG ON 
                                            ( 
                                                NAME = '{databaseName}_Log',
                                                FILENAME = '{logFilePath.Replace("'", "''")}',
                                                SIZE = 5MB,
                                                MAXSIZE = UNLIMITED,
                                                FILEGROWTH = 5MB
                                            );
                                        END";
                                    
                                    _logger.Info($"执行创建数据库命令...");
                                    await using var createCmd = new SqlCommand(createDbSql, masterConnection);
                                    await createCmd.ExecuteNonQueryAsync();
                                    
                                    // 再次检查文件是否创建成功
                                    if (File.Exists(dbFilePath))
                                    {
                                        _logger.Info($"数据库创建成功: {databaseName}，文件路径: {dbFilePath}");
                                    }
                                    else
                                    {
                                        _logger.Warning($"数据库创建命令执行完成，但文件可能尚未创建: {dbFilePath}");
                                    }
                                }
                                else
                                {
                                    _logger.Info($"数据库已存在于服务器上: {databaseName}，跳过创建");
                                }
                            }
                            catch (SqlException sqlEx)
                            {
                                _logger.Error($"SQL Server 连接错误: {sqlEx.Message}", sqlEx);
                                _logger.Error($"错误编号: {sqlEx.Number}, 服务器: {sqlEx.Server}");
                                throw new Exception($"无法连接到 SQL Server 实例 '{masterBuilder.DataSource}'。请检查:\n1. SQL Server 服务是否运行\n2. 实例名称是否正确\n3. 网络连接是否正常\n\n原始错误: {sqlEx.Message}", sqlEx);
                            }
                            catch (Exception ex)
                            {
                                _logger.Error($"创建数据库时出错: {ex.Message}", ex);
                                throw;
                            }
                        }
                        else
                        {
                            _logger.Info($"数据库文件已存在: {dbFilePath}，将直接使用现有数据库");
                        }
                    }
                }
                else
                {
                    // 如果不使用 AttachDbFilename，检查数据库是否存在，不存在则创建
                    var masterBuilder = new SqlConnectionStringBuilder(_baseConnectionString)
                    {
                        InitialCatalog = "master"
                    };
                    var masterConnectionString = masterBuilder.ConnectionString;
                    
                    try
                    {
                        await using var masterConnection = new SqlConnection(masterConnectionString);
                        await masterConnection.OpenAsync();
                        _logger.Info("已连接到 master 数据库");
                        
                        var checkDbSql = $@"
                            IF NOT EXISTS (SELECT name FROM sys.databases WHERE name = '{databaseName}')
                            BEGIN
                                CREATE DATABASE [{databaseName}];
                            END";
                        
                        await using var cmd = new SqlCommand(checkDbSql, masterConnection);
                        await cmd.ExecuteNonQueryAsync();
                        _logger.Info("数据库检查/创建完成");
                    }
                    catch (Exception ex)
                    {
                        _logger.Warning($"检查/创建数据库时出错（可能已存在）: {ex.Message}");
                        // 继续执行，尝试连接到现有数据库
                    }
                }

                // 连接到目标数据库并执行初始化操作
                _logger.Info($"正在连接到数据库: {databaseName}");
                
                if (_connectionManager == null)
                    throw new InvalidOperationException("连接管理器未初始化");
                
                // 使用连接管理器的健康检查方法进行所有初始化操作
                await _connectionManager.ExecuteWithHealthCheckAsync(async connection =>
                {
                    // 连接管理器创建的连接已经是打开的，验证连接状态即可
                    if (connection.State != System.Data.ConnectionState.Open)
                    {
                        _logger.Warning($"连接状态异常: {connection.State}");
                        throw new InvalidOperationException($"数据库连接状态异常: {connection.State}");
                    }
                    _logger.Info("数据库连接成功");

                    // 创建 SensorData 表（幂等操作：仅当表不存在时创建）
                    _logger.Info("检查 SensorData 表是否存在...");
                    var createSensorDataTable = @"
                        IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[SensorData]') AND type in (N'U'))
                        BEGIN
                            CREATE TABLE [dbo].[SensorData] (
                                [Id] INT IDENTITY(1,1) PRIMARY KEY,
                                [Temperature] DECIMAL(5,2) NOT NULL,
                                [Humidity] DECIMAL(5,2) NOT NULL,
                                [Timestamp] DATETIME2 NOT NULL DEFAULT GETDATE()
                            );
                            PRINT 'SensorData 表创建成功';
                        END
                        ELSE
                        BEGIN
                            PRINT 'SensorData 表已存在，跳过创建';
                        END";

                    using (var cmd = new SqlCommand(createSensorDataTable, connection))
                    {
                        cmd.CommandTimeout = _poolSettings.CommandTimeout;
                        await cmd.ExecuteNonQueryAsync();
                    }
                    _logger.Info("SensorData 表检查完成");

                    // 创建 AlarmLog 表（幂等操作：仅当表不存在时创建）
                    _logger.Info("检查 AlarmLog 表是否存在...");
                    var createAlarmLogTable = @"
                        IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[AlarmLog]') AND type in (N'U'))
                        BEGIN
                            CREATE TABLE [dbo].[AlarmLog] (
                                [Id] INT IDENTITY(1,1) PRIMARY KEY,
                                [Message] NVARCHAR(255) NOT NULL,
                                [Time] DATETIME2 NOT NULL DEFAULT GETDATE()
                            );
                            PRINT 'AlarmLog 表创建成功';
                        END
                        ELSE
                        BEGIN
                            PRINT 'AlarmLog 表已存在，跳过创建';
                        END";

                    using (var cmd = new SqlCommand(createAlarmLogTable, connection))
                    {
                        cmd.CommandTimeout = _poolSettings.CommandTimeout;
                        await cmd.ExecuteNonQueryAsync();
                    }
                    _logger.Info("AlarmLog 表检查完成");

                    // 创建索引（幂等操作：仅当索引不存在时创建）
                    _logger.Info("检查索引是否存在...");
                    var createIndex = @"
                        IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name='IX_SensorData_Timestamp' AND object_id = OBJECT_ID('[dbo].[SensorData]'))
                        BEGIN
                            CREATE NONCLUSTERED INDEX [IX_SensorData_Timestamp] ON [dbo].[SensorData]([Timestamp] DESC);
                            PRINT 'IX_SensorData_Timestamp 索引创建成功';
                        END
                        ELSE
                        BEGIN
                            PRINT 'IX_SensorData_Timestamp 索引已存在，跳过创建';
                        END
                        
                        IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name='IX_AlarmLog_Time' AND object_id = OBJECT_ID('[dbo].[AlarmLog]'))
                        BEGIN
                            CREATE NONCLUSTERED INDEX [IX_AlarmLog_Time] ON [dbo].[AlarmLog]([Time] DESC);
                            PRINT 'IX_AlarmLog_Time 索引创建成功';
                        END
                        ELSE
                        BEGIN
                            PRINT 'IX_AlarmLog_Time 索引已存在，跳过创建';
                        END";

                    using (var cmd = new SqlCommand(createIndex, connection))
                    {
                        cmd.CommandTimeout = _poolSettings.CommandTimeout;
                        await cmd.ExecuteNonQueryAsync();
                    }
                    _logger.Info("索引检查完成");
                    
                    // 执行数据库迁移（扩展表结构、创建新表、优化索引）
                    var migrationService = new TemperatureHumidityMonitor.Services.DatabaseMigrationService(_connectionManager, _poolSettings, _logger);
                    await migrationService.MigrateDatabaseAsync();
                    
                    return 0; // 返回值不重要
                });

                lock (_initLock)
                {
                    _isInitialized = true;
                    
                    // 数据库初始化后，启动归档服务
                    if (_dataArchiveSettings != null && _dataArchiveSettings.Enabled && _connectionManager != null)
                    {
                        _dataArchiveService = new TemperatureHumidityMonitor.Services.DataArchiveService(_connectionManager, _dataArchiveSettings, _logger);
                        _logger.Info("数据归档服务已启动");
                    }
                }

                _logger.Info("数据库初始化成功完成");
                
                // 初始化报警规则服务
                if (_connectionManager != null)
                {
                    _alarmRuleService = new AlarmRuleService(_connectionManager, _logger);
                    _logger.Info("报警规则服务已初始化");
                    
                    // 初始化报警规则预设服务
                    _alarmRulePresetService = new AlarmRulePresetService(_connectionManager, _poolSettings, _logger);
                    _logger.Info("报警规则预设服务已初始化");
                }
            }
            catch (Exception ex)
            {
                _logger.Error($"数据库初始化失败: {ex.Message}", ex);
                _logger.Error($"连接字符串: {_baseConnectionString.Replace("Integrated Security=true;", "").Replace("Password=***;", "")}");
                throw;
            }
        }

        /// <summary>
        /// 获取报警规则服务实例
        /// </summary>
        public AlarmRuleService? GetAlarmRuleService()
        {
            if (!_isInitialized)
            {
                _logger.Warning("数据库未初始化，无法获取报警规则服务");
                return null;
            }
            return _alarmRuleService;
        }

        public AlarmRulePresetService? GetAlarmRulePresetService()
        {
            if (!_isInitialized)
            {
                _logger.Warning("数据库未初始化，无法获取报警规则预设服务");
                return null;
            }
            return _alarmRulePresetService;
        }

        public async Task SaveSensorDataAsync(decimal temperature, decimal humidity, string? deviceId = null, string? rawData = null, string? qualityFlag = null)
        {
            try
            {
                if (!_isInitialized)
                {
                    await InitializeDatabaseAsync();
                }

                // 使用数据完整性服务保存数据（如果已启用）
                if (_dataIntegrityService != null)
                {
                    await _dataIntegrityService.SaveSensorDataAsync(temperature, humidity, deviceId, rawData, qualityFlag);
                    return;
                }

                // 回退到传统方式
                if (_connectionManager == null)
                    throw new InvalidOperationException("连接管理器未初始化");

                await _connectionManager.ExecuteWithHealthCheckAsync(async connection =>
                {
                    const string sql = @"
                        INSERT INTO SensorData (DeviceId, Temperature, Humidity, Timestamp, RawData, QualityFlag)
                        VALUES (@DeviceId, @Temperature, @Humidity, @Timestamp, @RawData, @QualityFlag)";

                    using var cmd = new SqlCommand(sql, connection)
                    {
                        CommandTimeout = _poolSettings.CommandTimeout
                    };
                    cmd.Parameters.AddWithValue("@Temperature", temperature);
                    cmd.Parameters.AddWithValue("@Humidity", humidity);
                    cmd.Parameters.AddWithValue("@Timestamp", DateTime.Now);
                    cmd.Parameters.AddWithValue("@DeviceId", (object?)deviceId ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@RawData", (object?)rawData ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@QualityFlag", (object?)qualityFlag ?? DBNull.Value);

                    await cmd.ExecuteNonQueryAsync();
                    return 0; // 返回值不重要
                });
            }
            catch (Exception ex)
            {
                _logger.Error($"保存传感器数据失败: {ex.Message}");
                // 不抛出异常，避免影响主程序运行
            }
        }

        public async Task SaveAlarmLogAsync(string message, string? deviceId = null, string? alarmType = null, string? level = null, decimal? value = null, decimal? threshold = null)
        {
            try
            {
                if (!_isInitialized)
                {
                    await InitializeDatabaseAsync();
                }

                // 使用数据完整性服务保存数据（如果已启用）
                if (_dataIntegrityService != null)
                {
                    await _dataIntegrityService.SaveAlarmLogAsync(message, deviceId, alarmType, level, value, threshold);
                    return;
                }

                // 回退到传统方式
                if (_connectionManager == null)
                    throw new InvalidOperationException("连接管理器未初始化");

                await _connectionManager.ExecuteWithHealthCheckAsync(async connection =>
                {
                    const string sql = @"
                        INSERT INTO AlarmLog (DeviceId, Message, Time, AlarmType, Level, Value, Threshold)
                        VALUES (@DeviceId, @Message, @Time, @AlarmType, @Level, @Value, @Threshold)";

                    using var cmd = new SqlCommand(sql, connection)
                    {
                        CommandTimeout = _poolSettings.CommandTimeout
                    };
                    cmd.Parameters.AddWithValue("@Message", message ?? string.Empty);
                    cmd.Parameters.AddWithValue("@Time", DateTime.Now);
                    cmd.Parameters.AddWithValue("@DeviceId", (object?)deviceId ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@AlarmType", (object?)alarmType ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@Level", (object?)level ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@Value", (object?)value ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@Threshold", (object?)threshold ?? DBNull.Value);

                    await cmd.ExecuteNonQueryAsync();
                    return 0; // 返回值不重要
                });
            }
            catch (Exception ex)
            {
                _logger.Error($"保存报警记录失败: {ex.Message}");
                // 不抛出异常，避免影响主程序运行
            }
        }

        public async Task<List<SensorData>> QueryHistoryDataAsync(DateTime startDate, DateTime endDate)
        {
            var result = new List<SensorData>();

            try
            {
                if (!_isInitialized)
                {
                    await InitializeDatabaseAsync();
                }

                if (_connectionManager == null)
                    throw new InvalidOperationException("连接管理器未初始化");

                result = await _connectionManager.ExecuteWithHealthCheckAsync(async connection =>
                {
                    var queryResult = new List<SensorData>();
                    const string sql = @"
                        SELECT Id, DeviceId, Temperature, Humidity, Timestamp, RawData, QualityFlag
                        FROM SensorData
                        WHERE Timestamp >= @StartDate AND Timestamp <= @EndDate
                        ORDER BY Timestamp DESC";

                    using var cmd = new SqlCommand(sql, connection)
                    {
                        CommandTimeout = _poolSettings.CommandTimeout
                    };
                    cmd.Parameters.AddWithValue("@StartDate", startDate);
                    cmd.Parameters.AddWithValue("@EndDate", endDate);

                    using var reader = await cmd.ExecuteReaderAsync();
                    while (await reader.ReadAsync())
                    {
                        queryResult.Add(new SensorData
                        {
                            Id = reader.GetInt32(0),
                            DeviceId = reader.IsDBNull(1) ? null : reader.GetString(1),
                            Temperature = reader.GetDecimal(2),
                            Humidity = reader.GetDecimal(3),
                            Timestamp = reader.GetDateTime(4),
                            RawData = reader.IsDBNull(5) ? null : reader.GetString(5),
                            QualityFlag = reader.IsDBNull(6) ? null : reader.GetString(6)
                        });
                    }
                    return queryResult;
                });
            }
            catch (Exception ex)
            {
                _logger.Error($"查询历史数据失败: {ex.Message}");
                throw;
            }

            return result;
        }

        public async Task<List<AlarmRecord>> QueryAlarmHistoryAsync(DateTime startDate, DateTime endDate)
        {
            var result = new List<AlarmRecord>();

            try
            {
                if (!_isInitialized)
                {
                    await InitializeDatabaseAsync();
                }

                if (_connectionManager == null)
                    throw new InvalidOperationException("连接管理器未初始化");

                result = await _connectionManager.ExecuteWithHealthCheckAsync(async connection =>
                {
                    var queryResult = new List<AlarmRecord>();
                    const string sql = @"
                        SELECT Id, DeviceId, Time, AlarmType, Level, Message, Value, Threshold, IsAcknowledged, AcknowledgeTime, AcknowledgeUser
                        FROM AlarmLog
                        WHERE Time >= @StartDate AND Time <= @EndDate
                        ORDER BY Time DESC";

                    using var cmd = new SqlCommand(sql, connection)
                    {
                        CommandTimeout = _poolSettings.CommandTimeout
                    };
                    cmd.Parameters.AddWithValue("@StartDate", startDate);
                    cmd.Parameters.AddWithValue("@EndDate", endDate);

                    using var reader = await cmd.ExecuteReaderAsync();
                    while (await reader.ReadAsync())
                    {
                        queryResult.Add(new AlarmRecord
                        {
                            Id = reader.GetInt32(0),
                            DeviceId = reader.IsDBNull(1) ? null : reader.GetString(1),
                            Time = reader.GetDateTime(2),
                            AlarmType = reader.IsDBNull(3) ? null : reader.GetString(3),
                            Level = reader.IsDBNull(4) ? null : reader.GetString(4),
                            Message = reader.GetString(5),
                            Value = reader.IsDBNull(6) ? null : reader.GetDecimal(6),
                            Threshold = reader.IsDBNull(7) ? null : reader.GetDecimal(7),
                            IsAcknowledged = !reader.IsDBNull(8) && reader.GetBoolean(8),
                            AcknowledgeTime = reader.IsDBNull(9) ? null : reader.GetDateTime(9),
                            AcknowledgeUser = reader.IsDBNull(10) ? null : reader.GetString(10)
                        });
                    }
                    return queryResult;
                });
            }
            catch (Exception ex)
            {
                _logger.Error($"查询报警历史失败: {ex.Message}", ex);
                throw;
            }

            return result;
        }

        public async Task<PagedResult<SensorData>> QueryHistoryDataPagedAsync(DateTime startDate, DateTime endDate, int pageIndex, int pageSize, string? deviceId = null)
        {
            var result = new PagedResult<SensorData>
            {
                PageIndex = pageIndex,
                PageSize = pageSize,
                Data = new List<SensorData>()
            };

            try
            {
                if (!_isInitialized)
                {
                    await InitializeDatabaseAsync();
                }

                if (_connectionManager == null)
                    throw new InvalidOperationException("连接管理器未初始化");

                var stopwatch = System.Diagnostics.Stopwatch.StartNew();

                await _connectionManager.ExecuteWithHealthCheckAsync(async connection =>
                {
                    // 先查询总记录数
                    var countSql = @"
                        SELECT COUNT(*)
                        FROM SensorData
                        WHERE Timestamp >= @StartDate AND Timestamp <= @EndDate";
                    
                    // 如果指定了设备ID，添加过滤条件
                    if (!string.IsNullOrEmpty(deviceId))
                    {
                        countSql += " AND DeviceId = @DeviceId";
                    }

                    using (var countCmd = new SqlCommand(countSql, connection))
                    {
                        countCmd.CommandTimeout = _poolSettings.CommandTimeout;
                        countCmd.Parameters.AddWithValue("@StartDate", startDate);
                        countCmd.Parameters.AddWithValue("@EndDate", endDate);
                        if (!string.IsNullOrEmpty(deviceId))
                        {
                            countCmd.Parameters.AddWithValue("@DeviceId", deviceId);
                        }

                        var totalCount = Convert.ToInt32(await countCmd.ExecuteScalarAsync());
                        result.TotalCount = totalCount;
                    }

                    // 使用 OFFSET/FETCH 实现高效分页
                    var sql = @"
                        SELECT Id, DeviceId, Temperature, Humidity, Timestamp, RawData, QualityFlag
                        FROM SensorData
                        WHERE Timestamp >= @StartDate AND Timestamp <= @EndDate";
                    
                    // 如果指定了设备ID，添加过滤条件
                    if (!string.IsNullOrEmpty(deviceId))
                    {
                        sql += " AND DeviceId = @DeviceId";
                    }
                    
                    sql += @"
                        ORDER BY Timestamp DESC
                        OFFSET @Offset ROWS
                        FETCH NEXT @PageSize ROWS ONLY";

                    using var cmd = new SqlCommand(sql, connection)
                    {
                        CommandTimeout = _poolSettings.CommandTimeout
                    };
                    cmd.Parameters.AddWithValue("@StartDate", startDate);
                    cmd.Parameters.AddWithValue("@EndDate", endDate);
                    if (!string.IsNullOrEmpty(deviceId))
                    {
                        cmd.Parameters.AddWithValue("@DeviceId", deviceId);
                    }
                    cmd.Parameters.AddWithValue("@Offset", pageIndex * pageSize);
                    cmd.Parameters.AddWithValue("@PageSize", pageSize);

                    var queryResult = new List<SensorData>();
                    using var reader = await cmd.ExecuteReaderAsync();
                    while (await reader.ReadAsync())
                    {
                        queryResult.Add(new SensorData
                        {
                            Id = reader.GetInt32(0),
                            DeviceId = reader.IsDBNull(1) ? null : reader.GetString(1),
                            Temperature = reader.GetDecimal(2),
                            Humidity = reader.GetDecimal(3),
                            Timestamp = reader.GetDateTime(4),
                            RawData = reader.IsDBNull(5) ? null : reader.GetString(5),
                            QualityFlag = reader.IsDBNull(6) ? null : reader.GetString(6)
                        });
                    }
                    result.Data = queryResult;
                    
                    stopwatch.Stop();
                    _logger.Info($"分页查询历史数据完成: 总记录数={result.TotalCount}, 返回记录数={result.Data.Count}, 页索引={pageIndex}, 耗时={stopwatch.ElapsedMilliseconds}ms");
                    
                    return 0;
                });
            }
            catch (Exception ex)
            {
                _logger.Error($"分页查询历史数据失败: {ex.Message}", ex);
                throw;
            }

            return result;
        }

        public async Task<PagedResult<AlarmRecord>> QueryAlarmHistoryPagedAsync(DateTime startDate, DateTime endDate, int pageIndex, int pageSize, string? deviceId = null)
        {
            var result = new PagedResult<AlarmRecord>
            {
                PageIndex = pageIndex,
                PageSize = pageSize,
                Data = new List<AlarmRecord>()
            };

            try
            {
                if (!_isInitialized)
                {
                    await InitializeDatabaseAsync();
                }

                if (_connectionManager == null)
                    throw new InvalidOperationException("连接管理器未初始化");

                var stopwatch = System.Diagnostics.Stopwatch.StartNew();

                await _connectionManager.ExecuteWithHealthCheckAsync(async connection =>
                {
                    // 先查询总记录数
                    var countSql = @"
                        SELECT COUNT(*)
                        FROM AlarmLog
                        WHERE Time >= @StartDate AND Time <= @EndDate";
                    
                    // 如果指定了设备ID，添加过滤条件
                    if (!string.IsNullOrEmpty(deviceId))
                    {
                        countSql += " AND DeviceId = @DeviceId";
                    }

                    using (var countCmd = new SqlCommand(countSql, connection))
                    {
                        countCmd.CommandTimeout = _poolSettings.CommandTimeout;
                        countCmd.Parameters.AddWithValue("@StartDate", startDate);
                        countCmd.Parameters.AddWithValue("@EndDate", endDate);
                        if (!string.IsNullOrEmpty(deviceId))
                        {
                            countCmd.Parameters.AddWithValue("@DeviceId", deviceId);
                        }

                        var totalCount = Convert.ToInt32(await countCmd.ExecuteScalarAsync());
                        result.TotalCount = totalCount;
                    }

                    // 使用 OFFSET/FETCH 实现高效分页
                    var sql = @"
                        SELECT Id, DeviceId, Time, AlarmType, Level, Message, Value, Threshold, IsAcknowledged, AcknowledgeTime, AcknowledgeUser
                        FROM AlarmLog
                        WHERE Time >= @StartDate AND Time <= @EndDate";
                    
                    // 如果指定了设备ID，添加过滤条件
                    if (!string.IsNullOrEmpty(deviceId))
                    {
                        sql += " AND DeviceId = @DeviceId";
                    }
                    
                    sql += @"
                        ORDER BY Time DESC
                        OFFSET @Offset ROWS
                        FETCH NEXT @PageSize ROWS ONLY";

                    using var cmd = new SqlCommand(sql, connection)
                    {
                        CommandTimeout = _poolSettings.CommandTimeout
                    };
                    cmd.Parameters.AddWithValue("@StartDate", startDate);
                    cmd.Parameters.AddWithValue("@EndDate", endDate);
                    if (!string.IsNullOrEmpty(deviceId))
                    {
                        cmd.Parameters.AddWithValue("@DeviceId", deviceId);
                    }
                    cmd.Parameters.AddWithValue("@Offset", pageIndex * pageSize);
                    cmd.Parameters.AddWithValue("@PageSize", pageSize);

                    var queryResult = new List<AlarmRecord>();
                    using var reader = await cmd.ExecuteReaderAsync();
                    while (await reader.ReadAsync())
                    {
                        queryResult.Add(new AlarmRecord
                        {
                            Id = reader.GetInt32(0),
                            DeviceId = reader.IsDBNull(1) ? null : reader.GetString(1),
                            Time = reader.GetDateTime(2),
                            AlarmType = reader.IsDBNull(3) ? null : reader.GetString(3),
                            Level = reader.IsDBNull(4) ? null : reader.GetString(4),
                            Message = reader.GetString(5),
                            Value = reader.IsDBNull(6) ? null : reader.GetDecimal(6),
                            Threshold = reader.IsDBNull(7) ? null : reader.GetDecimal(7),
                            IsAcknowledged = !reader.IsDBNull(8) && reader.GetBoolean(8),
                            AcknowledgeTime = reader.IsDBNull(9) ? null : reader.GetDateTime(9),
                            AcknowledgeUser = reader.IsDBNull(10) ? null : reader.GetString(10)
                        });
                    }
                    result.Data = queryResult;
                    
                    stopwatch.Stop();
                    _logger.Info($"分页查询报警历史完成: 总记录数={result.TotalCount}, 返回记录数={result.Data.Count}, 页索引={pageIndex}, 耗时={stopwatch.ElapsedMilliseconds}ms");
                    
                    return 0;
                });
            }
            catch (Exception ex)
            {
                _logger.Error($"分页查询报警历史失败: {ex.Message}", ex);
                throw;
            }

            return result;
        }

        /// <summary>
        /// 确认指定报警记录
        /// </summary>
        public async Task AcknowledgeAlarmAsync(int alarmId, string acknowledgeUser)
        {
            try
            {
                if (!_isInitialized)
                {
                    await InitializeDatabaseAsync();
                }

                if (_connectionManager == null)
                    throw new InvalidOperationException("连接管理器未初始化");

                await _connectionManager.ExecuteWithHealthCheckAsync(async connection =>
                {
                    const string sql = @"
                        UPDATE AlarmLog
                        SET IsAcknowledged = 1,
                            AcknowledgeTime = @AcknowledgeTime,
                            AcknowledgeUser = @AcknowledgeUser
                        WHERE Id = @Id";

                    using var cmd = new SqlCommand(sql, connection)
                    {
                        CommandTimeout = _poolSettings.CommandTimeout
                    };
                    cmd.Parameters.AddWithValue("@Id", alarmId);
                    cmd.Parameters.AddWithValue("@AcknowledgeTime", DateTime.Now);
                    cmd.Parameters.AddWithValue("@AcknowledgeUser", acknowledgeUser ?? string.Empty);

                    await cmd.ExecuteNonQueryAsync();
                    return 0;
                });
            }
            catch (Exception ex)
            {
                _logger.Error($"确认报警记录失败: {ex.Message}", ex);
                throw;
            }
        }

        /// <summary>
        /// 更新设备最后通信时间
        /// </summary>
        public async Task UpdateDeviceLastSeenAsync(string deviceId)
        {
            try
            {
                if (!_isInitialized)
                {
                    await InitializeDatabaseAsync();
                }

                if (_connectionManager == null)
                    throw new InvalidOperationException("连接管理器未初始化");

                await _connectionManager.ExecuteWithHealthCheckAsync(async connection =>
                {
                    const string sql = @"
                        UPDATE Device 
                        SET LastSeen = @LastSeen, Status = '在线'
                        WHERE DeviceId = @DeviceId";

                    using var cmd = new SqlCommand(sql, connection)
                    {
                        CommandTimeout = _poolSettings.CommandTimeout
                    };
                    cmd.Parameters.AddWithValue("@DeviceId", deviceId);
                    cmd.Parameters.AddWithValue("@LastSeen", DateTime.Now);

                    var rowsAffected = await cmd.ExecuteNonQueryAsync();
                    if (rowsAffected == 0)
                    {
                        _logger.Warning($"设备 {deviceId} 不存在，无法更新 LastSeen");
                    }
                    return 0;
                });
            }
            catch (Exception ex)
            {
                _logger.Error($"更新设备最后通信时间失败: {ex.Message}");
                // 不抛出异常，避免影响主程序运行
            }
        }

        /// <summary>
        /// 获取或创建设备（如果不存在则创建）
        /// </summary>
        public async Task<Device?> GetOrCreateDeviceAsync(string deviceId, string? name = null, string? location = null, string? protocol = null, string? ipAddress = null, int? port = null, byte? slaveId = null)
        {
            try
            {
                if (!_isInitialized)
                {
                    await InitializeDatabaseAsync();
                }

                if (_connectionManager == null)
                    throw new InvalidOperationException("连接管理器未初始化");

                return await _connectionManager.ExecuteWithHealthCheckAsync(async connection =>
                {
                    // 先尝试获取设备
                    const string selectSql = @"
                        SELECT DeviceId, Name, Location, Model, Protocol, IpAddress, Port, SlaveId, 
                               RegisterAddress, PollInterval, Status, LastSeen, Enabled
                        FROM Device
                        WHERE DeviceId = @DeviceId";

                    using (var selectCmd = new SqlCommand(selectSql, connection))
                    {
                        selectCmd.Parameters.AddWithValue("@DeviceId", deviceId);
                        using var reader = await selectCmd.ExecuteReaderAsync();
                        
                        if (reader.Read())
                        {
                            // 设备存在，更新连接参数（如果提供了新的连接参数）
                            var existingDevice = new Device
                            {
                                DeviceId = reader.GetString(0),
                                Name = reader.IsDBNull(1) ? null : reader.GetString(1),
                                Location = reader.IsDBNull(2) ? null : reader.GetString(2),
                                Model = reader.IsDBNull(3) ? null : reader.GetString(3),
                                Protocol = reader.IsDBNull(4) ? null : reader.GetString(4),
                                IpAddress = reader.IsDBNull(5) ? null : reader.GetString(5),
                                Port = reader.IsDBNull(6) ? null : (int?)reader.GetInt32(6),
                                SlaveId = reader.IsDBNull(7) ? null : (byte?)reader.GetByte(7),
                                RegisterAddress = reader.IsDBNull(8) ? null : (ushort?)reader.GetInt16(8),
                                PollInterval = reader.IsDBNull(9) ? null : (int?)reader.GetInt32(9),
                                Status = reader.IsDBNull(10) ? "离线" : reader.GetString(10),
                                LastSeen = reader.IsDBNull(11) ? null : (DateTime?)reader.GetDateTime(11),
                                Enabled = reader.IsDBNull(12) ? true : reader.GetBoolean(12)
                            };
                            
                            // 如果提供了连接参数且与现有参数不同，更新设备记录
                            if (!string.IsNullOrEmpty(protocol) || !string.IsNullOrEmpty(ipAddress) || port.HasValue || slaveId.HasValue)
                            {
                                var needsUpdate = false;
                                if (existingDevice.Protocol != protocol) { existingDevice.Protocol = protocol; needsUpdate = true; }
                                if (existingDevice.IpAddress != ipAddress) { existingDevice.IpAddress = ipAddress; needsUpdate = true; }
                                if (existingDevice.Port != port) { existingDevice.Port = port; needsUpdate = true; }
                                if (existingDevice.SlaveId != slaveId) { existingDevice.SlaveId = slaveId; needsUpdate = true; }
                                
                                if (needsUpdate)
                                {
                                    const string updateSql = @"
                                        UPDATE Device 
                                        SET Protocol = @Protocol, IpAddress = @IpAddress, Port = @Port, SlaveId = @SlaveId
                                        WHERE DeviceId = @DeviceId";
                                    using var updateCmd = new SqlCommand(updateSql, connection);
                                    updateCmd.Parameters.AddWithValue("@DeviceId", deviceId);
                                    updateCmd.Parameters.AddWithValue("@Protocol", (object?)protocol ?? DBNull.Value);
                                    updateCmd.Parameters.AddWithValue("@IpAddress", (object?)ipAddress ?? DBNull.Value);
                                    updateCmd.Parameters.AddWithValue("@Port", (object?)port ?? DBNull.Value);
                                    updateCmd.Parameters.AddWithValue("@SlaveId", (object?)slaveId ?? DBNull.Value);
                                    await updateCmd.ExecuteNonQueryAsync();
                                    _logger.Info($"更新设备 {deviceId} 的连接参数");
                                    
                                    // 更新返回的设备对象
                                    existingDevice.Protocol = protocol;
                                    existingDevice.IpAddress = ipAddress;
                                    existingDevice.Port = port;
                                    existingDevice.SlaveId = slaveId;
                                }
                            }
                            
                            return existingDevice;
                        }
                    }

                    // 设备不存在，创建新设备（包含连接参数）
                    // 如果没有提供名称，使用设备ID作为默认名称
                    var deviceName = string.IsNullOrWhiteSpace(name) ? deviceId : name;
                    
                    const string insertSql = @"
                        INSERT INTO Device (DeviceId, Name, Location, Protocol, IpAddress, Port, SlaveId, Status, Enabled, LastSeen)
                        VALUES (@DeviceId, @Name, @Location, @Protocol, @IpAddress, @Port, @SlaveId, '离线', 1, NULL)";

                    using var insertCmd = new SqlCommand(insertSql, connection);
                    insertCmd.Parameters.AddWithValue("@DeviceId", deviceId);
                    insertCmd.Parameters.AddWithValue("@Name", (object?)deviceName ?? DBNull.Value);
                    insertCmd.Parameters.AddWithValue("@Location", (object?)location ?? DBNull.Value);
                    insertCmd.Parameters.AddWithValue("@Protocol", (object?)protocol ?? DBNull.Value);
                    insertCmd.Parameters.AddWithValue("@IpAddress", (object?)ipAddress ?? DBNull.Value);
                    insertCmd.Parameters.AddWithValue("@Port", (object?)port ?? DBNull.Value);
                    insertCmd.Parameters.AddWithValue("@SlaveId", (object?)slaveId ?? DBNull.Value);
                    await insertCmd.ExecuteNonQueryAsync();

                    _logger.Info($"自动创建设备: {deviceId} (Name: {deviceName}, Protocol: {protocol}, IP: {ipAddress}, Port: {port}, SlaveId: {slaveId})");
                    
                    return new Device
                    {
                        DeviceId = deviceId,
                        Name = deviceName,
                        Location = location,
                        Protocol = protocol,
                        IpAddress = ipAddress,
                        Port = port,
                        SlaveId = slaveId,
                        Status = "离线",
                        Enabled = true
                    };
                });
            }
            catch (Exception ex)
            {
                _logger.Error($"获取或创建设备失败: {ex.Message}", ex);
                return null;
            }
        }

        /// <summary>
        /// 查询所有设备
        /// </summary>
        public async Task<List<Device>> GetAllDevicesAsync()
        {
            var result = new List<Device>();

            try
            {
                if (!_isInitialized)
                {
                    await InitializeDatabaseAsync();
                }

                if (_connectionManager == null)
                    throw new InvalidOperationException("连接管理器未初始化");

                result = await _connectionManager.ExecuteWithHealthCheckAsync(async connection =>
                {
                    var devices = new List<Device>();
                    const string sql = @"
                        SELECT DeviceId, Name, Location, Model, Protocol, IpAddress, Port, SlaveId, 
                               RegisterAddress, PollInterval, Status, LastSeen, Enabled
                        FROM Device
                        ORDER BY DeviceId";

                    using var cmd = new SqlCommand(sql, connection)
                    {
                        CommandTimeout = _poolSettings.CommandTimeout
                    };

                    using var reader = await cmd.ExecuteReaderAsync();
                    while (await reader.ReadAsync())
                    {
                        devices.Add(new Device
                        {
                            DeviceId = reader.GetString(0),
                            Name = reader.IsDBNull(1) ? null : reader.GetString(1),
                            Location = reader.IsDBNull(2) ? null : reader.GetString(2),
                            Model = reader.IsDBNull(3) ? null : reader.GetString(3),
                            Protocol = reader.IsDBNull(4) ? null : reader.GetString(4),
                            IpAddress = reader.IsDBNull(5) ? null : reader.GetString(5),
                            Port = reader.IsDBNull(6) ? null : (int?)reader.GetInt32(6),
                            SlaveId = reader.IsDBNull(7) ? null : (byte?)reader.GetByte(7),
                            RegisterAddress = reader.IsDBNull(8) ? null : (ushort?)reader.GetInt16(8),
                            PollInterval = reader.IsDBNull(9) ? null : (int?)reader.GetInt32(9),
                            Status = reader.IsDBNull(10) ? "离线" : reader.GetString(10),
                            LastSeen = reader.IsDBNull(11) ? null : (DateTime?)reader.GetDateTime(11),
                            Enabled = reader.IsDBNull(12) ? true : reader.GetBoolean(12)
                        });
                    }
                    return devices;
                });
            }
            catch (Exception ex)
            {
                _logger.Error($"查询所有设备失败: {ex.Message}", ex);
                throw;
            }

            return result;
        }

        /// <summary>
        /// 根据设备ID获取设备
        /// </summary>
        public async Task<Device?> GetDeviceByIdAsync(string deviceId)
        {
            try
            {
                if (!_isInitialized)
                {
                    await InitializeDatabaseAsync();
                }

                if (_connectionManager == null)
                    throw new InvalidOperationException("连接管理器未初始化");

                return await _connectionManager.ExecuteWithHealthCheckAsync(async connection =>
                {
                    const string sql = @"
                        SELECT DeviceId, Name, Location, Model, Protocol, IpAddress, Port, SlaveId, 
                               RegisterAddress, PollInterval, Status, LastSeen, Enabled
                        FROM Device
                        WHERE DeviceId = @DeviceId";

                    using var cmd = new SqlCommand(sql, connection)
                    {
                        CommandTimeout = _poolSettings.CommandTimeout
                    };
                    cmd.Parameters.AddWithValue("@DeviceId", deviceId);

                    using var reader = await cmd.ExecuteReaderAsync();
                    if (reader.Read())
                    {
                        return new Device
                        {
                            DeviceId = reader.GetString(0),
                            Name = reader.IsDBNull(1) ? null : reader.GetString(1),
                            Location = reader.IsDBNull(2) ? null : reader.GetString(2),
                            Model = reader.IsDBNull(3) ? null : reader.GetString(3),
                            Protocol = reader.IsDBNull(4) ? null : reader.GetString(4),
                            IpAddress = reader.IsDBNull(5) ? null : reader.GetString(5),
                            Port = reader.IsDBNull(6) ? null : (int?)reader.GetInt32(6),
                            SlaveId = reader.IsDBNull(7) ? null : (byte?)reader.GetByte(7),
                            RegisterAddress = reader.IsDBNull(8) ? null : (ushort?)reader.GetInt16(8),
                            PollInterval = reader.IsDBNull(9) ? null : (int?)reader.GetInt32(9),
                            Status = reader.IsDBNull(10) ? "离线" : reader.GetString(10),
                            LastSeen = reader.IsDBNull(11) ? null : (DateTime?)reader.GetDateTime(11),
                            Enabled = reader.IsDBNull(12) ? true : reader.GetBoolean(12)
                        };
                    }
                    return null;
                });
            }
            catch (Exception ex)
            {
                _logger.Error($"根据设备ID获取设备失败: {ex.Message}", ex);
                throw;
            }
        }

        /// <summary>
        /// 更新设备信息
        /// </summary>
        public async Task UpdateDeviceAsync(Device device)
        {
            try
            {
                if (!_isInitialized)
                {
                    await InitializeDatabaseAsync();
                }

                if (_connectionManager == null)
                    throw new InvalidOperationException("连接管理器未初始化");

                await _connectionManager.ExecuteWithHealthCheckAsync(async connection =>
                {
                    const string sql = @"
                        UPDATE Device 
                        SET Name = @Name, Location = @Location, Model = @Model, 
                            Protocol = @Protocol, IpAddress = @IpAddress, Port = @Port, 
                            SlaveId = @SlaveId, RegisterAddress = @RegisterAddress, 
                            PollInterval = @PollInterval, Status = @Status, Enabled = @Enabled
                        WHERE DeviceId = @DeviceId";

                    using var cmd = new SqlCommand(sql, connection)
                    {
                        CommandTimeout = _poolSettings.CommandTimeout
                    };
                    cmd.Parameters.AddWithValue("@DeviceId", device.DeviceId);
                    cmd.Parameters.AddWithValue("@Name", (object?)device.Name ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@Location", (object?)device.Location ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@Model", (object?)device.Model ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@Protocol", (object?)device.Protocol ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@IpAddress", (object?)device.IpAddress ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@Port", (object?)device.Port ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@SlaveId", (object?)device.SlaveId ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@RegisterAddress", (object?)device.RegisterAddress ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@PollInterval", (object?)device.PollInterval ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@Status", device.Status ?? "离线");
                    cmd.Parameters.AddWithValue("@Enabled", device.Enabled);

                    var rowsAffected = await cmd.ExecuteNonQueryAsync();
                    if (rowsAffected == 0)
                    {
                        throw new InvalidOperationException($"设备 {device.DeviceId} 不存在，无法更新");
                    }
                    return 0;
                });
            }
            catch (Exception ex)
            {
                _logger.Error($"更新设备信息失败: {ex.Message}", ex);
                throw;
            }
        }

        /// <summary>
        /// 删除设备
        /// </summary>
        public async Task DeleteDeviceAsync(string deviceId)
        {
            try
            {
                if (!_isInitialized)
                {
                    await InitializeDatabaseAsync();
                }

                if (_connectionManager == null)
                    throw new InvalidOperationException("连接管理器未初始化");

                await _connectionManager.ExecuteWithHealthCheckAsync(async connection =>
                {
                    const string sql = @"DELETE FROM Device WHERE DeviceId = @DeviceId";

                    using var cmd = new SqlCommand(sql, connection)
                    {
                        CommandTimeout = _poolSettings.CommandTimeout
                    };
                    cmd.Parameters.AddWithValue("@DeviceId", deviceId);

                    var rowsAffected = await cmd.ExecuteNonQueryAsync();
                    if (rowsAffected == 0)
                    {
                        throw new InvalidOperationException($"设备 {deviceId} 不存在，无法删除");
                    }
                    return 0;
                });
            }
            catch (Exception ex)
            {
                _logger.Error($"删除设备失败: {ex.Message}", ex);
                throw;
            }
        }

        /// <summary>
        /// 根据连接参数查找设备（TCP模式：根据IP、端口、从站ID；RTU模式：根据串口、波特率、从站ID）
        /// </summary>
        public async Task<Device?> FindDeviceByConnectionParamsAsync(string protocol, string? ipAddress, int? port, byte? slaveId, string? portName = null, int? baudRate = null)
        {
            try
            {
                if (!_isInitialized)
                {
                    await InitializeDatabaseAsync();
                }

                if (_connectionManager == null)
                    throw new InvalidOperationException("连接管理器未初始化");

                return await _connectionManager.ExecuteWithHealthCheckAsync(async connection =>
                {
                    string sql;
                    
                    if (protocol?.Equals("TCP", StringComparison.OrdinalIgnoreCase) == true)
                    {
                        // TCP模式：根据 Protocol、IpAddress、Port、SlaveId 查找
                        sql = @"
                            SELECT DeviceId, Name, Location, Model, Protocol, IpAddress, Port, SlaveId, 
                                   RegisterAddress, PollInterval, Status, LastSeen, Enabled
                            FROM Device
                            WHERE Protocol = @Protocol 
                              AND IpAddress = @IpAddress 
                              AND Port = @Port 
                              AND SlaveId = @SlaveId";
                    }
                    else if (protocol?.Equals("RTU", StringComparison.OrdinalIgnoreCase) == true)
                    {
                        // RTU模式：使用自动生成的ID格式查找（因为Device表没有存储PortName和BaudRate）
                        // 格式：RTU_串口名_波特率_从站ID
                        var autoGeneratedId = $"RTU_{portName}_{baudRate}_{slaveId}";
                        sql = @"
                            SELECT DeviceId, Name, Location, Model, Protocol, IpAddress, Port, SlaveId, 
                                   RegisterAddress, PollInterval, Status, LastSeen, Enabled
                            FROM Device
                            WHERE DeviceId = @DeviceId";
                    }
                    else
                    {
                        return null;
                    }

                    using var cmd = new SqlCommand(sql, connection)
                    {
                        CommandTimeout = _poolSettings.CommandTimeout
                    };

                    if (protocol?.Equals("TCP", StringComparison.OrdinalIgnoreCase) == true)
                    {
                        cmd.Parameters.AddWithValue("@Protocol", protocol);
                        cmd.Parameters.AddWithValue("@IpAddress", (object?)ipAddress ?? DBNull.Value);
                        cmd.Parameters.AddWithValue("@Port", (object?)port ?? DBNull.Value);
                        cmd.Parameters.AddWithValue("@SlaveId", (object?)slaveId ?? DBNull.Value);
                    }
                    else if (protocol?.Equals("RTU", StringComparison.OrdinalIgnoreCase) == true)
                    {
                        var autoGeneratedId = $"RTU_{portName}_{baudRate}_{slaveId}";
                        cmd.Parameters.AddWithValue("@DeviceId", autoGeneratedId);
                    }

                    using var reader = await cmd.ExecuteReaderAsync();
                    if (reader.Read())
                    {
                        return new Device
                        {
                            DeviceId = reader.GetString(0),
                            Name = reader.IsDBNull(1) ? null : reader.GetString(1),
                            Location = reader.IsDBNull(2) ? null : reader.GetString(2),
                            Model = reader.IsDBNull(3) ? null : reader.GetString(3),
                            Protocol = reader.IsDBNull(4) ? null : reader.GetString(4),
                            IpAddress = reader.IsDBNull(5) ? null : reader.GetString(5),
                            Port = reader.IsDBNull(6) ? null : (int?)reader.GetInt32(6),
                            SlaveId = reader.IsDBNull(7) ? null : (byte?)reader.GetByte(7),
                            RegisterAddress = reader.IsDBNull(8) ? null : (ushort?)reader.GetInt16(8),
                            PollInterval = reader.IsDBNull(9) ? null : (int?)reader.GetInt32(9),
                            Status = reader.IsDBNull(10) ? "离线" : reader.GetString(10),
                            LastSeen = reader.IsDBNull(11) ? null : (DateTime?)reader.GetDateTime(11),
                            Enabled = reader.IsDBNull(12) ? true : reader.GetBoolean(12)
                        };
                    }
                    return null;
                });
            }
            catch (Exception ex)
            {
                _logger.Error($"根据连接参数查找设备失败: {ex.Message}", ex);
                return null;
            }
        }

        public void Dispose()
        {
            _dataArchiveService?.Dispose();
            _dataIntegrityService?.Dispose();
            _connectionManager?.Dispose();
            _connectionManager = null;
        }
    }
}

