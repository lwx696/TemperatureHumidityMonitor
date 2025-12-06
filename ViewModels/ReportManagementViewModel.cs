using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TemperatureHumidityMonitor.Models;
using TemperatureHumidityMonitor.Services;

namespace TemperatureHumidityMonitor.ViewModels
{
    /// <summary>
    /// 报表管理ViewModel
    /// </summary>
    public partial class ReportManagementViewModel : ObservableObject
    {
        private readonly ReportService _reportService;
        private readonly IDatabaseService _databaseService;
        private readonly ILoggerService _logger;

        [ObservableProperty]
        private string _statusMessage = "就绪";

        [ObservableProperty]
        private bool _isGenerating = false;

        // 日报表
        [ObservableProperty]
        private DateTime _dailyReportDate = DateTime.Today;

        // 周报表
        [ObservableProperty]
        private DateTime _weeklyReportStartDate = DateTime.Today.AddDays(-(int)DateTime.Today.DayOfWeek);

        // 月报表
        [ObservableProperty]
        private int _monthlyReportYear = DateTime.Today.Year;

        [ObservableProperty]
        private int _monthlyReportMonth = DateTime.Today.Month;

        // 报表类型选择
        [ObservableProperty]
        private int _selectedReportTypeIndex = 0; // 0=日报表, 1=周报表, 2=月报表

        // 导出格式选择
        [ObservableProperty]
        private int _selectedExportFormatIndex = 0; // 0=Excel, 1=PDF

        // 设备筛选
        [ObservableProperty]
        private string? _selectedDeviceId;

        private ReportData? _currentReportData;

        public ReportManagementViewModel(IDatabaseService databaseService, ILoggerService logger)
        {
            _databaseService = databaseService;
            _logger = logger;
            _reportService = new ReportService(databaseService, logger);
        }

        /// <summary>
        /// 生成报表
        /// </summary>
        [RelayCommand]
        private async Task GenerateReportAsync()
        {
            if (IsGenerating)
                return;

            IsGenerating = true;
            try
            {
                StatusMessage = "正在生成报表...";

                _currentReportData = SelectedReportTypeIndex switch
                {
                    0 => await _reportService.GenerateDailyReportDataAsync(DailyReportDate, SelectedDeviceId),
                    1 => await _reportService.GenerateWeeklyReportDataAsync(WeeklyReportStartDate, SelectedDeviceId),
                    2 => await _reportService.GenerateMonthlyReportDataAsync(MonthlyReportYear, MonthlyReportMonth, SelectedDeviceId),
                    _ => throw new InvalidOperationException("未知的报表类型")
                };

                StatusMessage = $"报表已生成：{_currentReportData.TotalRecords} 条数据记录，{_currentReportData.AlarmCount} 条报警记录";
                _logger.Info($"报表生成成功: {_currentReportData.ReportType}");

                MessageBox.Show($"报表生成成功！\n\n数据记录: {_currentReportData.TotalRecords} 条\n报警记录: {_currentReportData.AlarmCount} 条",
                    "成功", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                StatusMessage = $"生成失败: {ex.Message}";
                _logger.Error($"报表生成失败: {ex.Message}", ex);
                MessageBox.Show($"报表生成失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                IsGenerating = false;
            }
        }

        /// <summary>
        /// 导出报表
        /// </summary>
        [RelayCommand]
        private async Task ExportReportAsync()
        {
            if (_currentReportData == null)
            {
                MessageBox.Show("请先生成报表", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (IsGenerating)
                return;

            IsGenerating = true;
            try
            {
                StatusMessage = "正在导出报表...";

                var fileExtension = SelectedExportFormatIndex == 0 ? "xlsx" : "pdf";
                var fileFilter = SelectedExportFormatIndex == 0 
                    ? "Excel文件 (*.xlsx)|*.xlsx" 
                    : "PDF文件 (*.pdf)|*.pdf";

                var saveFileDialog = new Microsoft.Win32.SaveFileDialog
                {
                    Filter = fileFilter,
                    FileName = $"{_currentReportData.ReportType}_{DateTime.Now:yyyyMMdd_HHmmss}.{fileExtension}",
                    DefaultExt = $".{fileExtension}"
                };

                if (saveFileDialog.ShowDialog() == true)
                {
                    string exportedFile;
                    if (SelectedExportFormatIndex == 0)
                    {
                        exportedFile = await _reportService.ExportToExcelAsync(_currentReportData, saveFileDialog.FileName);
                    }
                    else
                    {
                        exportedFile = await _reportService.ExportToPdfAsync(_currentReportData, saveFileDialog.FileName);
                    }

                    StatusMessage = $"报表已导出: {exportedFile}";
                    MessageBox.Show($"报表已导出至：\n{exportedFile}", "导出成功", 
                        MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    StatusMessage = "已取消导出";
                }
            }
            catch (Exception ex)
            {
                StatusMessage = $"导出失败: {ex.Message}";
                _logger.Error($"报表导出失败: {ex.Message}", ex);
                MessageBox.Show($"报表导出失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                IsGenerating = false;
            }
        }

        /// <summary>
        /// 快速生成并导出日报表（Excel）
        /// </summary>
        [RelayCommand]
        private async Task QuickDailyReportAsync()
        {
            SelectedReportTypeIndex = 0;
            SelectedExportFormatIndex = 0;
            DailyReportDate = DateTime.Today;
            
            await GenerateReportAsync();
            
            if (_currentReportData != null)
            {
                await ExportReportAsync();
            }
        }

        /// <summary>
        /// 快速生成并导出周报表（Excel）
        /// </summary>
        [RelayCommand]
        private async Task QuickWeeklyReportAsync()
        {
            SelectedReportTypeIndex = 1;
            SelectedExportFormatIndex = 0;
            WeeklyReportStartDate = DateTime.Today.AddDays(-(int)DateTime.Today.DayOfWeek);
            
            await GenerateReportAsync();
            
            if (_currentReportData != null)
            {
                await ExportReportAsync();
            }
        }

        /// <summary>
        /// 快速生成并导出月报表（Excel）
        /// </summary>
        [RelayCommand]
        private async Task QuickMonthlyReportAsync()
        {
            SelectedReportTypeIndex = 2;
            SelectedExportFormatIndex = 0;
            MonthlyReportYear = DateTime.Today.Year;
            MonthlyReportMonth = DateTime.Today.Month;
            
            await GenerateReportAsync();
            
            if (_currentReportData != null)
            {
                await ExportReportAsync();
            }
        }
    }
}
