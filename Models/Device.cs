using System;

namespace TemperatureHumidityMonitor.Models
{
    /// <summary>
    /// 设备信息模型
    /// </summary>
    public class Device
    {
        public string DeviceId { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? Location { get; set; }
        public string? Model { get; set; }
        public string? Protocol { get; set; }
        public string? IpAddress { get; set; }
        public int? Port { get; set; }
        public byte? SlaveId { get; set; }
        public ushort? RegisterAddress { get; set; }
        public int? PollInterval { get; set; }
        public string Status { get; set; } = "离线";
        public DateTime? LastSeen { get; set; }
        public bool Enabled { get; set; } = true;
    }
}

