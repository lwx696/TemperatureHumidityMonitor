using System;

namespace TemperatureHumidityMonitor.Models
{
    /// <summary>
    /// 报警规则模型
    /// </summary>
    public class AlarmRule
    {
        public int RuleId { get; set; }
        /// <summary>
        /// 关联的预设ID（必须，所有规则必须归属于一个预设）
        /// </summary>
        public int PresetId { get; set; }
        public string? DeviceId { get; set; }
        public string Parameter { get; set; } = string.Empty; // Temperature 或 Humidity
        public string Operator { get; set; } = ">"; // >, <, >=, <=
        public decimal ThresholdValue { get; set; }
        public string Level { get; set; } = "一般"; // 预警、一般、严重
        public int DelaySeconds { get; set; } = 0; // 持续超限多少秒才报警（防抖）
        public bool Enabled { get; set; } = true;
    }
}

