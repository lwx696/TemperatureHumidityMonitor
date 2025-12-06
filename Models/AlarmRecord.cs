using System;

namespace TemperatureHumidityMonitor.Models
{
    /// <summary>
    /// 报警记录模型
    /// </summary>
    public class AlarmRecord
    {
        public int Id { get; set; }
        public string? DeviceId { get; set; }
        public DateTime Time { get; set; }
        public string? AlarmType { get; set; }
        public string? Level { get; set; }
        public string Message { get; set; } = string.Empty;
        public decimal? Value { get; set; }
        public decimal? Threshold { get; set; }
        public bool IsAcknowledged { get; set; }
        public DateTime? AcknowledgeTime { get; set; }
        public string? AcknowledgeUser { get; set; }
    }
}

