using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ClosedXML.Excel;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using TemperatureHumidityMonitor.Models;

namespace TemperatureHumidityMonitor.Services
{
    /// <summary>
    /// 报表服务
    /// </summary>
    public class ReportService
    {
        private readonly IDatabaseService _databaseService;
        private readonly ILoggerService _logger;

        public ReportService(IDatabaseService databaseService, ILoggerService logger)
        {
            _databaseService = databaseService;
            _logger = logger;
            
            // 配置QuestPDF许可证（社区版）
            QuestPDF.Settings.License = LicenseType.Community;
        }

        /// <summary>
        /// 生成日报表数据
        /// </summary>
        public async Task<ReportData> GenerateDailyReportDataAsync(DateTime date, string? deviceId = null)
        {
            var startTime = date.Date;
            var endTime = startTime.AddDays(1);
            
            return await GenerateReportDataAsync(startTime, endTime, "日报表", deviceId);
        }

        /// <summary>
        /// 生成周报表数据
        /// </summary>
        public async Task<ReportData> GenerateWeeklyReportDataAsync(DateTime weekStart, string? deviceId = null)
        {
            var startTime = weekStart.Date;
            var endTime = startTime.AddDays(7);
            
            return await GenerateReportDataAsync(startTime, endTime, "周报表", deviceId);
        }

        /// <summary>
        /// 生成月报表数据
        /// </summary>
        public async Task<ReportData> GenerateMonthlyReportDataAsync(int year, int month, string? deviceId = null)
        {
            var startTime = new DateTime(year, month, 1);
            var endTime = startTime.AddMonths(1);
            
            return await GenerateReportDataAsync(startTime, endTime, "月报表", deviceId);
        }

        /// <summary>
        /// 生成报表数据
        /// </summary>
        private async Task<ReportData> GenerateReportDataAsync(DateTime startTime, DateTime endTime, string reportType, string? deviceId)
        {
            _logger.Info($"生成{reportType}: {startTime:yyyy-MM-dd} ~ {endTime:yyyy-MM-dd}");

            // 查询数据
            var result = await _databaseService.QueryHistoryDataPagedAsync(startTime, endTime, 0, 100000, deviceId);
            var alarmResult = await _databaseService.QueryAlarmHistoryPagedAsync(startTime, endTime, 0, 10000, deviceId);

            // 计算统计数据
            var reportData = new ReportData
            {
                ReportType = reportType,
                StartTime = startTime,
                EndTime = endTime,
                DeviceId = deviceId,
                GenerateTime = DateTime.Now,
                SensorDataList = result.Data,
                AlarmRecords = alarmResult.Data
            };

            if (result.Data.Count > 0)
            {
                reportData.AvgTemperature = result.Data.Average(d => d.Temperature);
                reportData.MaxTemperature = result.Data.Max(d => d.Temperature);
                reportData.MinTemperature = result.Data.Min(d => d.Temperature);
                
                reportData.AvgHumidity = result.Data.Average(d => d.Humidity);
                reportData.MaxHumidity = result.Data.Max(d => d.Humidity);
                reportData.MinHumidity = result.Data.Min(d => d.Humidity);
                
                reportData.TotalRecords = result.Data.Count;
                reportData.AlarmCount = alarmResult.Data.Count;
            }

            return reportData;
        }

        /// <summary>
        /// 导出Excel报表
        /// </summary>
        public async Task<string> ExportToExcelAsync(ReportData reportData, string filePath)
        {
            return await Task.Run(() =>
            {
                using (var workbook = new XLWorkbook())
                {
                    // 创建汇总页
                    var summarySheet = workbook.Worksheets.Add("汇总");
                    CreateSummarySheet(summarySheet, reportData);

                    // 创建详细数据页
                    var detailSheet = workbook.Worksheets.Add("详细数据");
                    CreateDetailSheet(detailSheet, reportData);

                    // 创建报警记录页
                    if (reportData.AlarmRecords.Count > 0)
                    {
                        var alarmSheet = workbook.Worksheets.Add("报警记录");
                        CreateAlarmSheet(alarmSheet, reportData);
                    }

                    workbook.SaveAs(filePath);
                }

                _logger.Info($"Excel报表已导出: {filePath}");
                return filePath;
            });
        }

        /// <summary>
        /// 创建汇总页
        /// </summary>
        private void CreateSummarySheet(IXLWorksheet sheet, ReportData reportData)
        {
            int row = 1;

            // 标题
            sheet.Cell(row, 1).Value = $"温湿度监控{reportData.ReportType}";
            sheet.Cell(row, 1).Style.Font.FontSize = 16;
            sheet.Cell(row, 1).Style.Font.Bold = true;
            sheet.Range(row, 1, row, 4).Merge();
            row += 2;

            // 基本信息
            sheet.Cell(row, 1).Value = "报表周期:";
            sheet.Cell(row, 2).Value = $"{reportData.StartTime:yyyy-MM-dd} ~ {reportData.EndTime:yyyy-MM-dd}";
            row++;
            
            sheet.Cell(row, 1).Value = "生成时间:";
            sheet.Cell(row, 2).Value = reportData.GenerateTime.ToString("yyyy-MM-dd HH:mm:ss");
            row++;
            
            if (!string.IsNullOrEmpty(reportData.DeviceId))
            {
                sheet.Cell(row, 1).Value = "设备ID:";
                sheet.Cell(row, 2).Value = reportData.DeviceId;
                row++;
            }
            row++;

            // 统计数据标题
            sheet.Cell(row, 1).Value = "统计项";
            sheet.Cell(row, 2).Value = "温度(°C)";
            sheet.Cell(row, 3).Value = "湿度(%)";
            sheet.Range(row, 1, row, 3).Style.Fill.BackgroundColor = XLColor.LightBlue;
            sheet.Range(row, 1, row, 3).Style.Font.Bold = true;
            row++;

            // 统计数据
            sheet.Cell(row, 1).Value = "平均值";
            sheet.Cell(row, 2).Value = reportData.AvgTemperature;
            sheet.Cell(row, 3).Value = reportData.AvgHumidity;
            row++;

            sheet.Cell(row, 1).Value = "最大值";
            sheet.Cell(row, 2).Value = reportData.MaxTemperature;
            sheet.Cell(row, 3).Value = reportData.MaxHumidity;
            row++;

            sheet.Cell(row, 1).Value = "最小值";
            sheet.Cell(row, 2).Value = reportData.MinTemperature;
            sheet.Cell(row, 3).Value = reportData.MinHumidity;
            row += 2;

            // 其他统计
            sheet.Cell(row, 1).Value = "数据记录数:";
            sheet.Cell(row, 2).Value = reportData.TotalRecords;
            row++;
            
            sheet.Cell(row, 1).Value = "报警次数:";
            sheet.Cell(row, 2).Value = reportData.AlarmCount;

            // 设置列宽
            sheet.Column(1).Width = 20;
            sheet.Column(2).Width = 20;
            sheet.Column(3).Width = 20;
        }

        /// <summary>
        /// 创建详细数据页
        /// </summary>
        private void CreateDetailSheet(IXLWorksheet sheet, ReportData reportData)
        {
            // 表头
            sheet.Cell(1, 1).Value = "时间";
            sheet.Cell(1, 2).Value = "温度(°C)";
            sheet.Cell(1, 3).Value = "湿度(%)";
            sheet.Cell(1, 4).Value = "设备ID";
            
            sheet.Range(1, 1, 1, 4).Style.Fill.BackgroundColor = XLColor.LightBlue;
            sheet.Range(1, 1, 1, 4).Style.Font.Bold = true;

            // 数据行
            int row = 2;
            foreach (var data in reportData.SensorDataList)
            {
                sheet.Cell(row, 1).Value = data.Timestamp.ToString("yyyy-MM-dd HH:mm:ss");
                sheet.Cell(row, 2).Value = data.Temperature;
                sheet.Cell(row, 3).Value = data.Humidity;
                sheet.Cell(row, 4).Value = data.DeviceId ?? "";
                row++;
            }

            // 设置列宽
            sheet.Column(1).Width = 20;
            sheet.Column(2).Width = 15;
            sheet.Column(3).Width = 15;
            sheet.Column(4).Width = 20;
        }

        /// <summary>
        /// 创建报警记录页
        /// </summary>
        private void CreateAlarmSheet(IXLWorksheet sheet, ReportData reportData)
        {
            // 表头
            sheet.Cell(1, 1).Value = "时间";
            sheet.Cell(1, 2).Value = "报警类型";
            sheet.Cell(1, 3).Value = "级别";
            sheet.Cell(1, 4).Value = "消息";
            sheet.Cell(1, 5).Value = "设备ID";
            
            sheet.Range(1, 1, 1, 5).Style.Fill.BackgroundColor = XLColor.LightCoral;
            sheet.Range(1, 1, 1, 5).Style.Font.Bold = true;

            // 数据行
            int row = 2;
            foreach (var alarm in reportData.AlarmRecords)
            {
                sheet.Cell(row, 1).Value = alarm.Time.ToString("yyyy-MM-dd HH:mm:ss");
                sheet.Cell(row, 2).Value = alarm.AlarmType ?? "";
                sheet.Cell(row, 3).Value = alarm.Level ?? "";
                sheet.Cell(row, 4).Value = alarm.Message;
                sheet.Cell(row, 5).Value = alarm.DeviceId ?? "";
                row++;
            }

            // 设置列宽
            sheet.Column(1).Width = 20;
            sheet.Column(2).Width = 15;
            sheet.Column(3).Width = 10;
            sheet.Column(4).Width = 40;
            sheet.Column(5).Width = 20;
        }

        /// <summary>
        /// 导出PDF报表
        /// </summary>
        public async Task<string> ExportToPdfAsync(ReportData reportData, string filePath)
        {
            return await Task.Run(() =>
            {
                Document.Create(container =>
                {
                    container.Page(page =>
                    {
                        page.Size(PageSizes.A4);
                        page.Margin(2, Unit.Centimetre);
                        page.PageColor(Colors.White);
                        page.DefaultTextStyle(x => x.FontSize(12));

                        page.Header()
                            .Text($"温湿度监控{reportData.ReportType}")
                            .SemiBold().FontSize(20).FontColor(Colors.Blue.Medium);

                        page.Content()
                            .PaddingVertical(1, Unit.Centimetre)
                            .Column(x =>
                            {
                                x.Spacing(20);

                                // 基本信息
                                x.Item().Text($"报表周期: {reportData.StartTime:yyyy-MM-dd} ~ {reportData.EndTime:yyyy-MM-dd}");
                                x.Item().Text($"生成时间: {reportData.GenerateTime:yyyy-MM-dd HH:mm:ss}");
                                if (!string.IsNullOrEmpty(reportData.DeviceId))
                                {
                                    x.Item().Text($"设备ID: {reportData.DeviceId}");
                                }

                                // 统计数据表格
                                x.Item().Text("统计数据").SemiBold().FontSize(14);
                                x.Item().Table(table =>
                                {
                                    table.ColumnsDefinition(columns =>
                                    {
                                        columns.RelativeColumn();
                                        columns.RelativeColumn();
                                        columns.RelativeColumn();
                                    });

                                    table.Header(header =>
                                    {
                                        header.Cell().Background(Colors.Grey.Lighten2).Padding(5).Text("统计项");
                                        header.Cell().Background(Colors.Grey.Lighten2).Padding(5).Text("温度(°C)");
                                        header.Cell().Background(Colors.Grey.Lighten2).Padding(5).Text("湿度(%)");
                                    });

                                    table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten2).Padding(5).Text("平均值");
                                    table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten2).Padding(5).Text($"{reportData.AvgTemperature:F2}");
                                    table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten2).Padding(5).Text($"{reportData.AvgHumidity:F2}");

                                    table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten2).Padding(5).Text("最大值");
                                    table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten2).Padding(5).Text($"{reportData.MaxTemperature:F2}");
                                    table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten2).Padding(5).Text($"{reportData.MaxHumidity:F2}");

                                    table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten2).Padding(5).Text("最小值");
                                    table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten2).Padding(5).Text($"{reportData.MinTemperature:F2}");
                                    table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten2).Padding(5).Text($"{reportData.MinHumidity:F2}");
                                });

                                // 其他统计
                                x.Item().Text($"数据记录数: {reportData.TotalRecords}");
                                x.Item().Text($"报警次数: {reportData.AlarmCount}");
                            });

                        page.Footer()
                            .AlignCenter()
                            .Text(x =>
                            {
                                x.Span("第 ");
                                x.CurrentPageNumber();
                                x.Span(" 页 / 共 ");
                                x.TotalPages();
                                x.Span(" 页");
                            });
                    });
                })
                .GeneratePdf(filePath);

                _logger.Info($"PDF报表已导出: {filePath}");
                return filePath;
            });
        }
    }

    /// <summary>
    /// 报表数据
    /// </summary>
    public class ReportData
    {
        public string ReportType { get; set; } = "";
        public DateTime StartTime { get; set; }
        public DateTime EndTime { get; set; }
        public string? DeviceId { get; set; }
        public DateTime GenerateTime { get; set; }

        public decimal AvgTemperature { get; set; }
        public decimal MaxTemperature { get; set; }
        public decimal MinTemperature { get; set; }

        public decimal AvgHumidity { get; set; }
        public decimal MaxHumidity { get; set; }
        public decimal MinHumidity { get; set; }

        public int TotalRecords { get; set; }
        public int AlarmCount { get; set; }

        public List<SensorData> SensorDataList { get; set; } = new();
        public List<AlarmRecord> AlarmRecords { get; set; } = new();
    }
}
