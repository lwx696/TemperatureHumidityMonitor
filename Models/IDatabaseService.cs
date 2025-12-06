using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using TemperatureHumidityMonitor.Models;
using TemperatureHumidityMonitor.Services;

namespace TemperatureHumidityMonitor.Models
{
    /// <summary>
    /// 数据库服务接口
    /// </summary>
    public interface IDatabaseService : IDisposable
    {
        /// <summary>
        /// 初始化数据库（创建表和索引）
        /// </summary>
        Task InitializeDatabaseAsync();

        /// <summary>
        /// 保存传感器数据
        /// </summary>
        Task SaveSensorDataAsync(decimal temperature, decimal humidity, string? deviceId = null, string? rawData = null, string? qualityFlag = null);

        /// <summary>
        /// 保存报警记录
        /// </summary>
        Task SaveAlarmLogAsync(string message, string? deviceId = null, string? alarmType = null, string? level = null, decimal? value = null, decimal? threshold = null);

        /// <summary>
        /// 查询历史数据
        /// </summary>
        Task<List<SensorData>> QueryHistoryDataAsync(DateTime startDate, DateTime endDate);

        /// <summary>
        /// 查询报警历史记录
        /// </summary>
        Task<List<AlarmRecord>> QueryAlarmHistoryAsync(DateTime startDate, DateTime endDate);

        /// <summary>
        /// 确认指定报警（设置 IsAcknowledged/AcknowledgeTime/AcknowledgeUser）
        /// </summary>
        Task AcknowledgeAlarmAsync(int alarmId, string acknowledgeUser);

        /// <summary>
        /// 分页查询历史数据（数据库层面分页，性能更好）
        /// </summary>
        Task<PagedResult<SensorData>> QueryHistoryDataPagedAsync(DateTime startDate, DateTime endDate, int pageIndex, int pageSize, string? deviceId = null);

        /// <summary>
        /// 分页查询报警历史记录（数据库层面分页，性能更好）
        /// </summary>
        Task<PagedResult<AlarmRecord>> QueryAlarmHistoryPagedAsync(DateTime startDate, DateTime endDate, int pageIndex, int pageSize, string? deviceId = null);

        /// <summary>
        /// 更新设备最后通信时间
        /// </summary>
        Task UpdateDeviceLastSeenAsync(string deviceId);

        /// <summary>
        /// 获取或创建设备（如果不存在则创建）
        /// </summary>
        Task<Device?> GetOrCreateDeviceAsync(string deviceId, string? name = null, string? location = null, string? protocol = null, string? ipAddress = null, int? port = null, byte? slaveId = null);

        /// <summary>
        /// 获取报警规则服务实例
        /// </summary>
        AlarmRuleService? GetAlarmRuleService();

        /// <summary>
        /// 获取报警规则预设服务实例
        /// </summary>
        AlarmRulePresetService? GetAlarmRulePresetService();

        /// <summary>
        /// 查询所有设备
        /// </summary>
        Task<List<Device>> GetAllDevicesAsync();

        /// <summary>
        /// 根据设备ID获取设备
        /// </summary>
        Task<Device?> GetDeviceByIdAsync(string deviceId);

        /// <summary>
        /// 更新设备信息
        /// </summary>
        Task UpdateDeviceAsync(Device device);

        /// <summary>
        /// 删除设备
        /// </summary>
        Task DeleteDeviceAsync(string deviceId);

        /// <summary>
        /// 根据连接参数查找设备（TCP模式：根据IP、端口、从站ID；RTU模式：根据串口、波特率、从站ID）
        /// </summary>
        Task<Device?> FindDeviceByConnectionParamsAsync(string protocol, string? ipAddress, int? port, byte? slaveId, string? portName = null, int? baudRate = null);
    }
}

