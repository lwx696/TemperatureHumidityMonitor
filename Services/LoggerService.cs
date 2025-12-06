using System;
using NLog;

namespace TemperatureHumidityMonitor.Services
{
    /// <summary>
    /// NLog 日志服务实现
    /// </summary>
    public class LoggerService : ILoggerService
    {
        private readonly Logger _logger;

        public LoggerService()
        {
            _logger = LogManager.GetCurrentClassLogger();
        }

        public void Info(string message)
        {
            _logger.Info(message);
        }

        public void Warning(string message)
        {
            _logger.Warn(message);
        }

        public void Error(string message)
        {
            _logger.Error(message);
        }

        public void Error(string message, Exception exception)
        {
            _logger.Error(exception, message);
        }
    }
}

