using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using TemperatureHumidityMonitor.Models;

namespace TemperatureHumidityMonitor.Services
{
    /// <summary>
    /// 报警规则预设服务
    /// 负责预设的CRUD操作和加载预设到报警规则表
    /// </summary>
    public class AlarmRulePresetService
    {
        private readonly DatabaseConnectionManager _connectionManager;
        private readonly ConnectionPoolSettings _poolSettings;
        private readonly ILoggerService _logger;

        public AlarmRulePresetService(
            DatabaseConnectionManager connectionManager,
            ConnectionPoolSettings poolSettings,
            ILoggerService logger)
        {
            _connectionManager = connectionManager ?? throw new ArgumentNullException(nameof(connectionManager));
            _poolSettings = poolSettings ?? throw new ArgumentNullException(nameof(poolSettings));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        /// <summary>
        /// 获取所有预设
        /// </summary>
        public async Task<List<AlarmRulePreset>> GetAllPresetsAsync()
        {
            var presets = new List<AlarmRulePreset>();
            var presetIds = new List<int>();

            // 第一步：获取所有预设基本信息（关闭 Reader 后再加载规则）
            await _connectionManager.ExecuteWithHealthCheckAsync(async connection =>
            {
                const string sql = @"
                    SELECT PresetId, Name, Description, CreatedAt, UpdatedAt, ISNULL(IsDefault, 0) as IsDefault
                    FROM AlarmRulePreset
                    ORDER BY ISNULL(IsDefault, 0) DESC, UpdatedAt DESC";

                using var cmd = new SqlCommand(sql, connection)
                {
                    CommandTimeout = _poolSettings.CommandTimeout
                };

                using var reader = await cmd.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    var preset = new AlarmRulePreset
                    {
                        PresetId = reader.GetInt32(0),
                        Name = reader.GetString(1),
                        Description = reader.IsDBNull(2) ? null : reader.GetString(2),
                        CreatedAt = reader.GetDateTime(3),
                        UpdatedAt = reader.GetDateTime(4),
                        IsDefault = reader.GetBoolean(5),
                        Rules = new List<AlarmRuleTemplate>()
                    };

                    presets.Add(preset);
                    presetIds.Add(preset.PresetId);
                }

                return 0;
            });

            // 第二步：为每个预设加载规则（使用新的连接/命令）
            foreach (var preset in presets)
            {
                await _connectionManager.ExecuteWithHealthCheckAsync(async connection =>
                {
                    preset.Rules = await LoadPresetRulesAsync(connection, preset.PresetId);
                    return 0;
                });
            }

            return presets;
        }

        /// <summary>
        /// 根据ID获取预设
        /// </summary>
        public async Task<AlarmRulePreset?> GetPresetByIdAsync(int presetId)
        {
            AlarmRulePreset? preset = null;

            // 第一步：获取预设基本信息
            await _connectionManager.ExecuteWithHealthCheckAsync(async connection =>
            {
                const string sql = @"
                    SELECT PresetId, Name, Description, CreatedAt, UpdatedAt, ISNULL(IsDefault, 0) as IsDefault
                    FROM AlarmRulePreset
                    WHERE PresetId = @PresetId";

                using var cmd = new SqlCommand(sql, connection)
                {
                    CommandTimeout = _poolSettings.CommandTimeout
                };
                cmd.Parameters.AddWithValue("@PresetId", presetId);

                using var reader = await cmd.ExecuteReaderAsync();
                if (await reader.ReadAsync())
                {
                    preset = new AlarmRulePreset
                    {
                        PresetId = reader.GetInt32(0),
                        Name = reader.GetString(1),
                        Description = reader.IsDBNull(2) ? null : reader.GetString(2),
                        CreatedAt = reader.GetDateTime(3),
                        UpdatedAt = reader.GetDateTime(4),
                        IsDefault = reader.GetBoolean(5),
                        Rules = new List<AlarmRuleTemplate>()
                    };
                }

                return 0;
            });

            // 第二步：加载预设的规则（使用新的连接/命令）
            if (preset != null)
            {
                await _connectionManager.ExecuteWithHealthCheckAsync(async connection =>
                {
                    preset.Rules = await LoadPresetRulesAsync(connection, presetId);
                    return 0;
                });
            }

            return preset;
        }

        /// <summary>
        /// 加载预设的规则列表（从 AlarmRule 表读取，并映射为模板对象）
        /// </summary>
        private async Task<List<AlarmRuleTemplate>> LoadPresetRulesAsync(SqlConnection connection, int presetId)
        {
            var rules = new List<AlarmRuleTemplate>();

            const string sql = @"
                SELECT DeviceId, Parameter, Operator, ThresholdValue, Level, DelaySeconds, Enabled
                FROM AlarmRule
                WHERE PresetId = @PresetId
                ORDER BY RuleId";

            using var cmd = new SqlCommand(sql, connection);
            cmd.Parameters.AddWithValue("@PresetId", presetId);

            using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var deviceId = reader.IsDBNull(0) ? null : reader.GetString(0);
                var parameter = reader.GetString(1);
                var op = reader.GetString(2);
                var threshold = reader.GetDecimal(3);
                var level = reader.GetString(4);
                var duration = reader.GetInt32(5);
                var enabled = reader.GetBoolean(6);

                rules.Add(new AlarmRuleTemplate
                {
                    DeviceId = deviceId,
                    Parameter = parameter,
                    Operator = op,
                    ThresholdValue = threshold,
                    Level = level,
                    DelaySeconds = duration,
                    Enabled = enabled
                });
            }

            return rules;
        }

        /// <summary>
        /// 保存预设（新增或更新）
        /// </summary>
        public async Task<int> SavePresetAsync(AlarmRulePreset preset)
        {
            // 验证预设名称
            if (string.IsNullOrWhiteSpace(preset.Name))
            {
                throw new ArgumentException("预设名称不能为空", nameof(preset));
            }

            if (preset.Name.Length > 255)
            {
                throw new ArgumentException("预设名称长度不能超过 255 个字符", nameof(preset));
            }

            int presetId = preset.PresetId;

            await _connectionManager.ExecuteWithHealthCheckAsync(async connection =>
            {
                using var transaction = connection.BeginTransaction();
                try
                {
                    if (presetId == 0)
                    {
                        // 新增预设前检查名称是否已存在
                        const string checkNameSql = @"
                            SELECT COUNT(*) FROM AlarmRulePreset WHERE Name = @Name";
                        
                        using var checkCmd = new SqlCommand(checkNameSql, connection, transaction)
                        {
                            CommandTimeout = _poolSettings.CommandTimeout
                        };
                        checkCmd.Parameters.AddWithValue("@Name", preset.Name.Trim());
                        
                        var count = (int)await checkCmd.ExecuteScalarAsync();
                        if (count > 0)
                        {
                            transaction.Rollback();
                            throw new InvalidOperationException($"预设名称 \"{preset.Name}\" 已存在，请使用其他名称");
                        }

                        // 如果设置为默认预设，先清除其他预设的默认标记
                        if (preset.IsDefault)
                        {
                            const string clearDefaultSql = "UPDATE AlarmRulePreset SET IsDefault = 0";
                            using var clearDefaultCmd = new SqlCommand(clearDefaultSql, connection, transaction)
                            {
                                CommandTimeout = _poolSettings.CommandTimeout
                            };
                            await clearDefaultCmd.ExecuteNonQueryAsync();
                        }

                        // 新增预设
                        const string insertSql = @"
                            INSERT INTO AlarmRulePreset (Name, Description, CreatedAt, UpdatedAt, IsDefault)
                            VALUES (@Name, @Description, @CreatedAt, @UpdatedAt, @IsDefault);
                            SELECT CAST(SCOPE_IDENTITY() AS INT)";

                        using var insertCmd = new SqlCommand(insertSql, connection, transaction)
                        {
                            CommandTimeout = _poolSettings.CommandTimeout
                        };
                        insertCmd.Parameters.AddWithValue("@Name", preset.Name.Trim());
                        insertCmd.Parameters.AddWithValue("@Description", (object?)preset.Description ?? DBNull.Value);
                        insertCmd.Parameters.AddWithValue("@CreatedAt", preset.CreatedAt);
                        insertCmd.Parameters.AddWithValue("@UpdatedAt", preset.UpdatedAt);
                        insertCmd.Parameters.AddWithValue("@IsDefault", preset.IsDefault);

                        presetId = (int)await insertCmd.ExecuteScalarAsync();
                    }
                    else
                    {
                        // 更新预设前检查名称是否与其他预设冲突
                        const string checkNameSql = @"
                            SELECT COUNT(*) FROM AlarmRulePreset 
                            WHERE Name = @Name AND PresetId != @PresetId";
                        
                        using var checkCmd = new SqlCommand(checkNameSql, connection, transaction)
                        {
                            CommandTimeout = _poolSettings.CommandTimeout
                        };
                        checkCmd.Parameters.AddWithValue("@Name", preset.Name.Trim());
                        checkCmd.Parameters.AddWithValue("@PresetId", presetId);
                        
                        var count = (int)await checkCmd.ExecuteScalarAsync();
                        if (count > 0)
                        {
                            transaction.Rollback();
                            throw new InvalidOperationException($"预设名称 \"{preset.Name}\" 已被其他预设使用，请使用其他名称");
                        }

                        // 如果设置为默认预设，先清除其他预设的默认标记
                        if (preset.IsDefault)
                        {
                            const string clearDefaultSql = "UPDATE AlarmRulePreset SET IsDefault = 0 WHERE PresetId != @PresetId";
                            using var clearDefaultCmd = new SqlCommand(clearDefaultSql, connection, transaction)
                            {
                                CommandTimeout = _poolSettings.CommandTimeout
                            };
                            clearDefaultCmd.Parameters.AddWithValue("@PresetId", presetId);
                            await clearDefaultCmd.ExecuteNonQueryAsync();
                        }

                        // 更新预设
                        const string updateSql = @"
                            UPDATE AlarmRulePreset
                            SET Name = @Name, Description = @Description, UpdatedAt = @UpdatedAt, IsDefault = @IsDefault
                            WHERE PresetId = @PresetId";

                        using var updateCmd = new SqlCommand(updateSql, connection, transaction)
                        {
                            CommandTimeout = _poolSettings.CommandTimeout
                        };
                        updateCmd.Parameters.AddWithValue("@PresetId", presetId);
                        updateCmd.Parameters.AddWithValue("@Name", preset.Name.Trim());
                        updateCmd.Parameters.AddWithValue("@Description", (object?)preset.Description ?? DBNull.Value);
                        updateCmd.Parameters.AddWithValue("@UpdatedAt", DateTime.Now);
                        updateCmd.Parameters.AddWithValue("@IsDefault", preset.IsDefault);

                        await updateCmd.ExecuteNonQueryAsync();
                    }

                    // 注意：规则现在直接存储在 AlarmRule 表中，通过 PresetId 关联
                    // 预设的 Rules 属性仅用于显示和模板功能，不在这里保存
                    // 规则由用户通过界面直接添加到 AlarmRule 表

                    transaction.Commit();
                    _logger.Info($"预设保存成功: {preset.Name} (ID: {presetId}), 包含 {preset.Rules?.Count ?? 0} 条规则");
                }
                catch (Exception ex)
                {
                    transaction.Rollback();
                    _logger.Error($"保存预设失败: {preset.Name}, 错误: {ex.Message}", ex);
                    throw;
                }

                return 0;
            });

            return presetId;
        }

        /// <summary>
        /// 删除预设
        /// </summary>
        public async Task DeletePresetAsync(int presetId)
        {
            await _connectionManager.ExecuteWithHealthCheckAsync(async connection =>
            {
                const string sql = "DELETE FROM AlarmRulePreset WHERE PresetId = @PresetId";

                using var cmd = new SqlCommand(sql, connection)
                {
                    CommandTimeout = _poolSettings.CommandTimeout
                };
                cmd.Parameters.AddWithValue("@PresetId", presetId);

                await cmd.ExecuteNonQueryAsync();
                _logger.Info($"预设删除成功: ID {presetId}");

                return 0;
            });
        }

        /// <summary>
        /// 加载预设并创建报警规则到 AlarmRule 表
        /// </summary>
        public async Task<int> LoadPresetToRulesAsync(int presetId, AlarmRuleService alarmRuleService)
        {
            var preset = await GetPresetByIdAsync(presetId);
            if (preset == null || preset.Rules == null || preset.Rules.Count == 0)
            {
                return 0;
            }

            int createdCount = 0;
            foreach (var template in preset.Rules)
            {
                var rule = new AlarmRule
                {
                    DeviceId = template.DeviceId,
                    Parameter = template.Parameter,
                    Operator = template.Operator,
                    ThresholdValue = template.ThresholdValue,
                    Level = template.Level,
                    DelaySeconds = template.DelaySeconds,
                    Enabled = template.Enabled
                };

                await alarmRuleService.SaveRuleAsync(rule);
                createdCount++;
            }

            _logger.Info($"预设加载成功，创建了 {createdCount} 条报警规则");
            return createdCount;
        }
    }
}

