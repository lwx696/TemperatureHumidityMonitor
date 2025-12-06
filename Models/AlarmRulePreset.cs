using System;
using System.Collections.Generic;

namespace TemperatureHumidityMonitor.Models
{
    /// <summary>
    /// 报警规则预设模型
    /// 一个预设包含多个报警规则模板，可以一键加载并创建到 AlarmRule 表
    /// </summary>
    public class AlarmRulePreset
    {
        /// <summary>
        /// 预设ID（主键）
        /// </summary>
        public int PresetId { get; set; }

        /// <summary>
        /// 预设名称
        /// </summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// 预设描述
        /// </summary>
        public string? Description { get; set; }

        /// <summary>
        /// 创建时间
        /// </summary>
        public DateTime CreatedAt { get; set; } = DateTime.Now;

        /// <summary>
        /// 更新时间
        /// </summary>
        public DateTime UpdatedAt { get; set; } = DateTime.Now;

        /// <summary>
        /// 是否为当前使用的预设
        /// </summary>
        public bool IsDefault { get; set; } = false;

        /// <summary>
        /// 预设包含的规则模板列表
        /// </summary>
        public List<AlarmRuleTemplate> Rules { get; set; } = new List<AlarmRuleTemplate>();
    }

    /// <summary>
    /// 报警规则模板
    /// 用于预设中的规则定义（不包含RuleId，因为加载时会新建）
    /// </summary>
    public class AlarmRuleTemplate
    {
        /// <summary>
        /// 设备ID（可选，null表示全局规则）
        /// </summary>
        public string? DeviceId { get; set; }

        /// <summary>
        /// 监控参数（Temperature 或 Humidity）
        /// </summary>
        public string Parameter { get; set; } = string.Empty;

        /// <summary>
        /// 比较操作符（>, <, >=, <=, =, !=）
        /// </summary>
        public string Operator { get; set; } = ">";

        /// <summary>
        /// 阈值
        /// </summary>
        public decimal ThresholdValue { get; set; }

        /// <summary>
        /// 报警级别（预警、一般、严重）
        /// </summary>
        public string Level { get; set; } = "一般";

        /// <summary>
        /// 延迟秒数（防抖）
        /// </summary>
        public int DelaySeconds { get; set; } = 0;

        /// <summary>
        /// 是否启用（加载时是否启用）
        /// </summary>
        public bool Enabled { get; set; } = true;
    }
}

