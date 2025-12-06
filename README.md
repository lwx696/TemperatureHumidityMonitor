 工业级温湿度实时监控上位机系统

<div align="center">

![.NET](https://img.shields.io/badge/.NET-8.0-512BD4?logo=.net)
![WPF](https://img.shields.io/badge/WPF-Windows-0078D4)
![License](https://img.shields.io/badge/License-MIT-green)
![Status](https://img.shields.io/badge/Status-Production%20Ready-success)

**基于 C# + WPF + MVVM 架构的企业级温湿度实时监控解决方案**

支持 Modbus TCP/RTU 双协议 | 智能报警规则引擎 | 高性能数据库连接池 | 7天历史趋势分析

</div>

---

## 📋 目录

- [核心特性](#-核心特性)
- [技术架构](#-技术架构)
- [快速开始](#-快速开始)
- [功能详解](#-功能详解)
- [配置说明](#-配置说明)
- [数据库设计](#-数据库设计)
- [架构设计](#-架构设计)
- [常见问题](#-常见问题)

---

## ✨ 核心特性

### 🔌 通信层
- ✅ **双协议支持**：Modbus TCP / RTU 一键切换
- ✅ **智能重连**：指数退避策略，网络波动自动恢复
- ✅ **心跳检测**：实时监控连接健康度
- ✅ **超时保护**：2秒超时 + 3次重试机制
- ✅ **多设备管理**：支持同时连接多个设备

### 📊 数据采集与存储
- ✅ **高性能缓冲**：批量写入，减少数据库压力
- ✅ **连接池管理**：最大100连接，智能泄漏检测
- ✅ **数据完整性**：事务保证 + 自动备份
- ✅ **分页查询**：百万级数据秒级响应
- ✅ **自动归档**：历史数据定期归档，主表保持高效

### 🚨 智能报警系统
- ✅ **复合规则引擎**：支持温度、湿度多参数组合判断
- ✅ **四级报警**：正常 / 预警 / 一般 / 严重
- ✅ **延迟触发**：连续超限N秒才报警，避免误报
- ✅ **预设管理**：保存常用规则组合，一键切换
- ✅ **声音报警**：可配置系统提示音
- ✅ **防抖控制**：5秒内不重复报警

### 📈 数据可视化
- ✅ **7天趋势图**：温度/湿度双曲线对比
- ✅ **报警统计**：按日期统计报警次数，饼图展示类型分布
- ✅ **实时刷新**：数据流畅更新，UI零卡顿
- ✅ **导出功能**：CSV格式导出，支持Excel打开

### ⚙️ 系统优化
- ✅ **资源监控**：内存、线程、GC实时监控
- ✅ **性能优化**：UI节流、查询缓存、索引优化
- ✅ **日志系统**：NLog按天分割，支持多级别
- ✅ **配置持久化**：JSON配置文件，热重载

---

## 🛠 技术架构

### 核心技术栈

```
┌─────────────────────────────────────────────────────────────┐
│  展示层 (Presentation Layer)                                │
├─────────────────────────────────────────────────────────────┤
│  WPF (Windows Presentation Foundation)                     │
│  • MVVM Architecture (CommunityToolkit.Mvvm)               │
│  • LiveCharts2 (图表可视化)                                 │
│  • OxyPlot (报警统计图表)                                   │
│  • Material Design (现代化UI)                               │
└─────────────────────────────────────────────────────────────┘

┌─────────────────────────────────────────────────────────────┐
│  业务逻辑层 (Business Logic Layer)                          │
├─────────────────────────────────────────────────────────────┤
│  • 智能报警规则引擎 (AlarmRuleService)                      │
│  • 设备连接管理器 (DeviceConnectionManager)                │
│  • 数据完整性服务 (DataIntegrityService)                    │
│  • 查询优化服务 (QueryOptimizationService)                 │
│  • 资源监控服务 (ResourceMonitorService)                    │
└─────────────────────────────────────────────────────────────┘

┌─────────────────────────────────────────────────────────────┐
│  数据访问层 (Data Access Layer)                             │
├─────────────────────────────────────────────────────────────┤
│  • 数据库连接池 (DatabaseConnectionManager)                 │
│  • 数据归档服务 (DataArchiveService)                        │
│  • 数据迁移服务 (DatabaseMigrationService)                  │
│  • SQL Server (LocalDB / Express)                          │
└─────────────────────────────────────────────────────────────┘

┌─────────────────────────────────────────────────────────────┐
│  通信层 (Communication Layer)                               │
├─────────────────────────────────────────────────────────────┤
│  • NModbus4 (Modbus TCP/RTU)                               │
│  • System.IO.Ports (串口通信)                               │
│  • 自动重连机制 + 心跳检测                                  │
└─────────────────────────────────────────────────────────────┘
```

### 依赖包清单

| 包名 | 版本 | 用途 |
|------|------|------|
| `CommunityToolkit.Mvvm` | 8.2.2 | MVVM框架 |
| `Microsoft.Extensions.DependencyInjection` | 8.0.0 | 依赖注入 |
| `Microsoft.Extensions.Configuration.Json` | 8.0.0 | JSON配置 |
| `Microsoft.Data.SqlClient` | 5.1.5 | SQL Server |
| `NModbus4` | 2.0.5 | Modbus通信 |
| `NLog` | 5.2.8 | 日志记录 |
| `LiveChartsCore.SkiaSharpView.WPF` | 2.0.0 | 趋势图表 |
| `OxyPlot.Wpf` | 2.2.0 | 统计图表 |

---

## 🚀 快速开始

### 环境要求

- **操作系统**：Windows 10/11 (64-bit)
- **开发工具**：Visual Studio 2022 或 VS Code + C# 扩展
- **.NET SDK**：.NET 8.0 或更高版本
- **数据库**：SQL Server LocalDB (随VS安装) 或 SQL Server Express

### 安装步骤

#### 1️⃣ 克隆项目

```bash
git clone <repository-url>
cd 工业级温湿度实时监控上位机系统
```

#### 2️⃣ 还原依赖包

```bash
dotnet restore
```

#### 3️⃣ 配置数据库

编辑 `appsettings.json`，根据实际情况选择连接字符串：

**方式A：使用 SQL Server LocalDB（推荐）**
```json
{
  "Database": {
    "ConnectionString": "Server=(localdb)\\mssqllocaldb;Database=TemperatureHumidityMonitor;Integrated Security=true;TrustServerCertificate=true;"
  }
}
```

**方式B：使用 SQL Server Express**
```json
{
  "Database": {
    "ConnectionString": "Server=.\\SQLEXPRESS;Database=TemperatureHumidityMonitor;Integrated Security=true;TrustServerCertificate=true;"
  }
}
```

#### 4️⃣ 初始化数据库（可选）

程序首次运行会自动创建数据库表和索引。如需手动初始化：

```bash
sqlcmd -S (localdb)\mssqllocaldb -i Scripts\InitializeDatabase.sql
```

#### 5️⃣ 编译并运行

```bash
dotnet build
dotnet run
```

或在 Visual Studio 中按 F5 启动调试。

### 使用 Modbus Slave 模拟测试

1. **下载工具**：[Modbus Slave](https://www.modbustools.com/modbus_slave.html)

2. **配置模拟器**：
   - Connection → Connect（选择TCP/IP）
   - Setup → Slave Definition → ID: 1
   - 在寄存器 0 设置温度值（例如 250 = 25.0℃）
   - 在寄存器 1 设置湿度值（例如 650 = 65.0%）

3. **应用程序连接**：
   - 通信方式：TCP
   - IP地址：127.0.0.1
   - 端口：502
   - 从站ID：1
   - 点击"连接"按钮

---

## 📖 功能详解

### 1. Modbus 通信系统

#### TCP 模式
- 支持配置IP地址、端口(1-65535)、从站ID(1-247)
- 连接超时2秒自动重试，最多3次
- 指数退避重连：1s → 2s → 4s → 8s → 30s
- 心跳检测：每30秒发送测试读取，确保连接活性

#### RTU 模式
- 支持配置串口参数：
  - 端口名：COM1-COM256
  - 波特率：1200/2400/4800/9600/19200/38400/57600/115200
  - 数据位：7/8
  - 停止位：None/One/Two/OnePointFive
  - 校验位：None/Odd/Even/Mark/Space
- 串口自动扫描，列出可用端口
- 支持热拔插，设备断开后自动重连

### 2. 智能报警系统

#### 报警规则引擎
```
规则结构：
┌─────────────────────────────────────────────────┐
│ 设备ID: 全局 / Device-001                             │
│ 监控参数: Temperature / Humidity                      │
│ 操作符: > / >= / < / <= / == / !=                      │
│ 阈值: 30.0 (自定义)                                   │
│ 等级: 正常 / 预警 / 一般 / 严重                        │
│ 延迟时间: 0-3600 秒 (防误报)                        │
│ 启用状态: ✅ / ❌                                       │
└─────────────────────────────────────────────────┘
```

**示例场景**：
- 场景1：温度 > 35°C 持续 10秒 → 一般报警
- 场景2：温度 > 50°C 立即触发 → 严重报警
- 场景3：湿度 < 30% 持续 30秒 → 预警

#### 报警预设管理
- 保存常用规则组合为预设（例如"实验室模式"、"车间模式"）
- 一键加载预设，所有规则立即生效
- 复制、编辑、删除预设
- 显示当前激活预设，一目了然

### 3. 数据存储与查询

#### 高性能数据库
- **连接池**：最大100连接，自动回收
- **批量写入**：缓冲100条数据，每10秒刷新一次
- **参数化查询**：防SQL注入攻击
- **索引优化**：按时间 + 设备ID复合索引
- **存储过程**：批量插入使用TVP(表值参数)

#### 智能分页
```sql
-- 使用 OFFSET/FETCH 实现高效分页
SELECT * FROM SensorData 
WHERE Timestamp >= @StartDate AND Timestamp <= @EndDate
ORDER BY Timestamp DESC
OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
```

### 4. 数据可视化

#### 7天历史趋势
- 使用 **LiveCharts2** 绘制流畅曲线
- 双曲线对比：温度(红色) + 湿度(蓝色)
- 双 Y轴显示，单位自动标注
- 支持鼠标悬停显示详情
- 每小时采样点，168个数据点

#### 报警统计图表
- **柱状图**：按日期统计报警次数
- **饼图**：报警类型分布(温度/湿度/未知)
- 支持日期筛选、设备筛选
- 显示总报警次数、报警率等指标

### 5. 系统监控与优化

#### 资源监控
```
│ 内存使用: 128 MB          GC次数: Gen0=42, Gen1=12, Gen2=3 │
│ 线程数: 18                句柄数: 245                      │
│ 运行时间: 05:32:18         内存增长: +1.2 MB/小时             │
```

**自动告警**：
- 内存超过512MB → 黄色警告
- 内存增长>50MB/小时 → 疑似泄漏
- GC频繁(Gen2>10/分钟) → 性能警告

#### 性能优化
- **UI节流**：100ms内只更新一次，防高频刷新
- **查询缓存**：5分钟缓存，减少数据库压力
- **数据归档**：30天前数据自动归档
- **连接泄漏检测**：每分钟扫描，自动释放

---

## ⚙️ 配置说明

### appsettings.json 完整配置

```json
{
  "CommunicationType": "TCP",
  
  "ModbusTcp": {
    "IpAddress": "127.0.0.1",
    "Port": 502,
    "SlaveId": 1,
    "TemperatureRegisterAddress": 0,
    "HumidityRegisterAddress": 1,
    "TimeoutSeconds": 2,
    "MaxRetryCount": 3,
    "ReconnectStrategy": {
      "InitialIntervalSeconds": 1,
      "MaxIntervalSeconds": 30,
      "BackoffMultiplier": 2.0
    },
    "Heartbeat": {
      "Enabled": true,
      "IntervalSeconds": 30
    }
  },
  
  "ModbusRtu": {
    "PortName": "COM1",
    "BaudRate": 9600,
    "DataBits": 8,
    "StopBits": "One",
    "Parity": "None",
    "SlaveId": 1,
    "TemperatureRegisterAddress": 0,
    "HumidityRegisterAddress": 1,
    "TimeoutSeconds": 2,
    "MaxRetryCount": 3
  },
  
  "Database": {
    "ConnectionString": "Server=(localdb)\\mssqllocaldb;Database=TemperatureHumidityMonitor;Integrated Security=true;TrustServerCertificate=true;",
    "ConnectionPoolSettings": {
      "MaxPoolSize": 100,
      "MinPoolSize": 5,
      "CommandTimeout": 30
    },
    "DataArchive": {
      "Enabled": true,
      "RetentionDays": 30,
      "ArchiveIntervalHours": 24
    }
  },
  
  "Thresholds": {
    "TemperatureThreshold": 30.0,
    "HumidityThreshold": 80.0
  },
  
  "PollingIntervalSeconds": 1,
  
  "ResourceMonitor": {
    "MonitorIntervalSeconds": 60,
    "MemoryThresholdMB": 512,
    "EnableAutoGc": true
  }
}
```

### 配置项说明

| 配置项 | 默认值 | 说明 |
|---------|-------|------|
| `CommunicationType` | TCP | 通信方式：TCP/RTU |
| `TemperatureRegisterAddress` | 0 | 温度寄存器地址 |
| `HumidityRegisterAddress` | 1 | 湿度寄存器地址 |
| `TimeoutSeconds` | 2 | 读取超时时间 |
| `MaxRetryCount` | 3 | 最大重试次数 |
| `InitialIntervalSeconds` | 1 | 重连初始间隔 |
| `BackoffMultiplier` | 2.0 | 重连时间倍增系数 |
| `MaxPoolSize` | 100 | 连接池最大连接数 |
| `RetentionDays` | 30 | 数据保留天数 |
| `MemoryThresholdMB` | 512 | 内存告警阈值 |

---

## 🗄 数据库设计

### 核心数据表

#### SensorData (传感器数据表)

| 字段 | 类型 | 约束 | 说明 |
|------|------|------|------|
| `Id` | INT IDENTITY | PK | 主键 |
| `DeviceId` | NVARCHAR(50) | NULL | 设备ID |
| `Temperature` | DECIMAL(10,2) | NOT NULL | 温度值 (℃) |
| `Humidity` | DECIMAL(10,2) | NOT NULL | 湿度值 (%) |
| `Timestamp` | DATETIME2 | NOT NULL | 采集时间 |
| `RawData` | NVARCHAR(MAX) | NULL | 原始数据 |
| `QualityFlag` | NVARCHAR(50) | NULL | 数据质量标志 |

**索引**：
- `IX_SensorData_Timestamp_DeviceId` (Timestamp DESC, DeviceId)

#### AlarmLog (报警日志表)

| 字段 | 类型 | 约束 | 说明 |
|------|------|------|------|
| `Id` | INT IDENTITY | PK | 主键 |
| `DeviceId` | NVARCHAR(50) | NULL | 设备ID |
| `Message` | NVARCHAR(500) | NOT NULL | 报警消息 |
| `Time` | DATETIME2 | NOT NULL | 报警时间 |
| `AlarmType` | NVARCHAR(50) | NULL | 报警类型 (Temperature/Humidity) |
| `Level` | NVARCHAR(50) | NULL | 报警级别 (预警/一般/严重) |
| `Value` | DECIMAL(10,2) | NULL | 当前值 |
| `Threshold` | DECIMAL(10,2) | NULL | 阈值 |
| `IsAcknowledged` | BIT | DEFAULT 0 | 是否已确认 |
| `AcknowledgeTime` | DATETIME2 | NULL | 确认时间 |
| `AcknowledgeUser` | NVARCHAR(50) | NULL | 确认用户 |

**索引**：
- `IX_AlarmLog_Time_DeviceId` (Time DESC, DeviceId)
- `IX_AlarmLog_Level_Time` (Level, Time DESC)

#### AlarmRule (报警规则表)

| 字段 | 类型 | 约束 | 说明 |
|------|------|------|------|
| `RuleId` | INT IDENTITY | PK | 主键 |
| `PresetId` | INT | FK, NOT NULL | 关联预设ID |
| `DeviceId` | NVARCHAR(50) | NULL | 设备ID (全局规则为NULL) |
| `Parameter` | NVARCHAR(50) | NOT NULL | 监控参数 (Temperature/Humidity) |
| `Operator` | NVARCHAR(10) | DEFAULT '>' | 操作符 (>/>=/</<=/==/!=) |
| `ThresholdValue` | DECIMAL(10,2) | NOT NULL | 阈值 |
| `Level` | NVARCHAR(50) | DEFAULT '一般' | 报警级别 |
| `DelaySeconds` | INT | DEFAULT 0 | 延迟触发时间 |
| `Enabled` | BIT | DEFAULT 1 | 是否启用 |

**外键**：
- `FK_AlarmRule_Preset` → `AlarmRulePreset(PresetId)` ON DELETE CASCADE

#### AlarmRulePreset (报警规则预设表)

| 字段 | 类型 | 约束 | 说明 |
|------|------|------|------|
| `PresetId` | INT IDENTITY | PK | 主键 |
| `Name` | NVARCHAR(255) | NOT NULL | 预设名称 |
| `Description` | NVARCHAR(500) | NULL | 预设描述 |
| `CreatedAt` | DATETIME2 | DEFAULT GETDATE() | 创建时间 |
| `UpdatedAt` | DATETIME2 | DEFAULT GETDATE() | 更新时间 |
| `IsDefault` | BIT | DEFAULT 0 | 是否为当前激活预设 |

**索引**：
- `IX_AlarmRulePreset_UpdatedAt` (UpdatedAt DESC)

#### Device (设备表)

| 字段 | 类型 | 约束 | 说明 |
|------|------|------|------|
| `DeviceId` | NVARCHAR(50) | PK | 设备ID |
| `Name` | NVARCHAR(255) | NULL | 设备名称 |
| `Location` | NVARCHAR(255) | NULL | 设备位置 |
| `Model` | NVARCHAR(100) | NULL | 设备型号 |
| `Protocol` | NVARCHAR(50) | NULL | 通信协议 (TCP/RTU) |
| `IpAddress` | NVARCHAR(50) | NULL | IP地址 (TCP模式) |
| `Port` | INT | NULL | 端口 (TCP模式) |
| `SlaveId` | TINYINT | NULL | 从站ID |
| `RegisterAddress` | SMALLINT | NULL | 寄存器地址 |
| `PollInterval` | INT | NULL | 轮询间隔 (秒) |
| `Status` | NVARCHAR(50) | DEFAULT '离线' | 设备状态 |
| `LastSeen` | DATETIME2 | NULL | 最后通信时间 |
| `Enabled` | BIT | DEFAULT 1 | 是否启用 |

---

## 🏗 架构设计

### MVVM 模式

```
┌─────────────────────────────────────────────────────┐
│                    View (XAML)                         │
│  ┌────────────────────────────────────────────┐  │
│  │  • MainWindow.xaml                         │  │
│  │  • DataVisualizationWindow.xaml            │  │
│  │  • AlarmStatisticsWindow.xaml              │  │
│  │  • DeviceManagementWindow.xaml             │  │
│  └────────────────────────────────────────────┘  │
│                         ↑ Data Binding                  │
│                         ↓ Commands                     │
│  ┌────────────────────────────────────────────┐  │
│  │              ViewModel                      │  │
│  │  • MainViewModel                           │  │
│  │  • DataVisualizationViewModel             │  │
│  │  • AlarmStatisticsViewModel               │  │
│  │  • DeviceManagementViewModel              │  │
│  └────────────────────────────────────────────┘  │
│                         ↑ 调用服务                      │
│                         ↓ 返回数据                      │
│  ┌────────────────────────────────────────────┐  │
│  │              Model + Services               │  │
│  │  • ModbusTcpClientService                 │  │
│  │  • ModbusRtuClientService                 │  │
│  │  • DatabaseService                        │  │
│  │  • AlarmRuleService                       │  │
│  │  • DeviceConnectionManager                │  │
│  └────────────────────────────────────────────┘  │
└─────────────────────────────────────────────────────┘
```

### 依赖注入 (DI)

```csharp
// App.xaml.cs
services.AddSingleton<ILoggerService, LoggerService>();
services.AddSingleton<IDatabaseService, DatabaseService>();
services.AddSingleton<AlarmRuleService>();
services.AddSingleton<DeviceConnectionManager>();
services.AddTransient<MainViewModel>();
```

### 设计模式

- **单例模式**：数据库连接管理器、日志服务
- **工厂模式**：Modbus服务创建 (TCP/RTU切换)
- **观察者模式**：事件驱动 (DataReceived, ConnectionChanged)
- **策略模式**：重连策略 (Linear/Exponential Backoff)
- **仓储模式**：数据访问层 (DatabaseService, AlarmRuleService)

### 异常处理

```csharp
// 全局异常捕获 (App.xaml.cs)
DispatcherUnhandledException += (s, e) => {
    _logger.Error($"未处理异常: {e.Exception.Message}");
    e.Handled = true;
};

// 异步方法异常处理
try {
    await _modbusService.ConnectTcpAsync(ip, port, slaveId);
} catch (TimeoutException) {
    // 超时处理
} catch (Exception ex) {
    _logger.Error($"连接失败: {ex.Message}");
}
```

---

## ❓ 常见问题

### 1. 数据库连接失败

**问题**：`Cannot open database "TemperatureHumidityMonitor" requested by the login.`

**解决**：
```bash
# 检查 LocalDB 是否运行
sqllocaldb info mssqllocaldb

# 如果未启动，手动启动
sqllocaldb start mssqllocaldb

# 执行初始化脚本
sqlcmd -S (localdb)\mssqllocaldb -i Scripts\InitializeDatabase.sql
```

### 2. Modbus 连接超时

**问题**：`Connection timed out after 2 seconds`

**原因**：
- Modbus Slave 未启动
- IP地址或端口配置错误
- 防火墙阻止

**解决**：
1. 检查 Modbus Slave 运行状态
2. 确认端口502未被占用：`netstat -ano | findstr 502`
3. 关闭防火墙或添加例外

### 3. 串口打不开 (RTU模式)

**问题**：`The port 'COM1' does not exist.`

**解决**：
1. 查看可用串口：设备管理器 → 端口 (COM 和 LPT)
2. 确认串口未被其他程序占用
3. 检查串口驱动是否正常

### 4. 数据不显示

**问题**：温湿度显示为“—”

**原因**：
- 未连接Modbus设备
- 寄存器地址配置错误
- 从站ID不匹配

**解决**：
1. 点击“连接”按钮并检查连接状态
2. 检查日志文件：`logs/log_<date>.txt`
3. 确认寄存器地址与Modbus Slave一致

### 5. 内存持续增长

**问题**：运行一段时间后内存占用过高

**解决**：
1. 启用自动GC：`appsettings.json` → `ResourceMonitor.EnableAutoGc = true`
2. 手动触发GC：资源监控区 → “强制GC”按钮
3. 减少缓存时间：修改 `QueryOptimization.CacheDurationMinutes`

### 6. 报警日志过多

**问题**：温度在阈值附近波动，产生大量报警

**解决**：
1. 增加报警延迟：报警规则管理 → 设置 `DelaySeconds = 30`
2. 调整阈值：略微高于正常值
3. 使用预警级别：设置两个阈值（预警 + 严重）

---

## 📦 项目结构

```
工业级温湿度实时监控上位机系统/
├── Models/                        # 数据模型 + 通信服务
│   ├── AppSettings.cs             # 应用配置模型
│   ├── SensorData.cs              # 传感器数据模型
│   ├── AlarmRecord.cs             # 报警记录模型
│   ├── AlarmRule.cs               # 报警规则模型
│   ├── Device.cs                  # 设备模型
│   ├── ModbusTcpClientService.cs  # Modbus TCP服务
│   ├── ModbusRtuClientService.cs  # Modbus RTU服务
│   ├── DatabaseService.cs         # 数据库服务
│   ├── DatabaseConnectionManager.cs # 连接池管理器
│   └── DataIntegrityService.cs    # 数据完整性服务
├── ViewModels/                    # MVVM视图模型
│   ├── MainViewModel.cs           # 主窗口VM
│   ├── DataVisualizationViewModel.cs # 7天趋势图VM
│   ├── AlarmStatisticsViewModel.cs   # 报警统计VM
│   └── DeviceManagementViewModel.cs  # 设备管理VM
├── Views/                         # WPF视图
│   ├── MainWindow.xaml            # 主窗口
│   ├── DataVisualizationWindow.xaml # 7天趋势图
│   ├── AlarmStatisticsWindow.xaml   # 报警统计窗口
│   └── DeviceManagementWindow.xaml  # 设备管理窗口
├── Services/                      # 业务服务层
│   ├── AlarmRuleService.cs        # 报警规则服务
│   ├── AlarmRulePresetService.cs  # 预设管理服务
│   ├── DeviceConnectionManager.cs # 设备连接管理
│   ├── DataArchiveService.cs      # 数据归档服务
│   ├── QueryOptimizationService.cs # 查询优化服务
│   ├── ResourceMonitorService.cs  # 资源监控服务
│   ├── UIThrottleService.cs       # UI节流服务
│   ├── LoggerService.cs           # NLog日志服务
│   └── DatabaseMigrationService.cs # 数据库迁移服务
├── Converters/                    # XAML值转换器
│   ├── AlarmLevelConverter.cs     # 报警级别颜色转换
│   └── InverseBooleanConverter.cs # 布尔值反转
├── Scripts/                       # SQL脚本
│   └── InitializeDatabase.sql     # 数据库初始化脚本
├── appsettings.json               # 配置文件
├── NLog.config                    # 日志配置
└── TemperatureHumidityMonitor.csproj # 项目文件
```

---

## 📝 开发计划

### 已完成 ✅
- [x] Modbus TCP/RTU 双协议支持
- [x] 智能报警规则引擎
- [x] 7天历史趋势分析
- [x] 报警历史统计图表
- [x] 多设备同时管理
- [x] 高性能数据库连接池
- [x] 资源监控与GC优化

### 计划中 🚧
- [ ] Web API接口（RESTful）
- [ ] 远程监控页面（Web端）
- [ ] 短信/邮件报警通知
- [ ] 多语言支持（中/英）
- [ ] 数据导出Excel格式
- [ ] 自定义报表生成

---

## 👥 贡献指南

欢迎提交 Issue 和 Pull Request！

1. Fork 项目
2. 创建功能分支：`git checkout -b feature/AmazingFeature`
3. 提交修改：`git commit -m 'Add some AmazingFeature'`
4. 推送分支：`git push origin feature/AmazingFeature`
5. 发起 Pull Request

---

## 📜 许可证

MIT License - 详见 [LICENSE](LICENSE) 文件

---

## 🔗 相关链接

- [NModbus GitHub](https://github.com/NModbus/NModbus)
- [Modbus协议规范](https://modbus.org/specs.php)
- [WPF官方文档](https://docs.microsoft.com/zh-cn/dotnet/desktop/wpf/)
- [SQL Server LocalDB](https://docs.microsoft.com/zh-cn/sql/database-engine/configure-windows/sql-server-express-localdb)

---

<div align="center">

**如有问题，请查看日志文件或提交 Issue**

⭐ **如果这个项目对你有帮助，请给一个 Star!** ⭐

</div>