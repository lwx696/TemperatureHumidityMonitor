using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using TemperatureHumidityMonitor.Models;
using TemperatureHumidityMonitor.Services;

namespace TemperatureHumidityMonitor.Services
{
    /// <summary>
    /// 数据库迁移服务
    /// 负责数据库表结构扩展和迁移
    /// </summary>
    public class DatabaseMigrationService
    {
        private readonly DatabaseConnectionManager _connectionManager;
        private readonly ConnectionPoolSettings _poolSettings;
        private readonly ILoggerService _logger;

        public DatabaseMigrationService(
            DatabaseConnectionManager connectionManager,
            ConnectionPoolSettings poolSettings,
            ILoggerService logger)
        {
            _connectionManager = connectionManager ?? throw new ArgumentNullException(nameof(connectionManager));
            _poolSettings = poolSettings ?? throw new ArgumentNullException(nameof(poolSettings));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        /// <summary>
        /// 执行所有数据库迁移
        /// </summary>
        public async Task MigrateDatabaseAsync()
        {
            _logger.Info("开始执行数据库迁移...");

            await _connectionManager.ExecuteWithHealthCheckAsync(async connection =>
            {
                // 扩展 SensorData 表
                await ExtendSensorDataTableAsync(connection);
                
                // 扩展 AlarmLog 表
                await ExtendAlarmLogTableAsync(connection);
                
                // 创建 Device 表
                await CreateDeviceTableAsync(connection);
                
                // 创建 AlarmRule 表（运行时报警规则）
                await CreateAlarmRuleTableAsync(connection);
                
                // 创建报警规则预设相关表
                await CreateAlarmRulePresetTablesAsync(connection);
                
                // 创建索引
                await CreateIndexesAsync(connection);
                
                // 创建 Table-Valued Parameter 类型（用于批量插入）
                await CreateTableValuedParameterTypesAsync(connection);
                
                // 创建批量插入存储过程
                await CreateBatchInsertStoredProceduresAsync(connection);

                _logger.Info("数据库迁移完成");
                return 0;
            });
        }

        /// <summary>
        /// 扩展 SensorData 表结构
        /// </summary>
        private async Task ExtendSensorDataTableAsync(SqlConnection connection)
        {
            try
            {
                // 添加 DeviceId 字段
                await AddColumnIfNotExistsAsync(connection, "SensorData", "DeviceId", "NVARCHAR(50) NULL");
                
                // 添加 RawData 字段
                await AddColumnIfNotExistsAsync(connection, "SensorData", "RawData", "NVARCHAR(MAX) NULL");
                
                // 添加 QualityFlag 字段
                await AddColumnIfNotExistsAsync(connection, "SensorData", "QualityFlag", "NVARCHAR(50) NULL");
                
                _logger.Info("SensorData 表结构扩展完成");
            }
            catch (Exception ex)
            {
                _logger.Error($"扩展 SensorData 表失败: {ex.Message}", ex);
                throw;
            }
        }

        /// <summary>
        /// 扩展 AlarmLog 表结构
        /// </summary>
        private async Task ExtendAlarmLogTableAsync(SqlConnection connection)
        {
            try
            {
                // 添加 DeviceId 字段
                await AddColumnIfNotExistsAsync(connection, "AlarmLog", "DeviceId", "NVARCHAR(50) NULL");
                
                // 添加 AlarmType 字段
                await AddColumnIfNotExistsAsync(connection, "AlarmLog", "AlarmType", "NVARCHAR(50) NULL");
                
                // 添加 Level 字段
                await AddColumnIfNotExistsAsync(connection, "AlarmLog", "Level", "NVARCHAR(50) NULL");
                
                // 添加 Value 字段
                await AddColumnIfNotExistsAsync(connection, "AlarmLog", "Value", "DECIMAL(10,2) NULL");
                
                // 添加 Threshold 字段
                await AddColumnIfNotExistsAsync(connection, "AlarmLog", "Threshold", "DECIMAL(10,2) NULL");
                
                // 添加 IsAcknowledged 字段
                await AddColumnIfNotExistsAsync(connection, "AlarmLog", "IsAcknowledged", "BIT NOT NULL DEFAULT 0");
                
                // 添加 AcknowledgeTime 字段
                await AddColumnIfNotExistsAsync(connection, "AlarmLog", "AcknowledgeTime", "DATETIME2 NULL");
                
                // 添加 AcknowledgeUser 字段
                await AddColumnIfNotExistsAsync(connection, "AlarmLog", "AcknowledgeUser", "NVARCHAR(50) NULL");
                
                _logger.Info("AlarmLog 表结构扩展完成");
            }
            catch (Exception ex)
            {
                _logger.Error($"扩展 AlarmLog 表失败: {ex.Message}", ex);
                throw;
            }
        }

        /// <summary>
        /// 创建 Device 表
        /// </summary>
        private async Task CreateDeviceTableAsync(SqlConnection connection)
        {
            // 首先检查表是否存在
            bool tableExists = false;
            var checkTableSql = @"
                SELECT COUNT(*) 
                FROM sys.objects 
                WHERE object_id = OBJECT_ID(N'[dbo].[Device]') AND type in (N'U')";
            
            using (var checkCmd = new SqlCommand(checkTableSql, connection))
            {
                checkCmd.CommandTimeout = _poolSettings.CommandTimeout;
                tableExists = Convert.ToInt32(await checkCmd.ExecuteScalarAsync()) > 0;
            }

            if (!tableExists)
            {
                // 表不存在，创建新表
                var createTableSql = @"
                    CREATE TABLE [dbo].[Device] (
                        [DeviceId] NVARCHAR(50) NOT NULL PRIMARY KEY,
                        [Name] NVARCHAR(255) NULL,
                        [Location] NVARCHAR(255) NULL,
                        [Model] NVARCHAR(100) NULL,
                        [Protocol] NVARCHAR(50) NULL,
                        [IpAddress] NVARCHAR(50) NULL,
                        [Port] INT NULL,
                        [SlaveId] TINYINT NULL,
                        [RegisterAddress] SMALLINT NULL,
                        [PollInterval] INT NULL,
                        [Status] NVARCHAR(50) NOT NULL DEFAULT '离线',
                        [LastSeen] DATETIME2 NULL,
                        [Enabled] BIT NOT NULL DEFAULT 1
                    );";

                using var createCmd = new SqlCommand(createTableSql, connection)
                {
                    CommandTimeout = _poolSettings.CommandTimeout
                };
                await createCmd.ExecuteNonQueryAsync();
                _logger.Info("Device 表创建成功");
            }
            else
            {
                // 表已存在，检查并修改Name字段（如果它是NOT NULL）
                try
                {
                    var alterTableSql = @"
                        -- 检查Name字段是否允许NULL
                        IF EXISTS (
                            SELECT * 
                            FROM INFORMATION_SCHEMA.COLUMNS 
                            WHERE TABLE_NAME = 'Device' 
                              AND COLUMN_NAME = 'Name' 
                              AND IS_NULLABLE = 'NO'
                        )
                        BEGIN
                            ALTER TABLE [dbo].[Device] ALTER COLUMN [Name] NVARCHAR(255) NULL;
                            PRINT 'Device 表 Name 字段已修改为允许 NULL';
                        END";

                    using var alterCmd = new SqlCommand(alterTableSql, connection)
                    {
                        CommandTimeout = _poolSettings.CommandTimeout
                    };
                    await alterCmd.ExecuteNonQueryAsync();
                    _logger.Info("Device 表结构检查/更新完成");
                }
                catch (Exception ex)
                {
                    _logger.Warning($"修改Device表Name字段时出错: {ex.Message}");
                }

                // 检查并添加缺失的字段
                await EnsureDeviceTableColumnsExistAsync(connection);
            }
        }

        /// <summary>
        /// 确保Device表包含所有必需的字段
        /// </summary>
        private async Task EnsureDeviceTableColumnsExistAsync(SqlConnection connection)
        {
            try
            {
                var columns = new Dictionary<string, string>
                {
                    { "Protocol", "NVARCHAR(50)" },
                    { "IpAddress", "NVARCHAR(50)" },
                    { "Port", "INT" },
                    { "SlaveId", "TINYINT" },
                    { "RegisterAddress", "SMALLINT" },
                    { "PollInterval", "INT" }
                };

                foreach (var column in columns)
                {
                    var checkColumnSql = $@"
                        IF NOT EXISTS (
                            SELECT * 
                            FROM INFORMATION_SCHEMA.COLUMNS 
                            WHERE TABLE_NAME = 'Device' 
                              AND COLUMN_NAME = '{column.Key}'
                        )
                        BEGIN
                            ALTER TABLE [dbo].[Device] ADD [{column.Key}] {column.Value} NULL;
                            PRINT 'Device 表已添加字段: {column.Key}';
                        END";

                    using var cmd = new SqlCommand(checkColumnSql, connection)
                    {
                        CommandTimeout = _poolSettings.CommandTimeout
                    };
                    await cmd.ExecuteNonQueryAsync();
                }

                _logger.Info("Device 表字段检查完成");
            }
            catch (Exception ex)
            {
                _logger.Warning($"检查Device表字段时出错: {ex.Message}");
            }
        }

        /// <summary>
        /// 创建 AlarmRule 表
        /// </summary>
        private async Task CreateAlarmRuleTableAsync(SqlConnection connection)
        {
            var sql = @"
                IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[AlarmRule]') AND type in (N'U'))
                BEGIN
                    CREATE TABLE [dbo].[AlarmRule] (
                        [RuleId] INT IDENTITY(1,1) PRIMARY KEY,
                        [PresetId] INT NOT NULL,
                        [DeviceId] NVARCHAR(50) NULL,
                        [Parameter] NVARCHAR(50) NOT NULL,
                        [Operator] NVARCHAR(10) NOT NULL DEFAULT '>',
                        [ThresholdValue] DECIMAL(10,2) NOT NULL,
                        [Level] NVARCHAR(50) NOT NULL DEFAULT '一般',
                        [DelaySeconds] INT NOT NULL DEFAULT 0,
                        [Enabled] BIT NOT NULL DEFAULT 1,
                        CONSTRAINT [FK_AlarmRule_Preset] 
                            FOREIGN KEY ([PresetId]) 
                            REFERENCES [dbo].[AlarmRulePreset]([PresetId]) 
                            ON DELETE CASCADE
                    );
                    PRINT 'AlarmRule 表创建成功';
                END";

            using var cmd = new SqlCommand(sql, connection)
            {
                CommandTimeout = _poolSettings.CommandTimeout
            };
            await cmd.ExecuteNonQueryAsync();
            
            // 如果表已存在，检查并添加 PresetId 字段（如果不存在）
            await AddColumnIfNotExistsAsync(connection, "AlarmRule", "PresetId", "INT NOT NULL");
            
            // 如果 PresetId 字段存在但允许 NULL，修改为 NOT NULL
            await EnsureColumnNotNullAsync(connection, "AlarmRule", "PresetId");
            
            // 如果 PresetId 字段存在但没有外键约束，添加外键约束
            // 注意：需要先确保 AlarmRulePreset 表存在
            await AddForeignKeyIfNotExistsAsync(connection, "AlarmRule", "PresetId", "AlarmRulePreset", "PresetId", "FK_AlarmRule_Preset", "ON DELETE CASCADE");
            
            _logger.Info("AlarmRule 表检查/创建完成");
        }
        
        /// <summary>
        /// 确保列不允许 NULL（如果当前允许 NULL）
        /// </summary>
        private async Task EnsureColumnNotNullAsync(SqlConnection connection, string tableName, string columnName)
        {
            try
            {
                var checkNullableSql = $@"
                    IF EXISTS (
                        SELECT * FROM INFORMATION_SCHEMA.COLUMNS 
                        WHERE TABLE_NAME = '{tableName}' 
                          AND COLUMN_NAME = '{columnName}'
                          AND IS_NULLABLE = 'YES'
                    )
                    BEGIN
                        -- 先更新所有 NULL 值为一个默认值（如果有默认预设）
                        DECLARE @DefaultPresetId INT;
                        SELECT TOP 1 @DefaultPresetId = PresetId 
                        FROM [dbo].[AlarmRulePreset] 
                        WHERE IsDefault = 1 
                        ORDER BY PresetId;
                        
                        IF @DefaultPresetId IS NOT NULL
                        BEGIN
                            UPDATE [dbo].[{tableName}]
                            SET [{columnName}] = @DefaultPresetId
                            WHERE [{columnName}] IS NULL;
                        END
                        
                        -- 修改列为 NOT NULL
                        ALTER TABLE [dbo].[{tableName}]
                        ALTER COLUMN [{columnName}] INT NOT NULL;
                        PRINT '列 {columnName} 已修改为 NOT NULL';
                    END";

                using var cmd = new SqlCommand(checkNullableSql, connection)
                {
                    CommandTimeout = _poolSettings.CommandTimeout
                };
                await cmd.ExecuteNonQueryAsync();
            }
            catch (Exception ex)
            {
                _logger.Warning($"确保列 {columnName} 为 NOT NULL 时出错: {ex.Message}");
            }
        }
        
        /// <summary>
        /// 添加外键约束（如果不存在）
        /// </summary>
        private async Task AddForeignKeyIfNotExistsAsync(SqlConnection connection, string tableName, string columnName, 
            string referencedTable, string referencedColumn, string constraintName, string onDeleteAction = "")
        {
            try
            {
                // 先检查引用表是否存在
                var checkRefTableSql = $@"
                    IF EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[{referencedTable}]') AND type in (N'U'))
                    BEGIN
                        IF NOT EXISTS (
                            SELECT * FROM sys.foreign_keys 
                            WHERE name = '{constraintName}'
                        )
                        BEGIN
                            ALTER TABLE [dbo].[{tableName}]
                            ADD CONSTRAINT [{constraintName}]
                            FOREIGN KEY ([{columnName}])
                            REFERENCES [dbo].[{referencedTable}]([{referencedColumn}])
                            {onDeleteAction};
                            PRINT '外键约束 {constraintName} 已添加';
                        END
                    END";

                using var cmd = new SqlCommand(checkRefTableSql, connection)
                {
                    CommandTimeout = _poolSettings.CommandTimeout
                };
                await cmd.ExecuteNonQueryAsync();
            }
            catch (Exception ex)
            {
                _logger.Warning($"添加外键约束 {constraintName} 时出错: {ex.Message}");
            }
        }

        /// <summary>
        /// 创建报警规则预设相关表
        /// </summary>
        private async Task CreateAlarmRulePresetTablesAsync(SqlConnection connection)
        {
            // 创建 AlarmRulePreset 表（预设基本信息）
            var createPresetTableSql = @"
                IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[AlarmRulePreset]') AND type in (N'U'))
                BEGIN
                    CREATE TABLE [dbo].[AlarmRulePreset] (
                        [PresetId] INT IDENTITY(1,1) PRIMARY KEY,
                        [Name] NVARCHAR(255) NOT NULL,
                        [Description] NVARCHAR(500) NULL,
                        [CreatedAt] DATETIME2 NOT NULL DEFAULT GETDATE(),
                        [UpdatedAt] DATETIME2 NOT NULL DEFAULT GETDATE()
                    );
                    PRINT 'AlarmRulePreset 表创建成功';
                END";

            using var presetCmd = new SqlCommand(createPresetTableSql, connection)
            {
                CommandTimeout = _poolSettings.CommandTimeout
            };
            await presetCmd.ExecuteNonQueryAsync();

            // 添加 IsDefault 列（如果不存在）
            await AddColumnIfNotExistsAsync(connection, "AlarmRulePreset", "IsDefault", "BIT NOT NULL DEFAULT 0");

            _logger.Info("AlarmRulePreset 表检查/创建完成");
        }

        /// <summary>
        /// 创建索引
        /// </summary>
        private async Task CreateIndexesAsync(SqlConnection connection)
        {
            try
            {
                // 创建 SensorData 复合索引（Timestamp DESC + DeviceId）
                var sensorDataIndex = @"
                    IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name='IX_SensorData_Timestamp_DeviceId' AND object_id = OBJECT_ID('[dbo].[SensorData]'))
                    BEGIN
                        CREATE NONCLUSTERED INDEX [IX_SensorData_Timestamp_DeviceId] 
                        ON [dbo].[SensorData]([Timestamp] DESC, [DeviceId]);
                        PRINT 'IX_SensorData_Timestamp_DeviceId 索引创建成功';
                    END";

                using var cmd1 = new SqlCommand(sensorDataIndex, connection)
                {
                    CommandTimeout = _poolSettings.CommandTimeout
                };
                await cmd1.ExecuteNonQueryAsync();

                // 创建 AlarmLog 复合索引（Time DESC + DeviceId）
                var alarmLogIndex1 = @"
                    IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name='IX_AlarmLog_Time_DeviceId' AND object_id = OBJECT_ID('[dbo].[AlarmLog]'))
                    BEGIN
                        CREATE NONCLUSTERED INDEX [IX_AlarmLog_Time_DeviceId] 
                        ON [dbo].[AlarmLog]([Time] DESC, [DeviceId]);
                        PRINT 'IX_AlarmLog_Time_DeviceId 索引创建成功';
                    END";

                using var cmd2 = new SqlCommand(alarmLogIndex1, connection)
                {
                    CommandTimeout = _poolSettings.CommandTimeout
                };
                await cmd2.ExecuteNonQueryAsync();

                // 创建 AlarmLog 复合索引（Level + Time DESC）
                var alarmLogIndex2 = @"
                    IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name='IX_AlarmLog_Level_Time' AND object_id = OBJECT_ID('[dbo].[AlarmLog]'))
                    BEGIN
                        CREATE NONCLUSTERED INDEX [IX_AlarmLog_Level_Time] 
                        ON [dbo].[AlarmLog]([Level], [Time] DESC);
                        PRINT 'IX_AlarmLog_Level_Time 索引创建成功';
                    END";

                using var cmd3 = new SqlCommand(alarmLogIndex2, connection)
                {
                    CommandTimeout = _poolSettings.CommandTimeout
                };
                await cmd3.ExecuteNonQueryAsync();

                // 创建 AlarmRulePreset 索引（UpdatedAt DESC - 用于排序）
                var presetIndex = @"
                    IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name='IX_AlarmRulePreset_UpdatedAt' AND object_id = OBJECT_ID('[dbo].[AlarmRulePreset]'))
                    BEGIN
                        CREATE NONCLUSTERED INDEX [IX_AlarmRulePreset_UpdatedAt] 
                        ON [dbo].[AlarmRulePreset]([UpdatedAt] DESC);
                        PRINT 'IX_AlarmRulePreset_UpdatedAt 索引创建成功';
                    END";

                using var cmd4 = new SqlCommand(presetIndex, connection)
                {
                    CommandTimeout = _poolSettings.CommandTimeout
                };
                await cmd4.ExecuteNonQueryAsync();

                _logger.Info("索引创建完成");
            }
            catch (Exception ex)
            {
                _logger.Error($"创建索引失败: {ex.Message}", ex);
                throw;
            }
        }

        /// <summary>
        /// 如果列不存在则添加列
        /// </summary>
        private async Task AddColumnIfNotExistsAsync(SqlConnection connection, string tableName, string columnName, string columnDefinition)
        {
            var sql = $@"
                IF NOT EXISTS (
                    SELECT * FROM sys.columns 
                    WHERE object_id = OBJECT_ID(N'[dbo].[{tableName}]') 
                    AND name = '{columnName}'
                )
                BEGIN
                    ALTER TABLE [dbo].[{tableName}]
                    ADD [{columnName}] {columnDefinition};
                    PRINT '列 {tableName}.{columnName} 添加成功';
                END";

            using var cmd = new SqlCommand(sql, connection)
            {
                CommandTimeout = _poolSettings.CommandTimeout
            };
            await cmd.ExecuteNonQueryAsync();
        }

        /// <summary>
        /// 创建 Table-Valued Parameter 类型（用于批量插入）
        /// </summary>
        private async Task CreateTableValuedParameterTypesAsync(SqlConnection connection)
        {
            try
            {
                // 创建 SensorData 表值类型
                var createSensorDataTvpSql = @"
                    IF NOT EXISTS (SELECT * FROM sys.types WHERE name = 'SensorDataTableType')
                    BEGIN
                        CREATE TYPE [dbo].[SensorDataTableType] AS TABLE (
                            [DeviceId] NVARCHAR(50) NULL,
                            [Temperature] DECIMAL(10,2) NOT NULL,
                            [Humidity] DECIMAL(10,2) NOT NULL,
                            [Timestamp] DATETIME2 NOT NULL,
                            [RawData] NVARCHAR(MAX) NULL,
                            [QualityFlag] NVARCHAR(50) NULL
                        );
                        PRINT '表值类型 SensorDataTableType 创建成功';
                    END";

                using var sensorDataCmd = new SqlCommand(createSensorDataTvpSql, connection)
                {
                    CommandTimeout = _poolSettings.CommandTimeout
                };
                await sensorDataCmd.ExecuteNonQueryAsync();

                // 创建 AlarmLog 表值类型
                var createAlarmLogTvpSql = @"
                    IF NOT EXISTS (SELECT * FROM sys.types WHERE name = 'AlarmLogTableType')
                    BEGIN
                        CREATE TYPE [dbo].[AlarmLogTableType] AS TABLE (
                            [DeviceId] NVARCHAR(50) NULL,
                            [Message] NVARCHAR(500) NOT NULL,
                            [Time] DATETIME2 NOT NULL,
                            [AlarmType] NVARCHAR(50) NULL,
                            [Level] NVARCHAR(50) NULL,
                            [Value] DECIMAL(10,2) NULL,
                            [Threshold] DECIMAL(10,2) NULL
                        );
                        PRINT '表值类型 AlarmLogTableType 创建成功';
                    END";

                using var alarmLogCmd = new SqlCommand(createAlarmLogTvpSql, connection)
                {
                    CommandTimeout = _poolSettings.CommandTimeout
                };
                await alarmLogCmd.ExecuteNonQueryAsync();

                _logger.Info("Table-Valued Parameter 类型检查/创建完成");
            }
            catch (Exception ex)
            {
                _logger.Warning($"创建 Table-Valued Parameter 类型时出错: {ex.Message}");
            }
        }

        /// <summary>
        /// 创建批量插入存储过程
        /// </summary>
        private async Task CreateBatchInsertStoredProceduresAsync(SqlConnection connection)
        {
            try
            {
                // 创建批量插入传感器数据的存储过程
                var createSensorDataSpSql = @"
                    IF OBJECT_ID('dbo.sp_BatchInsertSensorData', 'P') IS NULL
                    BEGIN
                        EXEC('
                        CREATE PROCEDURE [dbo].[sp_BatchInsertSensorData]
                            @Data [dbo].[SensorDataTableType] READONLY
                        AS
                        BEGIN
                            SET NOCOUNT ON;
                            INSERT INTO [dbo].[SensorData] (DeviceId, Temperature, Humidity, Timestamp, RawData, QualityFlag)
                            SELECT DeviceId, Temperature, Humidity, Timestamp, RawData, QualityFlag
                            FROM @Data;
                        END
                        ');
                        PRINT '存储过程 sp_BatchInsertSensorData 创建成功';
                    END";

                using var sensorDataSpCmd = new SqlCommand(createSensorDataSpSql, connection)
                {
                    CommandTimeout = _poolSettings.CommandTimeout
                };
                await sensorDataSpCmd.ExecuteNonQueryAsync();

                // 创建批量插入报警记录的存储过程
                var createAlarmLogSpSql = @"
                    IF OBJECT_ID('dbo.sp_BatchInsertAlarmLog', 'P') IS NULL
                    BEGIN
                        EXEC('
                        CREATE PROCEDURE [dbo].[sp_BatchInsertAlarmLog]
                            @Data [dbo].[AlarmLogTableType] READONLY
                        AS
                        BEGIN
                            SET NOCOUNT ON;
                            INSERT INTO [dbo].[AlarmLog] (DeviceId, Message, Time, AlarmType, Level, Value, Threshold)
                            SELECT DeviceId, Message, Time, AlarmType, Level, Value, Threshold
                            FROM @Data;
                        END
                        ');
                        PRINT '存储过程 sp_BatchInsertAlarmLog 创建成功';
                    END";

                using var alarmLogSpCmd = new SqlCommand(createAlarmLogSpSql, connection)
                {
                    CommandTimeout = _poolSettings.CommandTimeout
                };
                await alarmLogSpCmd.ExecuteNonQueryAsync();

                _logger.Info("批量插入存储过程检查/创建完成");
            }
            catch (Exception ex)
            {
                _logger.Warning($"创建批量插入存储过程时出错: {ex.Message}");
            }
        }
    }
}

