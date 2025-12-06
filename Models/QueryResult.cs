using System;
using System.Collections.Generic;

namespace TemperatureHumidityMonitor.Models
{
    /// <summary>
    /// 分页查询结果
    /// </summary>
    public class PagedResult<T>
    {
        public List<T> Data { get; set; } = new();
        public int TotalCount { get; set; }
        public int PageIndex { get; set; }
        public int PageSize { get; set; }
        public int TotalPages => (int)Math.Ceiling((double)TotalCount / PageSize);
        public bool HasPreviousPage => PageIndex > 0;
        public bool HasNextPage => PageIndex < TotalPages - 1;
    }

    /// <summary>
    /// 查询性能统计
    /// </summary>
    public class QueryPerformanceStats
    {
        public string QueryType { get; set; } = string.Empty;
        public long ExecutionTimeMs { get; set; }
        public int RecordsReturned { get; set; }
        public DateTime QueryTime { get; set; } = DateTime.Now;
        public string? Parameters { get; set; }
    }
}

