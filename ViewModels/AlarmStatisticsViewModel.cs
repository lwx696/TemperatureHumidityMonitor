using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Series;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using TemperatureHumidityMonitor.Models;

namespace TemperatureHumidityMonitor.ViewModels
{
    public partial class AlarmStatisticsViewModel : ObservableObject
    {
        private readonly IDatabaseService _databaseService;

        [ObservableProperty]
        private DateTime startDate = DateTime.Now.AddDays(-30);

        [ObservableProperty]
        private DateTime endDate = DateTime.Now;

        [ObservableProperty]
        private string selectedDevice = "全部设备";

        [ObservableProperty]
        private List<string> availableDevices = new();

        [ObservableProperty]
        private PlotModel alarmTrendPlotModel = null!;

        [ObservableProperty]
        private PlotModel alarmTypePiePlotModel = null!;

        [ObservableProperty]
        private int totalAlarmCount;

        [ObservableProperty]
        private int temperatureAlarmCount;

        [ObservableProperty]
        private int humidityAlarmCount;

        [ObservableProperty]
        private int criticalAlarmCount;

        [ObservableProperty]
        private double alarmRate;

        public AlarmStatisticsViewModel(IDatabaseService databaseService)
        {
            _databaseService = databaseService;
            
            InitializePlotModels();
            _ = LoadAvailableDevicesAsync();
            _ = LoadLast30DaysAsync();
        }

        private void InitializePlotModels()
        {
            // Alarm Trend Chart - No title
            AlarmTrendPlotModel = new PlotModel();
            AlarmTrendPlotModel.Axes.Add(new CategoryAxis
            {
                Position = AxisPosition.Bottom,
                Title = "Date",
                Angle = -45,
                FontSize = 11
            });
            AlarmTrendPlotModel.Axes.Add(new LinearAxis
            {
                Position = AxisPosition.Left,
                Title = "Count",
                MajorGridlineStyle = LineStyle.Solid,
                MinorGridlineStyle = LineStyle.Dot,
                Minimum = 0
            });

            // Alarm Type Pie Chart - No title
            AlarmTypePiePlotModel = new PlotModel();
        }

        private async Task LoadAvailableDevicesAsync()
        {
            try
            {
                var devices = await _databaseService.GetAllDevicesAsync();
                AvailableDevices = new List<string> { "全部设备" };
                AvailableDevices.AddRange(devices.Select(d => d.DeviceId));
            }
            catch (Exception ex)
            {
                Console.WriteLine($"加载设备列表失败: {ex.Message}");
            }
        }

        [RelayCommand]
        private async Task LoadLast30DaysAsync()
        {
            StartDate = DateTime.Now.AddDays(-30);
            EndDate = DateTime.Now;
            await QueryStatisticsAsync();
        }

        [RelayCommand]
        private async Task QueryStatisticsAsync()
        {
            try
            {
                string? deviceId = SelectedDevice == "全部设备" ? null : SelectedDevice;
                var result = await _databaseService.QueryAlarmHistoryPagedAsync(StartDate, EndDate, 0, 100000, deviceId);

                if (result == null || result.Data == null || !result.Data.Any())
                {
                    ClearStatistics();
                    return;
                }

                var alarms = result.Data.ToList();
                CalculateStatistics(alarms);
                UpdateTrendChart(alarms);
                UpdatePieChart(alarms);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"查询统计数据失败: {ex.Message}");
                ClearStatistics();
            }
        }

        private void CalculateStatistics(List<AlarmRecord> alarms)
        {
            TotalAlarmCount = alarms.Count;
            
            // 支持中英文报警类型匹配
            TemperatureAlarmCount = alarms.Count(a => 
                a.AlarmType?.Contains("温度") == true || 
                a.AlarmType?.Equals("Temperature", StringComparison.OrdinalIgnoreCase) == true);
                
            HumidityAlarmCount = alarms.Count(a => 
                a.AlarmType?.Contains("湿度") == true || 
                a.AlarmType?.Equals("Humidity", StringComparison.OrdinalIgnoreCase) == true);
                
            CriticalAlarmCount = alarms.Count(a => a.Level == "严重" || a.Level == "Critical");

            // 计算报警率（假设每分钟一次采集）
            var days = (EndDate - StartDate).Days + 1;
            var expectedSamples = days * 24 * 60; // 每分钟采集
            AlarmRate = expectedSamples > 0 ? (double)TotalAlarmCount / expectedSamples * 100 : 0;
        }

        private void UpdateTrendChart(List<AlarmRecord> alarms)
        {
            // 按日期分组统计
            var dailyStats = alarms
                .GroupBy(a => a.Time.Date)
                .Select(g => new
                {
                    Date = g.Key,
                    Count = g.Count()
                })
                .OrderBy(x => x.Date)
                .ToList();

            var lineSeries = new LineSeries
            {
                Title = "报警次数",
                Color = OxyColors.Red,
                StrokeThickness = 2,
                MarkerType = MarkerType.Circle,
                MarkerSize = 4,
                MarkerFill = OxyColors.Red
            };

            int index = 0;
            var categories = new List<string>();
            foreach (var item in dailyStats)
            {
                categories.Add(item.Date.ToString("MM-dd"));
                lineSeries.Points.Add(new DataPoint(index, item.Count));
                index++;
            }

            // 更新X轴类别
            if (AlarmTrendPlotModel.Axes[0] is CategoryAxis categoryAxis)
            {
                categoryAxis.Labels.Clear();
                categoryAxis.Labels.AddRange(categories);
            }

            AlarmTrendPlotModel.Series.Clear();
            AlarmTrendPlotModel.Series.Add(lineSeries);
            AlarmTrendPlotModel.InvalidatePlot(true);
        }

        private void UpdatePieChart(List<AlarmRecord> alarms)
        {
            // Normalize alarm types to English
            var normalizedAlarms = alarms.Select(a => new
            {
                Type = NormalizeAlarmType(a.AlarmType ?? "Unknown")
            }).ToList();

            var typeStats = normalizedAlarms
                .GroupBy(a => a.Type)
                .Select(g => new
                {
                    Type = g.Key,
                    Count = g.Count()
                })
                .OrderByDescending(x => x.Count)
                .ToList();

            var pieSeries = new PieSeries
            {
                StrokeThickness = 2.0,
                InsideLabelPosition = 0.6,
                AngleSpan = 360,
                StartAngle = 0,
                FontSize = 13
            };

            var colors = new[] { OxyColors.Red, OxyColors.Blue, OxyColors.Green, OxyColors.Orange, OxyColors.Purple };
            int colorIndex = 0;

            foreach (var item in typeStats)
            {
                pieSeries.Slices.Add(new PieSlice(item.Type, item.Count)
                {
                    IsExploded = false,
                    Fill = colors[colorIndex % colors.Length]
                });
                colorIndex++;
            }

            AlarmTypePiePlotModel.Series.Clear();
            AlarmTypePiePlotModel.Series.Add(pieSeries);
            AlarmTypePiePlotModel.InvalidatePlot(true);
        }

        /// <summary>
        /// Normalize alarm type to English
        /// </summary>
        private string NormalizeAlarmType(string alarmType)
        {
            if (string.IsNullOrWhiteSpace(alarmType))
                return "Unknown";

            if (alarmType.Equals("Temperature", StringComparison.OrdinalIgnoreCase) || alarmType.Contains("温度"))
                return "Temperature";

            if (alarmType.Equals("Humidity", StringComparison.OrdinalIgnoreCase) || alarmType.Contains("湿度"))
                return "Humidity";

            return alarmType;
        }

        private void ClearStatistics()
        {
            TotalAlarmCount = 0;
            TemperatureAlarmCount = 0;
            HumidityAlarmCount = 0;
            CriticalAlarmCount = 0;
            AlarmRate = 0;

            AlarmTrendPlotModel.Series.Clear();
            AlarmTrendPlotModel.InvalidatePlot(true);

            AlarmTypePiePlotModel.Series.Clear();
            AlarmTypePiePlotModel.InvalidatePlot(true);
        }

        [RelayCommand]
        private async Task ExportReportAsync()
        {
            try
            {
                var saveFileDialog = new Microsoft.Win32.SaveFileDialog
                {
                    Filter = "文本文件 (*.txt)|*.txt",
                    FileName = $"报警统计_{DateTime.Now:yyyyMMdd_HHmmss}.txt",
                    DefaultExt = ".txt"
                };

                if (saveFileDialog.ShowDialog() == true)
                {
                    var content = $@"报警统计报表
生成时间: {DateTime.Now:yyyy-MM-dd HH:mm:ss}
查询时间段: {StartDate:yyyy-MM-dd} 至 {EndDate:yyyy-MM-dd}
设备: {SelectedDevice}

=== 统计摘要 ===
总报警次数: {TotalAlarmCount}
温度报警: {TemperatureAlarmCount}
湿度报警: {HumidityAlarmCount}
严重报警: {CriticalAlarmCount}
报警率: {AlarmRate:F2}%
";

                    await System.IO.File.WriteAllTextAsync(saveFileDialog.FileName, content);
                    System.Windows.MessageBox.Show($"报表已导出至：\n{saveFileDialog.FileName}", "导出成功",
                        System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show($"导出失败：{ex.Message}", "错误",
                    System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            }
        }
    }
}
