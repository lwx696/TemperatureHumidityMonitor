using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using TemperatureHumidityMonitor.Services;

namespace TemperatureHumidityMonitor
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        private readonly ILoggerService _logger;

        public App()
        {
            // 创建日志目录
            var logDirectory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs");
            if (!Directory.Exists(logDirectory))
            {
                Directory.CreateDirectory(logDirectory);
            }

            _logger = new LoggerService();

            // 全局异常处理
            this.DispatcherUnhandledException += App_DispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += CurrentDomain_UnhandledException;
            TaskScheduler.UnobservedTaskException += TaskScheduler_UnobservedTaskException;
        }

        private void TaskScheduler_UnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
        {
            _logger.Error("未观察到的任务异常", e.Exception);
            e.SetObserved(); // 标记为已处理，避免进程终止
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            _logger.Info("应用程序启动");
        }

        protected override void OnExit(ExitEventArgs e)
        {
            _logger.Info("应用程序退出");
            base.OnExit(e);
        }

        private void App_DispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            _logger.Error("未处理的 UI 线程异常", e.Exception);
            MessageBox.Show(
                $"发生未处理的异常:\n{e.Exception.Message}\n\n详细信息请查看日志文件。",
                "错误",
                MessageBoxButton.OK,
                MessageBoxImage.Error);

            // 标记异常已处理，程序继续运行
            e.Handled = true;
        }

        private void CurrentDomain_UnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            if (e.ExceptionObject is Exception ex)
            {
                _logger.Error("未处理的应用程序域异常", ex);
            }
            else
            {
                _logger.Error($"未处理的应用程序域异常: {e.ExceptionObject}");
            }
        }
    }
}

