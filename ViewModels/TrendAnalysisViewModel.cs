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
    public partial class TrendAnalysisViewModel : ObservableObject
    {
        private readonly IDatabaseService _databaseService;

        [ObservableProperty]
        private DateTime startDate = DateTime.Now.AddDays(-7);

        [ObservableProperty]
        private DateTime endDate = DateTime.Now;

        [ObservableProperty]
        private string selectedDevice = "全部设备";

        [ObservableProperty]
        private List<string> availableDevices = new();

        [ObservableProperty]
        private PlotModel temperaturePlotModel = null!;

        [ObservableProperty]
        private PlotModel humidityPlotModel = null!;

        [ObservableProperty]
        private double temperatureAvg;

        [ObservableProperty]
        private double temperatureMax;

        [ObservableProperty]
        private double temperatureMin;

        [ObservableProperty]
        private double humidityAvg;

        [ObservableProperty]
        private double humidityMax;

        [ObservableProperty]
        private double humidityMin;

        [ObservableProperty]
        private int dataPointCount;

        [ObservableProperty]
        private string timeSpan = "-";

        public TrendAnalysisViewModel(IDatabaseService databaseService)
        {
            _databaseService = databaseService;
            
            InitializePlotModels();
            _ = LoadAvailableDevicesAsync();
            _ = LoadLast7DaysAsync();
        }

        private void InitializePlotModels()
        {
            // 温度图表
            TemperaturePlotModel = new PlotModel { Title = "温度趋势" };
            TemperaturePlotModel.Axes.Add(new DateTimeAxis
            {
                Position = AxisPosition.Bottom,
                StringFormat = "MM-dd HH:mm",
                Title = "时间",
                MajorGridlineStyle = LineStyle.Solid,
                MinorGridlineStyle = LineStyle.Dot
            });
            TemperaturePlotModel.Axes.Add(new LinearAxis
            {
                Position = AxisPosition.Left,
                Title = "温度 (℃)",
                MajorGridlineStyle = LineStyle.Solid,
                MinorGridlineStyle = LineStyle.Dot
            });

            // 湿度图表
            HumidityPlotModel = new PlotModel { Title = "湿度趋势" };
            HumidityPlotModel.Axes.Add(new DateTimeAxis
            {
                Position = AxisPosition.Bottom,
                StringFormat = "MM-dd HH:mm",
                Title = "时间",
                MajorGridlineStyle = LineStyle.Solid,
                MinorGridlineStyle = LineStyle.Dot
            });
            HumidityPlotModel.Axes.Add(new LinearAxis
            {
                Position = AxisPosition.Left,
                Title = "湿度 (%RH)",
                MajorGridlineStyle = LineStyle.Solid,
                MinorGridlineStyle = LineStyle.Dot
            });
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
        private async Task LoadLast7DaysAsync()
        {
            StartDate = DateTime.Now.AddDays(-7);
            EndDate = DateTime.Now;
            await QueryTrendDataAsync();
        }

        [RelayCommand]
        private async Task QueryTrendDataAsync()
        {
            try
            {
                string? deviceId = SelectedDevice == "全部设备" ? null : SelectedDevice;
                var result = await _databaseService.QueryHistoryDataPagedAsync(
                    StartDate, EndDate, 0, 10000, deviceId);

                if (result == null || result.Data == null || !result.Data.Any())
                {
                    ClearCharts();
                    return;
                }

                UpdateCharts(result.Data.ToList());
                CalculateStatistics(result.Data.ToList());
            }
            catch (Exception ex)
            {
                Console.WriteLine($"查询趋势数据失败: {ex.Message}");
                ClearCharts();
            }
        }

        private void UpdateCharts(List<SensorData> data)
        {
            // 温度曲线
            var tempSeries = new LineSeries
            {
                Title = "温度",
                Color = OxyColors.Blue,
                StrokeThickness = 2,
                MarkerType = MarkerType.None
            };

            foreach (var item in data)
            {
                tempSeries.Points.Add(new DataPoint(
                    DateTimeAxis.ToDouble(item.Timestamp),
                    (double)item.Temperature));
            }

            TemperaturePlotModel.Series.Clear();
            TemperaturePlotModel.Series.Add(tempSeries);
            TemperaturePlotModel.InvalidatePlot(true);

            // 湿度曲线
            var humSeries = new LineSeries
            {
                Title = "湿度",
                Color = OxyColors.Green,
                StrokeThickness = 2,
                MarkerType = MarkerType.None
            };

            foreach (var item in data)
            {
                humSeries.Points.Add(new DataPoint(
                    DateTimeAxis.ToDouble(item.Timestamp),
                    (double)item.Humidity));
            }

            HumidityPlotModel.Series.Clear();
            HumidityPlotModel.Series.Add(humSeries);
            HumidityPlotModel.InvalidatePlot(true);
        }

        private void CalculateStatistics(List<SensorData> data)
        {
            if (data == null || !data.Any())
            {
                DataPointCount = 0;
                TimeSpan = "-";
                return;
            }

            DataPointCount = data.Count;
            
            TemperatureAvg = (double)data.Average(d => d.Temperature);
            TemperatureMax = (double)data.Max(d => d.Temperature);
            TemperatureMin = (double)data.Min(d => d.Temperature);

            HumidityAvg = (double)data.Average(d => d.Humidity);
            HumidityMax = (double)data.Max(d => d.Humidity);
            HumidityMin = (double)data.Min(d => d.Humidity);

            var span = data.Max(d => d.Timestamp) - data.Min(d => d.Timestamp);
            TimeSpan = $"{span.Days}天 {span.Hours}小时";
        }

        private void ClearCharts()
        {
            TemperaturePlotModel.Series.Clear();
            TemperaturePlotModel.InvalidatePlot(true);
            
            HumidityPlotModel.Series.Clear();
            HumidityPlotModel.InvalidatePlot(true);

            DataPointCount = 0;
            TimeSpan = "-";
            TemperatureAvg = TemperatureMax = TemperatureMin = 0;
            HumidityAvg = HumidityMax = HumidityMin = 0;
        }
    }
}
