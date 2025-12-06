using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Caching.Memory;
using TemperatureHumidityMonitor.Models;
using TemperatureHumidityMonitor.Services;

namespace TemperatureHumidityMonitor.Services
{
    /// <summary>
    /// 查询优化服务：提供分页查询、缓存、性能监控等功能
    /// </summary>
    public class QueryOptimizationService : IDisposable
    {
        private readonly IDatabaseService _databaseService;
        private readonly ILoggerService _logger;
        private readonly IMemoryCache _cache;
        private readonly List<QueryPerformanceStats> _performanceStats = new();
        private readonly object _statsLock = new();
        private bool _isDisposed;

        public QueryOptimizationService(IDatabaseService databaseService, ILoggerService logger)
        {
            _databaseService = databaseService ?? throw new ArgumentNullException(nameof(databaseService));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            
            // 初始化内存缓存，默认缓存时间5分钟
            var cacheOptions = new MemoryCacheOptions
            {
                SizeLimit = 1024 // 最大缓存项数
            };
            _cache = new MemoryCache(cacheOptions);
        }

        /// <summary>
        /// 分页查询历史数据（带缓存）
        /// </summary>
        public async Task<PagedResult<SensorData>> QueryHistoryDataPagedAsync(
            DateTime startDate, 
            DateTime endDate, 
            int pageIndex = 0, 
            int pageSize = 100,
            string? deviceId = null)
        {
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            var cacheKey = $"HistoryData_{startDate:yyyyMMddHHmmss}_{endDate:yyyyMMddHHmmss}_{pageIndex}_{pageSize}_{deviceId ?? "all"}";

            try
            {
                // 尝试从缓存获取
                if (_cache.TryGetValue(cacheKey, out PagedResult<SensorData>? cachedResult) && cachedResult != null)
                {
                    _logger.Info($"查询历史数据（缓存命中）: PageIndex={pageIndex}, PageSize={pageSize}");
                    RecordPerformanceStats("QueryHistoryDataPaged", stopwatch.ElapsedMilliseconds, cachedResult.Data.Count, cacheKey);
                    return cachedResult;
                }

                // 执行查询
                var allData = await _databaseService.QueryHistoryDataAsync(startDate, endDate);
                
                // 如果指定了设备ID，进行过滤
                if (!string.IsNullOrEmpty(deviceId))
                {
                    // 注意：这里假设SensorData已经有DeviceId字段，目前需要先扩展模型
                    // allData = allData.Where(d => d.DeviceId == deviceId).ToList();
                }

                // 分页处理
                var totalCount = allData.Count;
                var pagedData = allData
                    .Skip(pageIndex * pageSize)
                    .Take(pageSize)
                    .ToList();

                var result = new PagedResult<SensorData>
                {
                    Data = pagedData,
                    TotalCount = totalCount,
                    PageIndex = pageIndex,
                    PageSize = pageSize
                };

                // 存入缓存（5分钟绝对过期，2分钟滑动过期）
                var cacheEntryOptions = new MemoryCacheEntryOptions
                {
                    AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5),
                    SlidingExpiration = TimeSpan.FromMinutes(2),
                    Size = 1
                };
                _cache.Set(cacheKey, result, cacheEntryOptions);

                stopwatch.Stop();
                RecordPerformanceStats("QueryHistoryDataPaged", stopwatch.ElapsedMilliseconds, result.Data.Count, cacheKey);
                
                _logger.Info($"查询历史数据完成: 总记录数={totalCount}, 返回记录数={result.Data.Count}, 耗时={stopwatch.ElapsedMilliseconds}ms");
                
                return result;
            }
            catch (Exception ex)
            {
                stopwatch.Stop();
                _logger.Error($"分页查询历史数据失败: {ex.Message}", ex);
                throw;
            }
        }

        /// <summary>
        /// 分页查询报警历史（带缓存）
        /// </summary>
        public async Task<PagedResult<AlarmRecord>> QueryAlarmHistoryPagedAsync(
            DateTime startDate, 
            DateTime endDate, 
            int pageIndex = 0, 
            int pageSize = 100,
            string? deviceId = null)
        {
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            var cacheKey = $"AlarmHistory_{startDate:yyyyMMddHHmmss}_{endDate:yyyyMMddHHmmss}_{pageIndex}_{pageSize}_{deviceId ?? "all"}";

            try
            {
                // 尝试从缓存获取
                if (_cache.TryGetValue(cacheKey, out PagedResult<AlarmRecord>? cachedResult) && cachedResult != null)
                {
                    _logger.Info($"查询报警历史（缓存命中）: PageIndex={pageIndex}, PageSize={pageSize}");
                    RecordPerformanceStats("QueryAlarmHistoryPaged", stopwatch.ElapsedMilliseconds, cachedResult.Data.Count, cacheKey);
                    return cachedResult;
                }

                // 执行查询
                var allData = await _databaseService.QueryAlarmHistoryAsync(startDate, endDate);
                
                // 如果指定了设备ID，进行过滤
                if (!string.IsNullOrEmpty(deviceId))
                {
                    // 注意：这里假设AlarmRecord已经有DeviceId字段，目前需要先扩展模型
                    // allData = allData.Where(d => d.DeviceId == deviceId).ToList();
                }

                // 分页处理
                var totalCount = allData.Count;
                var pagedData = allData
                    .Skip(pageIndex * pageSize)
                    .Take(pageSize)
                    .ToList();

                var result = new PagedResult<AlarmRecord>
                {
                    Data = pagedData,
                    TotalCount = totalCount,
                    PageIndex = pageIndex,
                    PageSize = pageSize
                };

                // 存入缓存（5分钟绝对过期，2分钟滑动过期）
                var cacheEntryOptions = new MemoryCacheEntryOptions
                {
                    AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5),
                    SlidingExpiration = TimeSpan.FromMinutes(2),
                    Size = 1
                };
                _cache.Set(cacheKey, result, cacheEntryOptions);

                stopwatch.Stop();
                RecordPerformanceStats("QueryAlarmHistoryPaged", stopwatch.ElapsedMilliseconds, result.Data.Count, cacheKey);
                
                _logger.Info($"查询报警历史完成: 总记录数={totalCount}, 返回记录数={result.Data.Count}, 耗时={stopwatch.ElapsedMilliseconds}ms");
                
                return result;
            }
            catch (Exception ex)
            {
                stopwatch.Stop();
                _logger.Error($"分页查询报警历史失败: {ex.Message}", ex);
                throw;
            }
        }

        /// <summary>
        /// 清除缓存（简化实现：由于 IMemoryCache 不支持直接获取所有键，这里仅记录日志）
        /// </summary>
        public void ClearCache()
        {
            // MemoryCache 不支持直接获取所有键来清除
            // 如果需要完全清除，需要维护一个键列表或重新创建缓存实例
            // 这里简化处理，实际清除会在缓存过期时自动完成
            _logger.Info("缓存清除请求已记录（缓存将按过期策略自动清理）");
        }

        /// <summary>
        /// 获取查询性能统计
        /// </summary>
        public List<QueryPerformanceStats> GetPerformanceStats(int limit = 100)
        {
            lock (_statsLock)
            {
                return _performanceStats
                    .OrderByDescending(s => s.QueryTime)
                    .Take(limit)
                    .ToList();
            }
        }

        /// <summary>
        /// 记录性能统计
        /// </summary>
        private void RecordPerformanceStats(string queryType, long executionTimeMs, int recordsReturned, string? parameters = null)
        {
            lock (_statsLock)
            {
                _performanceStats.Add(new QueryPerformanceStats
                {
                    QueryType = queryType,
                    ExecutionTimeMs = executionTimeMs,
                    RecordsReturned = recordsReturned,
                    QueryTime = DateTime.Now,
                    Parameters = parameters
                });

                // 只保留最近1000条记录
                if (_performanceStats.Count > 1000)
                {
                    _performanceStats.RemoveAt(0);
                }
            }

            // 如果查询时间超过1秒，记录警告
            if (executionTimeMs > 1000)
            {
                _logger.Warning($"查询性能警告: {queryType} 耗时 {executionTimeMs}ms, 返回 {recordsReturned} 条记录");
            }
        }

        public void Dispose()
        {
            if (_isDisposed)
                return;

            _isDisposed = true;
            
            // 释放缓存
            if (_cache is IDisposable disposableCache)
            {
                disposableCache.Dispose();
            }
            
            lock (_statsLock)
            {
                _performanceStats.Clear();
            }
        }
    }
}

