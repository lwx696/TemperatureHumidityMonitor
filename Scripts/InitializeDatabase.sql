-- =============================================
-- 温湿度监控系统数据库初始化脚本
-- 数据库名称: TemperatureHumidityMonitor
-- 数据库文件路径: C:\DB\THMDB
-- SQL Server 实例: DESKTOP-H3K4GLR\KING
-- =============================================

USE master;
GO

-- 检查数据库是否存在，如果存在则删除（可选，仅用于重新初始化）
-- 注意：生产环境请注释掉下面的 DROP DATABASE 语句
-- IF EXISTS (SELECT name FROM sys.databases WHERE name = 'TemperatureHumidityMonitor')
-- BEGIN
--     ALTER DATABASE [TemperatureHumidityMonitor] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
--     DROP DATABASE [TemperatureHumidityMonitor];
-- END
-- GO

-- 创建数据库（如果不存在）
IF NOT EXISTS (SELECT name FROM sys.databases WHERE name = 'TemperatureHumidityMonitor')
BEGIN
    CREATE DATABASE [TemperatureHumidityMonitor]
    ON 
    ( 
        NAME = 'TemperatureHumidityMonitor',
        FILENAME = 'C:\DB\THMDB\TemperatureHumidityMonitor.mdf',
        SIZE = 100MB,
        MAXSIZE = 1GB,
        FILEGROWTH = 10MB
    )
    LOG ON 
    ( 
        NAME = 'TemperatureHumidityMonitor_Log',
        FILENAME = 'C:\DB\THMDB\TemperatureHumidityMonitor_Log.ldf',
        SIZE = 10MB,
        MAXSIZE = 100MB,
        FILEGROWTH = 5MB
    );
    
    PRINT '数据库 TemperatureHumidityMonitor 创建成功！';
END
ELSE
BEGIN
    PRINT '数据库 TemperatureHumidityMonitor 已存在。';
END
GO

-- 切换到目标数据库
USE [TemperatureHumidityMonitor];
GO

-- =============================================
-- 创建 SensorData 表（传感器数据表）
-- =============================================
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[SensorData]') AND type in (N'U'))
BEGIN
    CREATE TABLE [dbo].[SensorData]
    (
        [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [Temperature] DECIMAL(5,2) NOT NULL,
        [Humidity] DECIMAL(5,2) NOT NULL,
        [Timestamp] DATETIME2 NOT NULL DEFAULT GETDATE(),
        
        -- 添加索引以提高查询性能
        CONSTRAINT [CK_SensorData_Temperature] CHECK ([Temperature] >= -50.00 AND [Temperature] <= 150.00),
        CONSTRAINT [CK_SensorData_Humidity] CHECK ([Humidity] >= 0.00 AND [Humidity] <= 100.00)
    );
    
    PRINT '表 SensorData 创建成功！';
END
ELSE
BEGIN
    PRINT '表 SensorData 已存在。';
END
GO

-- =============================================
-- 创建 AlarmLog 表（报警日志表）
-- =============================================
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[AlarmLog]') AND type in (N'U'))
BEGIN
    CREATE TABLE [dbo].[AlarmLog]
    (
        [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [Message] NVARCHAR(255) NOT NULL,
        [Time] DATETIME2 NOT NULL DEFAULT GETDATE()
    );
    
    PRINT '表 AlarmLog 创建成功！';
END
ELSE
BEGIN
    PRINT '表 AlarmLog 已存在。';
END
GO

-- =============================================
-- 创建 Device 表（设备信息表）
-- 与运行时迁移逻辑保持一致，便于初始化后直接使用
-- =============================================
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[Device]') AND type in (N'U'))
BEGIN
    CREATE TABLE [dbo].[Device]
    (
        [DeviceId] NVARCHAR(50) NOT NULL PRIMARY KEY,  -- 设备唯一标识
        [Name] NVARCHAR(255) NULL,                    -- 设备名称
        [Location] NVARCHAR(255) NULL,                -- 安装位置
        [Model] NVARCHAR(100) NULL,                   -- 设备型号
        [Protocol] NVARCHAR(50) NULL,                 -- 通讯协议
        [IpAddress] NVARCHAR(50) NULL,                -- IP 地址
        [Port] INT NULL,                              -- 端口
        [SlaveId] TINYINT NULL,                       -- 从站 ID（Modbus 等）
        [RegisterAddress] SMALLINT NULL,              -- 寄存器地址
        [PollInterval] INT NULL,                      -- 轮询周期（毫秒）
        [Status] NVARCHAR(50) NOT NULL DEFAULT '离线',-- 当前状态
        [LastSeen] DATETIME2 NULL,                    -- 最近在线时间
        [Enabled] BIT NOT NULL DEFAULT 1              -- 是否启用
    );

    PRINT '表 Device 创建成功！';
END
ELSE
BEGIN
    PRINT '表 Device 已存在。';
END
GO

-- =============================================
-- 创建索引以提高查询性能
-- =============================================

-- SensorData 复合索引（Timestamp DESC + DeviceId）- 用于按时间和设备查询
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'IX_SensorData_Timestamp_DeviceId' AND object_id = OBJECT_ID('dbo.SensorData'))
BEGIN
    CREATE NONCLUSTERED INDEX [IX_SensorData_Timestamp_DeviceId] 
    ON [dbo].[SensorData]([Timestamp] DESC, [DeviceId]);
    PRINT '索引 IX_SensorData_Timestamp_DeviceId 创建成功！';
END
GO

-- AlarmLog 复合索引（Time DESC + DeviceId）- 用于按时间和设备查询
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'IX_AlarmLog_Time_DeviceId' AND object_id = OBJECT_ID('dbo.AlarmLog'))
BEGIN
    CREATE NONCLUSTERED INDEX [IX_AlarmLog_Time_DeviceId] 
    ON [dbo].[AlarmLog]([Time] DESC, [DeviceId]);
    PRINT '索引 IX_AlarmLog_Time_DeviceId 创建成功！';
END
GO

-- AlarmLog 复合索引（Level + Time DESC）- 用于按级别和时间查询
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'IX_AlarmLog_Level_Time' AND object_id = OBJECT_ID('dbo.AlarmLog'))
BEGIN
    CREATE NONCLUSTERED INDEX [IX_AlarmLog_Level_Time] 
    ON [dbo].[AlarmLog]([Level], [Time] DESC);
    PRINT '索引 IX_AlarmLog_Level_Time 创建成功！';
END
GO

-- AlarmRulePreset 索引（UpdatedAt DESC）- 用于排序
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'IX_AlarmRulePreset_UpdatedAt' AND object_id = OBJECT_ID('dbo.AlarmRulePreset'))
BEGIN
    CREATE NONCLUSTERED INDEX [IX_AlarmRulePreset_UpdatedAt] 
    ON [dbo].[AlarmRulePreset]([UpdatedAt] DESC);
    PRINT '索引 IX_AlarmRulePreset_UpdatedAt 创建成功！';
END
GO

-- =============================================
-- 报警规则相关表
-- AlarmRule: 运行时报警规则表（当前正在使用的规则）
-- AlarmRulePreset: 报警规则预设表（预设配置头信息）
-- =============================================

-- 创建 AlarmRule 表（运行时报警规则表）
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[AlarmRule]') AND type in (N'U'))
BEGIN
    CREATE TABLE [dbo].[AlarmRule] (
        [RuleId] INT IDENTITY(1,1) PRIMARY KEY,
        [PresetId] INT NOT NULL,
        [DeviceId] NVARCHAR(50) NULL,
        [Parameter] NVARCHAR(50) NOT NULL,
        [Operator] NVARCHAR(10) NOT NULL DEFAULT '>',
        [ThresholdValue] DECIMAL(10,2) NOT NULL,
        [Level] NVARCHAR(50) NOT NULL DEFAULT N'一般',
        [DelaySeconds] INT NOT NULL DEFAULT 0,
        [Enabled] BIT NOT NULL DEFAULT 1,
        CONSTRAINT [FK_AlarmRule_Preset] 
            FOREIGN KEY ([PresetId]) 
            REFERENCES [dbo].[AlarmRulePreset]([PresetId]) 
            ON DELETE CASCADE
    );
    PRINT '表 AlarmRule 创建成功！';
END
ELSE
BEGIN
    PRINT '表 AlarmRule 已存在。';
    -- 如果表已存在，检查并添加 PresetId 字段
    IF NOT EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID(N'[dbo].[AlarmRule]') AND name = 'PresetId')
    BEGIN
        ALTER TABLE [dbo].[AlarmRule] ADD [PresetId] INT NOT NULL;
        PRINT '表 AlarmRule 已添加 PresetId 字段。';
    END
    
    -- 如果 PresetId 字段存在但允许 NULL，修改为 NOT NULL
    IF EXISTS (
        SELECT * FROM INFORMATION_SCHEMA.COLUMNS 
        WHERE TABLE_NAME = 'AlarmRule' 
          AND COLUMN_NAME = 'PresetId'
          AND IS_NULLABLE = 'YES'
    )
    BEGIN
        -- 先更新所有 NULL 值为默认预设ID（如果有）
        DECLARE @DefaultPresetId INT;
        SELECT TOP 1 @DefaultPresetId = PresetId 
        FROM [dbo].[AlarmRulePreset] 
        WHERE IsDefault = 1 
        ORDER BY PresetId;
        
        IF @DefaultPresetId IS NOT NULL
        BEGIN
            UPDATE [dbo].[AlarmRule]
            SET [PresetId] = @DefaultPresetId
            WHERE [PresetId] IS NULL;
        END
        
        -- 修改列为 NOT NULL
        ALTER TABLE [dbo].[AlarmRule]
        ALTER COLUMN [PresetId] INT NOT NULL;
        PRINT '表 AlarmRule 的 PresetId 字段已修改为 NOT NULL。';
    END
    
    -- 如果 PresetId 字段存在但没有外键约束，添加外键约束
    IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE name = 'FK_AlarmRule_Preset')
    BEGIN
        ALTER TABLE [dbo].[AlarmRule]
        ADD CONSTRAINT [FK_AlarmRule_Preset]
        FOREIGN KEY ([PresetId])
        REFERENCES [dbo].[AlarmRulePreset]([PresetId])
        ON DELETE CASCADE;
        PRINT '表 AlarmRule 已添加外键约束 FK_AlarmRule_Preset。';
    END
END
GO

-- 创建 AlarmRulePreset 表（报警规则预设头，与运行库结构保持一致）
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[AlarmRulePreset]') AND type in (N'U'))
BEGIN
    CREATE TABLE [dbo].[AlarmRulePreset]
    (
        [PresetId]    INT IDENTITY(1,1) NOT NULL PRIMARY KEY, -- 预设主键
        [Name]        NVARCHAR(255) NOT NULL,                -- 预设名称
        [Description] NVARCHAR(500) NULL,                    -- 描述（可选）
        [CreatedAt]   DATETIME2 NOT NULL DEFAULT(GETDATE()), -- 创建时间
        [UpdatedAt]   DATETIME2 NOT NULL DEFAULT(GETDATE()), -- 更新时间
        [IsDefault]   BIT NOT NULL DEFAULT(0)                -- 是否为默认预设（全局唯一）
    );

    PRINT '表 AlarmRulePreset 创建成功！';
END
ELSE
BEGIN
    PRINT '表 AlarmRulePreset 已存在。';
END
GO

-- =============================================
-- 创建示例数据（可选，用于测试）
-- =============================================
-- 如果需要插入示例数据，取消下面的注释

-- INSERT INTO [dbo].[SensorData] (Temperature, Humidity, Timestamp)
-- VALUES 
--     (25.5, 65.2, GETDATE()),
--     (26.0, 66.0, DATEADD(MINUTE, -1, GETDATE())),
--     (24.8, 64.5, DATEADD(MINUTE, -2, GETDATE()));

-- INSERT INTO [dbo].[AlarmLog] (Message, Time)
-- VALUES 
--     ('温度超标: 31.5℃ > 30.0℃', GETDATE());

-- PRINT '示例数据插入成功！';
-- GO

-- =============================================
-- 验证数据库对象
-- =============================================
USE [TemperatureHumidityMonitor];
GO

PRINT '';
PRINT '========== 数据库初始化完成 ==========';
PRINT '';

-- 显示表信息
SELECT 
    TABLE_NAME AS '表名',
    (SELECT COUNT(*) FROM sys.indexes WHERE object_id = OBJECT_ID(TABLE_SCHEMA + '.' + TABLE_NAME)) AS '索引数量'
FROM INFORMATION_SCHEMA.TABLES
WHERE TABLE_TYPE = 'BASE TABLE'
ORDER BY TABLE_NAME;

-- 显示索引信息
SELECT 
    OBJECT_NAME(object_id) AS '表名',
    name AS '索引名',
    type_desc AS '索引类型'
FROM sys.indexes
WHERE object_id IN (OBJECT_ID('dbo.SensorData'), OBJECT_ID('dbo.AlarmLog'))
    AND name IS NOT NULL
ORDER BY object_id, name;

PRINT '';
PRINT '数据库初始化脚本执行完成！';
GO

