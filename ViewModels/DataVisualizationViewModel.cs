using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using LiveChartsCore.Defaults;
using SkiaSharp;
using TemperatureHumidityMonitor.Models;
using TemperatureHumidityMonitor.Services;

namespace TemperatureHumidityMonitor.ViewModels
{
    /// <summary>
    /// 数据可视化ViewModel
    /// </summary>
    public partial class DataVisualizationViewModel : ObservableObject
    {
        private readonly IDatabaseService _databaseService;
        private readonly ILoggerService _logger;
        private readonly DispatcherTimer _updateTimer;
        private readonly int _maxDataPoints = 60; // 最多显示60个数据点（1分钟）

        [ObservableProperty]
        private ObservableCollection<ISeries> _temperatureSeries = new();

        [ObservableProperty]
        private ObservableCollection<ISeries> _humiditySeries = new();

        [ObservableProperty]
        private ObservableCollection<ISeries> _combinedSeries = new();

        [ObservableProperty]
        private Axis[] _xAxes = Array.Empty<Axis>();

        [ObservableProperty]
        private Axis[] _temperatureYAxes = Array.Empty<Axis>();

        [ObservableProperty]
        private Axis[] _humidityYAxes = Array.Empty<Axis>();

        [ObservableProperty]
        private Axis[] _combinedYAxes = Array.Empty<Axis>();

        [ObservableProperty]
        private string _statusMessage = "就绪";

        [ObservableProperty]
        private bool _isRealTimeMode = true;

        [ObservableProperty]
        private DateTime _startTime = DateTime.Now.AddHours(-1);

        [ObservableProperty]
        private DateTime _endTime = DateTime.Now;

        [ObservableProperty]
        private string? _selectedDeviceId;

        [ObservableProperty]
        private decimal _avgTemperature;

        [ObservableProperty]
        private decimal _maxTemperature;

        [ObservableProperty]
        private decimal _minTemperature;

        [ObservableProperty]
        private decimal _avgHumidity;

        [ObservableProperty]
        private decimal _maxHumidity;

        [ObservableProperty]
        private decimal _minHumidity;

        private readonly ObservableCollection<DateTimePoint> _temperatureData = new();
        private readonly ObservableCollection<DateTimePoint> _humidityData = new();

        public DataVisualizationViewModel(IDatabaseService databaseService, ILoggerService logger)
        {
            _databaseService = databaseService;
            _logger = logger;

            InitializeCharts();

            // 初始化实时更新定时器
            _updateTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _updateTimer.Tick += async (s, e) => await UpdateRealTimeDataAsync();
        }

        /// <summary>
        /// 初始化图表
        /// </summary>
        private void InitializeCharts()
        {
            // 温度图表
            TemperatureSeries = new ObservableCollection<ISeries>
            {
                new LineSeries<DateTimePoint>
                {
                    Values = _temperatureData,
                    Name = "温度",
                    Stroke = new SolidColorPaint(SKColors.Red, 2),
                    Fill = new SolidColorPaint(SKColors.Red.WithAlpha(50)),
                    GeometrySize = 4,
                    LineSmoothness = 0.5,
                    Mapping = (point, index) => new(point.DateTime.Ticks, point.Value)
                }
            };

            // 湿度图表
            HumiditySeries = new ObservableCollection<ISeries>
            {
                new LineSeries<DateTimePoint>
                {
                    Values = _humidityData,
                    Name = "湿度",
                    Stroke = new SolidColorPaint(SKColors.Blue, 2),
                    Fill = new SolidColorPaint(SKColors.Blue.WithAlpha(50)),
                    GeometrySize = 4,
                    LineSmoothness = 0.5,
                    Mapping = (point, index) => new(point.DateTime.Ticks, point.Value)
                }
            };

            // 组合图表
            CombinedSeries = new ObservableCollection<ISeries>
            {
                new LineSeries<DateTimePoint>
                {
                    Values = _temperatureData,
                    Name = "温度 (°C)",
                    Stroke = new SolidColorPaint(SKColors.Red, 2),
                    GeometrySize = 3,
                    ScalesYAt = 0,
                    Mapping = (point, index) => new(point.DateTime.Ticks, point.Value)
                },
                new LineSeries<DateTimePoint>
                {
                    Values = _humidityData,
                    Name = "湿度 (%)",
                    Stroke = new SolidColorPaint(SKColors.Blue, 2),
                    GeometrySize = 3,
                    ScalesYAt = 1,
                    Mapping = (point, index) => new(point.DateTime.Ticks, point.Value)
                }
            };

            // X轴配置
            XAxes = new[]
            {
                new Axis
                {
                    Labeler = value => new DateTime((long)value).ToString("HH:mm:ss"),
                    LabelsRotation = 15,
                    SeparatorsPaint = new SolidColorPaint(SKColors.LightGray.WithAlpha(100))
                }
            };

            // 温度Y轴配置
            TemperatureYAxes = new[]
            {
                new Axis
                {
                    Name = "温度 (°C)",
                    NamePaint = new SolidColorPaint(SKColors.Red),
                    LabelsPaint = new SolidColorPaint(SKColors.Red),
                    SeparatorsPaint = new SolidColorPaint(SKColors.LightGray.WithAlpha(100))
                }
            };

            // 湿度Y轴配置
            HumidityYAxes = new[]
            {
                new Axis
                {
                    Name = "湿度 (%)",
                    NamePaint = new SolidColorPaint(SKColors.Blue),
                    LabelsPaint = new SolidColorPaint(SKColors.Blue),
                    SeparatorsPaint = new SolidColorPaint(SKColors.LightGray.WithAlpha(100))
                }
            };

            // 组合图表Y轴配置（双Y轴）
            CombinedYAxes = new[]
            {
                new Axis
                {
                    Name = "温度 (°C)",
                    NamePaint = new SolidColorPaint(SKColors.Red),
                    LabelsPaint = new SolidColorPaint(SKColors.Red),
                    SeparatorsPaint = new SolidColorPaint(SKColors.LightGray.WithAlpha(100)),
                    Position = LiveChartsCore.Measure.AxisPosition.Start
                },
                new Axis
                {
                    Name = "湿度 (%)",
                    NamePaint = new SolidColorPaint(SKColors.Blue),
                    LabelsPaint = new SolidColorPaint(SKColors.Blue),
                    SeparatorsPaint = new SolidColorPaint(SKColors.Transparent),
                    Position = LiveChartsCore.Measure.AxisPosition.End,
                    ShowSeparatorLines = false
                }
            };
        }

        /// <summary>
        /// 启动实时模式
        /// </summary>
        [RelayCommand]
        private void StartRealTime()
        {
            IsRealTimeMode = true;
            _updateTimer.Start();
            StatusMessage = "实时模式已启动";
            _logger.Info("启动实时数据可视化");
        }

        /// <summary>
        /// 停止实时模式
        /// </summary>
        [RelayCommand]
        private void StopRealTime()
        {
            IsRealTimeMode = false;
            _updateTimer.Stop();
            StatusMessage = "实时模式已停止";
            _logger.Info("停止实时数据可视化");
        }

        /// <summary>
        /// 加载历史趋势数据
        /// </summary>
        [RelayCommand]
        private async Task LoadHistoricalTrendAsync()
        {
            try
            {
                StatusMessage = "正在加载历史趋势数据...";

                var result = await _databaseService.QueryHistoryDataPagedAsync(
                    StartTime, EndTime, 0, 1000, SelectedDeviceId);

                _temperatureData.Clear();
                _humidityData.Clear();

                foreach (var item in result.Data.OrderBy(d => d.Timestamp))
                {
                    var point = new DateTimePoint(item.Timestamp, (double)item.Temperature);
                    _temperatureData.Add(point);

                    var humPoint = new DateTimePoint(item.Timestamp, (double)item.Humidity);
                    _humidityData.Add(point);
                }

                // 计算统计数据
                CalculateStatistics(result.Data);

                StatusMessage = $"已加载 {result.Data.Count} 条历史数据";
                _logger.Info($"加载历史趋势数据: {result.Data.Count} 条");
            }
            catch (Exception ex)
            {
                StatusMessage = $"加载失败: {ex.Message}";
                _logger.Error($"加载历史趋势数据失败: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// 更新实时数据
        /// </summary>
        private async Task UpdateRealTimeDataAsync()
        {
            try
            {
                var endTime = DateTime.Now;
                var startTime = endTime.AddMinutes(-1);

                var result = await _databaseService.QueryHistoryDataPagedAsync(
                    startTime, endTime, 0, _maxDataPoints, SelectedDeviceId);

                _temperatureData.Clear();
                _humidityData.Clear();

                foreach (var item in result.Data.OrderBy(d => d.Timestamp))
                {
                    _temperatureData.Add(new DateTimePoint(item.Timestamp, (double)item.Temperature));
                    _humidityData.Add(new DateTimePoint(item.Timestamp, (double)item.Humidity));
                }

                // 计算统计数据
                if (result.Data.Count > 0)
                {
                    CalculateStatistics(result.Data);
                }
            }
            catch (Exception ex)
            {
                _logger.Warning($"更新实时数据失败: {ex.Message}");
            }
        }

        /// <summary>
        /// 计算统计数据
        /// </summary>
        private void CalculateStatistics(List<SensorData> data)
        {
            if (data.Count == 0)
                return;

            AvgTemperature = data.Average(d => d.Temperature);
            MaxTemperature = data.Max(d => d.Temperature);
            MinTemperature = data.Min(d => d.Temperature);

            AvgHumidity = data.Average(d => d.Humidity);
            MaxHumidity = data.Max(d => d.Humidity);
            MinHumidity = data.Min(d => d.Humidity);
        }

        /// <summary>
        /// 清空图表
        /// </summary>
        [RelayCommand]
        private void ClearCharts()
        {
            _temperatureData.Clear();
            _humidityData.Clear();
            StatusMessage = "图表已清空";
        }

        /// <summary>
        /// 导出图表数据
        /// </summary>
        [RelayCommand]
        private async Task ExportChartDataAsync()
        {
            try
            {
                if (_temperatureData.Count == 0)
                {
                    StatusMessage = "没有数据可导出";
                    return;
                }

                StatusMessage = "正在导出数据...";

                // 让用户选择保存位置
                var saveFileDialog = new Microsoft.Win32.SaveFileDialog
                {
                    Filter = "CSV文件 (*.csv)|*.csv",
                    FileName = $"ChartData_{DateTime.Now:yyyyMMdd_HHmmss}.csv",
                    DefaultExt = ".csv"
                };

                if (saveFileDialog.ShowDialog() == true)
                {
                    await Task.Run(() =>
                    {
                        using (var writer = new System.IO.StreamWriter(saveFileDialog.FileName, false, System.Text.Encoding.UTF8))
                        {
                            // 写入CSV头
                            writer.WriteLine("时间,温度(°C),湿度(%)");

                            // 写入数据
                            for (int i = 0; i < _temperatureData.Count; i++)
                            {
                                var tempPoint = _temperatureData[i];
                                var humPoint = i < _humidityData.Count ? _humidityData[i] : null;

                                var timeStr = tempPoint.DateTime.ToString("yyyy-MM-dd HH:mm:ss");
                                var tempStr = tempPoint.Value.ToString("F2");
                                var humStr = humPoint?.Value.ToString("F2") ?? "";

                                writer.WriteLine($"{timeStr},{tempStr},{humStr}");
                            }
                        }
                    });

                    StatusMessage = $"导出成功: {saveFileDialog.FileName}";
                    _logger.Info($"导出图表数据成功: {_temperatureData.Count} 条记录");
                    System.Windows.MessageBox.Show($"数据已导出至:\n{saveFileDialog.FileName}", "导出成功", 
                        System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
                }
                else
                {
                    StatusMessage = "已取消导出";
                }
            }
            catch (Exception ex)
            {
                StatusMessage = $"导出失败: {ex.Message}";
                _logger.Error($"导出图表数据失败: {ex.Message}", ex);
                System.Windows.MessageBox.Show($"导出失败: {ex.Message}", "错误", 
                    System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            }
        }
    }

    /// <summary>
    /// 时间点数据
    /// </summary>
    public class DateTimePoint
    {
        public DateTime DateTime { get; set; }
        public double Value { get; set; }

        public DateTimePoint(DateTime dateTime, double value)
        {
            DateTime = dateTime;
            Value = value;
        }
    }
}
