using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using TemperatureHumidityMonitor.Models;
using TemperatureHumidityMonitor.Services;

namespace TemperatureHumidityMonitor.Services
{
    /// <summary>
    /// 报警规则服务：从数据库读取和管理报警规则
    /// </summary>
    public class AlarmRuleService
    {
        private readonly DatabaseConnectionManager _connectionManager;
        private readonly ILoggerService _logger;
        private List<AlarmRule>? _cachedRules;
        private int _cachedDefaultPresetId = 0; // 缓存的默认预设ID
        private DateTime _lastCacheTime = DateTime.MinValue;
        private readonly TimeSpan _cacheTimeout = TimeSpan.FromMinutes(5); // 缓存5分钟
        private readonly object _cacheLock = new();

        public AlarmRuleService(DatabaseConnectionManager connectionManager, ILoggerService logger)
        {
            _connectionManager = connectionManager ?? throw new ArgumentNullException(nameof(connectionManager));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        /// <summary>
        /// 获取默认预设的所有启用的报警规则（用于实时报警检测）
        /// </summary>
        public async Task<List<AlarmRule>> GetEnabledRulesAsync(string? deviceId = null)
        {
            // 检查缓存是否有效
            lock (_cacheLock)
            {
                if (_cachedRules != null && 
                    _cachedDefaultPresetId > 0 && 
                    DateTime.Now - _lastCacheTime < _cacheTimeout)
                {
                    // 从缓存返回：只返回默认预设的启用规则
                    var filteredRules = _cachedRules
                        .Where(r => r.Enabled && r.PresetId == _cachedDefaultPresetId)
                        .ToList();

                    if (deviceId != null)
                    {
                        // 过滤设备特定的规则和全局规则（DeviceId为NULL）
                        filteredRules = filteredRules
                            .Where(r => r.DeviceId == null || r.DeviceId == deviceId)
                            .ToList();
                    }

                    _logger.Info($"从缓存获取默认预设(ID:{_cachedDefaultPresetId})的启用规则: {filteredRules.Count} 条");
                    return filteredRules;
                }
            }

            // 缓存失效，重新从数据库加载
            var defaultPresetId = await GetDefaultPresetIdAsync();
            if (defaultPresetId == 0)
            {
                _logger.Warning("未找到默认预设（IsDefault=1），返回空规则列表。请在'报警规则预设管理'中设置默认预设。");
                return new List<AlarmRule>();
            }
            
            var rules = await LoadRulesFromDatabaseAsync();
            
            lock (_cacheLock)
            {
                _cachedRules = rules;
                _cachedDefaultPresetId = defaultPresetId;
                _lastCacheTime = DateTime.Now;
            }

            // 应用过滤：只返回默认预设的启用规则
            var result = rules
                .Where(r => r.Enabled && r.PresetId == defaultPresetId)
                .ToList();

            if (deviceId != null)
            {
                result = result
                    .Where(r => r.DeviceId == null || r.DeviceId == deviceId)
                    .ToList();
            }

            _logger.Info($"从数据库加载默认预设(ID:{defaultPresetId})的启用规则: {result.Count} 条（总规则数: {rules.Count}）");
            return result;
        }

        /// <summary>
        /// 获取所有报警规则（包括启用和禁用的）
        /// </summary>
        public async Task<List<AlarmRule>> GetAllRulesAsync(string? deviceId = null, int? presetId = null)
        {
            var rules = await LoadRulesFromDatabaseAsync();
            
            if (presetId.HasValue)
            {
                // 过滤指定预设的规则
                rules = rules.Where(r => r.PresetId == presetId.Value).ToList();
            }
            
            if (deviceId != null)
            {
                // 过滤设备特定的规则和全局规则（DeviceId为NULL）
                rules = rules
                    .Where(r => r.DeviceId == null || r.DeviceId == deviceId)
                    .ToList();
            }
            
            return rules;
        }
        
        /// <summary>
        /// 根据预设ID获取规则
        /// </summary>
        public async Task<List<AlarmRule>> GetRulesByPresetIdAsync(int presetId)
        {
            try
            {
                var allRules = await LoadRulesFromDatabaseAsync();
                var filteredRules = allRules.Where(r => r.PresetId == presetId).ToList();
                
                _logger.Info($"根据预设ID {presetId} 过滤规则: 总规则数={allRules.Count}, 匹配规则数={filteredRules.Count}");
                
                return filteredRules;
            }
            catch (Exception ex)
            {
                _logger.Error($"根据预设ID获取规则失败: PresetId={presetId}, 错误: {ex.Message}", ex);
                throw;
            }
        }
        
        /// <summary>
        /// 根据规则ID获取规则
        /// </summary>
        public async Task<AlarmRule?> GetRuleByIdAsync(int ruleId)
        {
            var rules = await LoadRulesFromDatabaseAsync();
            return rules.FirstOrDefault(r => r.RuleId == ruleId);
        }
        
        /// <summary>
        /// 保存报警规则（新增或更新）
        /// </summary>
        public async Task SaveRuleAsync(AlarmRule rule)
        {
            try
            {
                await _connectionManager.ExecuteWithHealthCheckAsync(async connection =>
                {
                    if (rule.RuleId == 0)
                    {
                        // 新增规则
                        const string insertSql = @"
                            INSERT INTO AlarmRule (PresetId, DeviceId, Parameter, Operator, ThresholdValue, Level, DelaySeconds, Enabled)
                            VALUES (@PresetId, @DeviceId, @Parameter, @Operator, @ThresholdValue, @Level, @DelaySeconds, @Enabled);
                            SELECT CAST(SCOPE_IDENTITY() AS INT);";
                        
                        using var cmd = new SqlCommand(insertSql, connection);
                        cmd.Parameters.AddWithValue("@PresetId", rule.PresetId); // PresetId 必须提供
                        cmd.Parameters.AddWithValue("@DeviceId", (object?)rule.DeviceId ?? DBNull.Value);
                        cmd.Parameters.AddWithValue("@Parameter", rule.Parameter);
                        cmd.Parameters.AddWithValue("@Operator", rule.Operator);
                        cmd.Parameters.AddWithValue("@ThresholdValue", rule.ThresholdValue);
                        cmd.Parameters.AddWithValue("@Level", rule.Level);
                        cmd.Parameters.AddWithValue("@DelaySeconds", rule.DelaySeconds);
                        cmd.Parameters.AddWithValue("@Enabled", rule.Enabled);
                        
                        var newId = Convert.ToInt32(await cmd.ExecuteScalarAsync());
                        rule.RuleId = newId;
                        _logger.Info($"新增报警规则成功: RuleId={newId}, PresetId={rule.PresetId}, Parameter={rule.Parameter}, Threshold={rule.ThresholdValue}");
                    }
                    else
                    {
                        // 更新规则
                        const string updateSql = @"
                            UPDATE AlarmRule 
                            SET PresetId = @PresetId, DeviceId = @DeviceId, Parameter = @Parameter, Operator = @Operator, 
                                ThresholdValue = @ThresholdValue, Level = @Level, DelaySeconds = @DelaySeconds, Enabled = @Enabled
                            WHERE RuleId = @RuleId";
                        
                        using var cmd = new SqlCommand(updateSql, connection);
                        cmd.Parameters.AddWithValue("@RuleId", rule.RuleId);
                        cmd.Parameters.AddWithValue("@PresetId", rule.PresetId);
                        cmd.Parameters.AddWithValue("@DeviceId", (object?)rule.DeviceId ?? DBNull.Value);
                        cmd.Parameters.AddWithValue("@Parameter", rule.Parameter);
                        cmd.Parameters.AddWithValue("@Operator", rule.Operator);
                        cmd.Parameters.AddWithValue("@ThresholdValue", rule.ThresholdValue);
                        cmd.Parameters.AddWithValue("@Level", rule.Level);
                        cmd.Parameters.AddWithValue("@DelaySeconds", rule.DelaySeconds);
                        cmd.Parameters.AddWithValue("@Enabled", rule.Enabled);
                        
                        await cmd.ExecuteNonQueryAsync();
                        _logger.Info($"更新报警规则成功: RuleId={rule.RuleId}, PresetId={rule.PresetId}, Parameter={rule.Parameter}, Threshold={rule.ThresholdValue}");
                    }
                    
                    // 清除缓存，强制重新加载
                    ClearCache();
                    
                    return 0;
                });
            }
            catch (Exception ex)
            {
                _logger.Error($"保存报警规则失败: {ex.Message}", ex);
                throw;
            }
        }
        
        /// <summary>
        /// 删除报警规则
        /// </summary>
        public async Task DeleteRuleAsync(int ruleId)
        {
            try
            {
                await _connectionManager.ExecuteWithHealthCheckAsync(async connection =>
                {
                    const string sql = "DELETE FROM AlarmRule WHERE RuleId = @RuleId";
                    
                    using var cmd = new SqlCommand(sql, connection);
                    cmd.Parameters.AddWithValue("@RuleId", ruleId);
                    
                    var rowsAffected = await cmd.ExecuteNonQueryAsync();
                    if (rowsAffected > 0)
                    {
                        _logger.Info($"删除报警规则成功: RuleId={ruleId}");
                        // 清除缓存，强制重新加载
                        ClearCache();
                    }
                    else
                    {
                        _logger.Warning($"删除报警规则失败: RuleId={ruleId}，规则不存在");
                    }
                    
                    return 0;
                });
            }
            catch (Exception ex)
            {
                _logger.Error($"删除报警规则失败: {ex.Message}", ex);
                throw;
            }
        }
        
        /// <summary>
        /// 从数据库加载所有报警规则
        /// </summary>
        private async Task<List<AlarmRule>> LoadRulesFromDatabaseAsync()
        {
            try
            {
                return await _connectionManager.ExecuteWithHealthCheckAsync(async connection =>
                {
                    var rules = new List<AlarmRule>();

                    const string sql = @"
                        SELECT RuleId, PresetId, DeviceId, Parameter, Operator, ThresholdValue, Level, DelaySeconds, Enabled
                        FROM AlarmRule
                        ORDER BY RuleId";

                    using var cmd = new SqlCommand(sql, connection);
                    using var reader = await cmd.ExecuteReaderAsync();

                    while (await reader.ReadAsync())
                    {
                        var presetId = reader.IsDBNull(1) ? 0 : reader.GetInt32(1);
                        
                        // 如果 PresetId 为 NULL 或 0，记录警告（这种情况不应该发生，但为了健壮性处理）
                        if (presetId == 0)
                        {
                            _logger.Warning($"发现未关联预设的规则: RuleId={reader.GetInt32(0)}");
                        }
                        
                        rules.Add(new AlarmRule
                        {
                            RuleId = reader.GetInt32(0),
                            PresetId = presetId,
                            DeviceId = reader.IsDBNull(2) ? null : reader.GetString(2),
                            Parameter = reader.GetString(3),
                            Operator = reader.GetString(4),
                            ThresholdValue = reader.GetDecimal(5),
                            Level = reader.GetString(6),
                            DelaySeconds = reader.GetInt32(7),
                            Enabled = reader.GetBoolean(8)
                        });
                    }

                    _logger.Info($"从数据库加载了 {rules.Count} 条报警规则");
                    return rules;
                });
            }
            catch (Exception ex)
            {
                _logger.Warning($"加载报警规则失败: {ex.Message}，将使用空规则列表");
                return new List<AlarmRule>();
            }
        }

        /// <summary>
        /// 获取默认预设ID（IsDefault = 1）
        /// </summary>
        private async Task<int> GetDefaultPresetIdAsync()
        {
            try
            {
                return await _connectionManager.ExecuteWithHealthCheckAsync(async connection =>
                {
                    const string sql = "SELECT TOP 1 PresetId FROM AlarmRulePreset WHERE IsDefault = 1";
                    using var cmd = new SqlCommand(sql, connection);
                    var result = await cmd.ExecuteScalarAsync();
                    
                    if (result == null || result == DBNull.Value)
                    {
                        _logger.Warning("未找到默认预设（IsDefault=1）");
                        return 0;
                    }
                    
                    var presetId = Convert.ToInt32(result);
                    _logger.Info($"默认预设ID: {presetId}");
                    return presetId;
                });
            }
            catch (Exception ex)
            {
                _logger.Error($"获取默认预设ID失败: {ex.Message}", ex);
                return 0;
            }
        }

        /// <summary>
        /// 清除缓存，强制重新加载
        /// </summary>
        public void ClearCache()
        {
            lock (_cacheLock)
            {
                _cachedRules = null;
                _cachedDefaultPresetId = 0;
                _lastCacheTime = DateTime.MinValue;
            }
            _logger.Info("报警规则缓存已清除（包括默认预设ID）");
        }

        /// <summary>
        /// 检查值是否满足报警规则条件
        /// </summary>
        public static bool CheckRuleCondition(decimal value, string op, decimal threshold)
        {
            return op switch
            {
                ">" => value > threshold,
                ">=" => value >= threshold,
                "<" => value < threshold,
                "<=" => value <= threshold,
                "=" => value == threshold,
                "!=" => value != threshold,
                _ => false
            };
        }

        /// <summary>
        /// 根据参数名称获取对应的值
        /// </summary>
        public static decimal GetParameterValue(string parameter, decimal temperature, decimal humidity)
        {
            return parameter.ToUpper() switch
            {
                "TEMPERATURE" => temperature,
                "HUMIDITY" => humidity,
                _ => throw new ArgumentException($"未知的参数名称: {parameter}")
            };
        }
    }
}
