using System;
using System.Threading;
using System.Threading.Tasks;

namespace TemperatureHumidityMonitor.Models
{
    /// <summary>
    /// Modbus 通信服务抽象接口（支持 TCP 和 RTU）
    /// </summary>
    public interface IModbusCommunicationService : IDisposable
    {
        /// <summary>
        /// 数据接收事件（温度, 湿度）
        /// </summary>
        event EventHandler<(decimal temperature, decimal humidity)>? DataReceived;

        /// <summary>
        /// 连接状态改变事件（旧版，保持向后兼容）
        /// </summary>
        event EventHandler<bool>? ConnectionChanged;

        /// <summary>
        /// 连接状态改变事件（新版，提供详细状态）
        /// </summary>
        event EventHandler<ConnectionStatus>? ConnectionStatusChanged;

        /// <summary>
        /// 错误发生事件
        /// </summary>
        event EventHandler<string>? ErrorOccurred;

        /// <summary>
        /// 是否已连接（保持向后兼容）
        /// </summary>
        bool IsConnected { get; }

        /// <summary>
        /// 当前连接状态
        /// </summary>
        ConnectionStatus Status { get; }

        /// <summary>
        /// 连接 Modbus 设备（TCP 方式）
        /// </summary>
        Task<bool> ConnectTcpAsync(string ipAddress, int port, byte slaveId, CancellationToken cancellationToken = default);

        /// <summary>
        /// 连接 Modbus 设备（RTU 串口方式）
        /// </summary>
        Task<bool> ConnectRtuAsync(string portName, int baudRate, int dataBits, System.IO.Ports.StopBits stopBits, System.IO.Ports.Parity parity, byte slaveId, CancellationToken cancellationToken = default);

        /// <summary>
        /// 断开连接
        /// </summary>
        Task DisconnectAsync();

        /// <summary>
        /// 开始定时轮询
        /// </summary>
        Task StartPollingAsync(ushort temperatureRegister, ushort humidityRegister, int intervalSeconds, int timeoutSeconds, CancellationToken cancellationToken = default);

        /// <summary>
        /// 停止轮询
        /// </summary>
        Task StopPollingAsync();
    }

    /// <summary>
    /// 保持向后兼容的别名
    /// </summary>
    [Obsolete("请使用 IModbusCommunicationService")]
    public interface IModbusClientService : IModbusCommunicationService
    {
        /// <summary>
        /// 连接 Modbus 设备（向后兼容方法，内部调用 ConnectTcpAsync）
        /// </summary>
        Task<bool> ConnectAsync(string ipAddress, int port, byte slaveId, CancellationToken cancellationToken = default);
    }
}

