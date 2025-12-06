using System;
using System.IO;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace TemperatureHumidityMonitor.Models
{
    /// <summary>
    /// 配置管理器，负责加载和保存应用配置
    /// </summary>
    public class SettingsManager
    {
        private const string SettingsFileName = "appsettings.json";
        private AppSettings? _settings;

        /// <summary>
        /// 加载配置
        /// </summary>
        public async Task<AppSettings> LoadSettingsAsync()
        {
            if (_settings != null)
                return _settings;

            try
            {
                if (File.Exists(SettingsFileName))
                {
                    var json = await File.ReadAllTextAsync(SettingsFileName);
                    _settings = JsonConvert.DeserializeObject<AppSettings>(json) ?? CreateDefaultSettings();
                }
                else
                {
                    _settings = CreateDefaultSettings();
                    await SaveSettingsAsync(_settings);
                }
            }
            catch (Exception ex)
            {
                // 如果加载失败，使用默认配置
                _settings = CreateDefaultSettings();
                throw new InvalidOperationException($"无法加载配置文件: {ex.Message}", ex);
            }

            return _settings;
        }

        /// <summary>
        /// 保存配置
        /// </summary>
        public async Task SaveSettingsAsync(AppSettings settings)
        {
            try
            {
                var json = JsonConvert.SerializeObject(settings, Formatting.Indented);
                await File.WriteAllTextAsync(SettingsFileName, json);
                _settings = settings;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"无法保存配置文件: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// 获取当前配置（如果已加载）
        /// </summary>
        public AppSettings? GetCurrentSettings()
        {
            return _settings;
        }

        private AppSettings CreateDefaultSettings()
        {
            return new AppSettings
            {
                CommunicationType = "TCP",
                ModbusTcp = new ModbusTcpSettings
                {
                    IpAddress = "127.0.0.1",
                    Port = 502,
                    SlaveId = 1,
                    TemperatureRegisterAddress = 0,
                    HumidityRegisterAddress = 1,
                    TimeoutSeconds = 2,
                    MaxRetryCount = 3
                },
                ModbusRtu = new ModbusRtuSettings
                {
                    PortName = "COM1",
                    BaudRate = 9600,
                    DataBits = 8,
                    StopBits = System.IO.Ports.StopBits.One,
                    Parity = System.IO.Ports.Parity.None,
                    SlaveId = 1,
                    TemperatureRegisterAddress = 0,
                    HumidityRegisterAddress = 1,
                    TimeoutSeconds = 2,
                    MaxRetryCount = 3
                },
                Database = new DatabaseSettings
                {
                    ConnectionString = "Server=DESKTOP-H3K4GLR\\KING;AttachDbFilename=C:\\DB\\THMDB\\TemperatureHumidityMonitor.mdf;Database=TemperatureHumidityMonitor;Integrated Security=true;TrustServerCertificate=true;"
                },
                Thresholds = new ThresholdSettings
                {
                    TemperatureThreshold = 30.0m,
                    HumidityThreshold = 80.0m,
                    EnableSoundAlarm = true
                },
                PollingIntervalSeconds = 1
            };
        }
    }
}

