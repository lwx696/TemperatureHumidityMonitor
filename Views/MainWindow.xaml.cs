using System;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using TemperatureHumidityMonitor.Services;
using TemperatureHumidityMonitor.ViewModels;
using TemperatureHumidityMonitor.Models;

namespace TemperatureHumidityMonitor.Views
{
    /// <summary>
    /// MainWindow.xaml 的交互逻辑
    /// </summary>
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            try
            {
                InitializeComponent();
                
                // 显式设置窗口属性，确保窗口控制按钮显示
                this.WindowStyle = WindowStyle.SingleBorderWindow;
                this.ResizeMode = ResizeMode.CanResize;
                this.WindowState = WindowState.Normal;
                this.AllowsTransparency = false;
                this.ShowInTaskbar = true;
                
                // 在窗口加载后再次确认窗口属性
                this.Loaded += MainWindow_Loaded;

                // 创建服务容器
                var services = new ServiceCollection();
                
                // 注册服务
                services.AddSingleton<ILoggerService, LoggerService>();
                var logger = new LoggerService();
                logger.Info("开始初始化 MainWindow...");
                
                var settingsManager = new SettingsManager();
                services.AddSingleton<SettingsManager>(settingsManager);
                
                // 尝试同步加载配置，但不阻塞太久
                try
                {
                    // 使用 ConfigureAwait(false) 避免死锁，设置超时
                    var loadTask = settingsManager.LoadSettingsAsync();
                    if (!loadTask.Wait(TimeSpan.FromSeconds(5)))
                    {
                        logger.Warning("加载配置文件超时，使用默认配置");
                    }
                }
                catch (Exception ex)
                {
                    // 如果加载失败，使用默认配置，记录日志
                    logger.Warning($"加载配置文件失败，将使用默认配置: {ex.Message}");
                }
                
                // 注册 Modbus 通信服务工厂
                services.AddSingleton<Func<string, IModbusCommunicationService>>(sp =>
                {
                    var svcLogger = sp.GetRequiredService<ILoggerService>();
                    return (string communicationType) =>
                    {
                        return communicationType switch
                        {
                            "TCP" => new ModbusTcpClientService(svcLogger),
                            "RTU" => new ModbusRtuClientService(svcLogger),
                            _ => throw new ArgumentException($"不支持的通信类型: {communicationType}")
                        };
                    };
                });
                
                // 获取当前配置（用于后续服务创建）
                var currentSettings = settingsManager.GetCurrentSettings();
                
                // 配置 GC 优化
                if (currentSettings?.GcOptimization?.Enabled ?? true)
                {
                    ConfigureGcOptimization(currentSettings?.GcOptimization ?? new Models.GcOptimizationSettings(), logger);
                }
                
                // DatabaseService - 使用配置中的连接字符串和连接池设置
                services.AddSingleton<IDatabaseService>(sp =>
                {
                    var svcLogger = sp.GetRequiredService<ILoggerService>();
                    // 从 SettingsManager 获取连接字符串和连接池设置
                    var connectionString = currentSettings?.Database?.ConnectionString
                        ?? "Server=DESKTOP-H3K4GLR\\KING;AttachDbFilename=C:\\DB\\THMDB\\TemperatureHumidityMonitor.mdf;Database=TemperatureHumidityMonitor;Integrated Security=true;TrustServerCertificate=true;";
                    var poolSettings = currentSettings?.Database?.ConnectionPool ?? new Models.ConnectionPoolSettings();
                    var dataIntegritySettings = currentSettings?.Database?.DataIntegrity ?? new Models.DataIntegritySettings();
                    var dataArchiveSettings = currentSettings?.Database?.DataArchive ?? new Models.DataArchiveSettings();
                    svcLogger.Info($"数据库连接字符串、连接池配置、数据完整性配置和数据归档配置已加载");
                    return new DatabaseService(connectionString, svcLogger, poolSettings, dataIntegritySettings, dataArchiveSettings);
                });
                
                // 资源监控服务 - 需要先创建，因为 MainViewModel 需要它
                var resourceMonitor = new ResourceMonitorService(logger, currentSettings?.ResourceMonitor ?? new Models.ResourceMonitorSettings());
                if (currentSettings?.ResourceMonitor?.Enabled ?? true)
                {
                    resourceMonitor.StartMonitoring();
                }
                services.AddSingleton<ResourceMonitorService>(resourceMonitor);
                
                services.AddSingleton<MainViewModel>(sp =>
                {
                    var modbusFactory = sp.GetRequiredService<Func<string, IModbusCommunicationService>>();
                    var dbService = sp.GetRequiredService<IDatabaseService>();
                    var svcLogger = sp.GetRequiredService<ILoggerService>();
                    var settingsMgr = sp.GetRequiredService<SettingsManager>();
                    var resMonitor = sp.GetRequiredService<ResourceMonitorService>();
                    return new MainViewModel(modbusFactory, dbService, svcLogger, settingsMgr, resMonitor);
                });

                _serviceProvider = services.BuildServiceProvider();
                logger.Info("服务容器构建完成");

                // 设置 DataContext
                try
                {
                    DataContext = _serviceProvider.GetRequiredService<MainViewModel>();
                    logger.Info("MainViewModel 创建成功");
                }
                catch (Exception ex)
                {
                    // 如果初始化失败，显示错误信息
                    logger.Error($"创建 MainViewModel 失败: {ex.Message}", ex);
                    MessageBox.Show(
                        $"程序初始化失败:\n{ex.Message}\n\n堆栈跟踪:\n{ex.StackTrace}\n\n详细信息请查看日志文件。",
                        "初始化错误",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                    
                    // 不关闭程序，让用户看到错误信息
                }
            }
            catch (Exception ex)
            {
                // 最后的异常捕获
                try
                {
                    var logger = new LoggerService();
                    logger.Error($"MainWindow 构造函数异常: {ex.Message}", ex);
                    MessageBox.Show(
                        $"程序初始化发生严重错误:\n{ex.Message}\n\n堆栈跟踪:\n{ex.StackTrace}",
                        "严重错误",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                }
                catch
                {
                    // 如果连日志都无法记录，直接显示消息框
                    MessageBox.Show(
                        $"程序初始化发生严重错误:\n{ex.Message}",
                        "严重错误",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                }
            }
        }

        private ServiceProvider? _serviceProvider;
        
        /// <summary>
        /// 窗口加载事件处理
        /// </summary>
        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            // 确保窗口属性正确设置（注意：AllowsTransparency 不能在窗口显示后修改）
            this.WindowStyle = WindowStyle.SingleBorderWindow;
            this.ResizeMode = ResizeMode.CanResize;
            // AllowsTransparency 只能在窗口显示前设置，已在构造函数中设置，此处不再设置
        }

        /// <summary>
        /// 配置 GC 优化
        /// </summary>
        private void ConfigureGcOptimization(Models.GcOptimizationSettings settings, ILoggerService logger)
        {
            try
            {
                // 注意：GC 模式通常在应用程序启动时通过运行时配置设置
                // 这里我们只能记录配置，实际的 GC 模式需要在运行时配置文件中设置
                logger.Info($"GC 优化配置: 服务器GC={settings.ServerGc}, 并发GC={settings.ConcurrentGc}, " +
                           $"定期GC间隔={settings.PeriodicGcIntervalMinutes}分钟, " +
                           $"内存压力阈值={settings.MemoryPressureThresholdMB}MB");
                
                // 如果启用了定期 GC，启动定时器
                if (settings.PeriodicGcIntervalMinutes > 0)
                {
                    var gcTimer = new System.Threading.Timer(_ =>
                    {
                        try
                        {
                            var process = System.Diagnostics.Process.GetCurrentProcess();
                            var memoryMB = process.WorkingSet64 / (1024 * 1024);
                            
                            if (memoryMB > settings.MemoryPressureThresholdMB)
                            {
                                logger.Info($"内存使用达到 {memoryMB} MB，触发定期 GC");
                                System.GC.Collect();
                                System.GC.WaitForPendingFinalizers();
                                System.GC.Collect();
                            }
                        }
                        catch (Exception ex)
                        {
                            logger.Warning($"定期 GC 失败: {ex.Message}");
                        }
                    }, null, TimeSpan.FromMinutes(settings.PeriodicGcIntervalMinutes),
                       TimeSpan.FromMinutes(settings.PeriodicGcIntervalMinutes));
                }
            }
            catch (Exception ex)
            {
                logger.Warning($"配置 GC 优化失败: {ex.Message}");
            }
        }

        protected override void OnClosed(System.EventArgs e)
        {
            // 清理资源
            try
            {
                // 清理资源监控服务
                if (_serviceProvider != null)
                {
                    var resourceMonitor = _serviceProvider.GetService<ResourceMonitorService>();
                    resourceMonitor?.Dispose();
                }
                
                if (DataContext is MainViewModel viewModel)
                {
                    // 清理服务（ViewModel 内部会处理通信服务的清理）
                    if (_serviceProvider != null)
                    {
                        _serviceProvider.Dispose();
                    }
                }
            }
            catch (Exception ex)
            {
                // 记录清理错误，但不阻止关闭
                try
                {
                    var logger = new LoggerService();
                    logger.Warning($"清理资源时出错: {ex.Message}");
                }
                catch
                {
                    // 忽略日志错误
                }
            }

            base.OnClosed(e);
        }
    }
}

