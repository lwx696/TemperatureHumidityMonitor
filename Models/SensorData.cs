using System;

namespace TemperatureHumidityMonitor.Models
{
    /// <summary>
    /// 传感器数据模型
    /// </summary>
    public class SensorData
    {
        public int Id { get; set; }
        public string? DeviceId { get; set; }
        public decimal Temperature { get; set; }
        public decimal Humidity { get; set; }
        public DateTime Timestamp { get; set; }
        public string? RawData { get; set; }
        public string? QualityFlag { get; set; }
    }
}

