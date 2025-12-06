using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using TemperatureHumidityMonitor.Services;

namespace TemperatureHumidityMonitor.Models
{
    /// <summary>
    /// 数据库连接管理器
    /// 负责连接池管理、健康检查、自动重连和连接泄漏检测
    /// </summary>
    public class DatabaseConnectionManager : IDisposable
    {
        private readonly string _baseConnectionString;
        private readonly ConnectionPoolSettings _poolSettings;
        private readonly ILoggerService _logger;
        private readonly ConcurrentDictionary<Guid, ConnectionInfo> _activeConnections = new();
        private Timer? _healthCheckTimer;
        private Timer? _leakDetectionTimer;
        private bool _isDisposed;
        private string _optimizedConnectionString;

        /// <summary>
        /// 连接信息
        /// </summary>
        private class ConnectionInfo
        {
            public Guid ConnectionId { get; set; }
            public DateTime CreatedAt { get; set; }
            public DateTime LastUsedAt { get; set; }
            public string StackTrace { get; set; } = string.Empty;
            public bool IsLeaked { get; set; }
        }

        public DatabaseConnectionManager(string baseConnectionString, ConnectionPoolSettings poolSettings, ILoggerService logger)
        {
            _baseConnectionString = baseConnectionString ?? throw new ArgumentNullException(nameof(baseConnectionString));
            _poolSettings = poolSettings ?? throw new ArgumentNullException(nameof(poolSettings));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));

            _optimizedConnectionString = BuildOptimizedConnectionString();
            StartHealthCheck();
            StartLeakDetection();
        }

        /// <summary>
        /// 构建优化的连接字符串（包含连接池参数）
        /// </summary>
        private string BuildOptimizedConnectionString()
        {
            var builder = new SqlConnectionStringBuilder(_baseConnectionString)
            {
                Pooling = _poolSettings.Pooling,
                MaxPoolSize = _poolSettings.MaxPoolSize,
                MinPoolSize = _poolSettings.MinPoolSize,
                ConnectTimeout = _poolSettings.ConnectTimeout
            };
            
            // ConnectionReset 在 Microsoft.Data.SqlClient 中通过其他方式处理

            if (_poolSettings.ConnectionLifetime > 0)
            {
                builder.LoadBalanceTimeout = _poolSettings.ConnectionLifetime;
            }

            var optimizedString = builder.ConnectionString;
            _logger.Info($"数据库连接池配置: Pooling={_poolSettings.Pooling}, MaxPoolSize={_poolSettings.MaxPoolSize}, " +
                        $"MinPoolSize={_poolSettings.MinPoolSize}, ConnectTimeout={_poolSettings.ConnectTimeout}s");
            
            return optimizedString;
        }

        /// <summary>
        /// 创建数据库连接（使用连接池）
        /// </summary>
        public async Task<SqlConnection> CreateConnectionAsync()
        {
            if (_isDisposed)
                throw new ObjectDisposedException(nameof(DatabaseConnectionManager));

            var connectionId = Guid.NewGuid();
            var connection = new SqlConnection(_optimizedConnectionString);
            
            // 记录连接信息（用于泄漏检测）- 在打开前记录
            var connectionInfo = new ConnectionInfo
            {
                ConnectionId = connectionId,
                CreatedAt = DateTime.Now,
                LastUsedAt = DateTime.Now,
                StackTrace = Environment.StackTrace
            };
            
            _activeConnections.TryAdd(connectionId, connectionInfo);
            
            // 将连接ID存储在映射字典中（用于跟踪）
            lock (_connectionIdMap)
            {
                _connectionIdMap[connection] = connectionId;
            }
            
            try
            {
                // 检查连接状态，避免重复打开
                if (connection.State != System.Data.ConnectionState.Open)
                {
                    await connection.OpenAsync();
                    _logger.Info($"数据库连接已打开: ConnectionId={connectionId}");
                }
                else
                {
                    _logger.Info($"连接已经是打开状态（来自连接池）: ConnectionId={connectionId}");
                }
                
                // 更新最后使用时间
                if (_activeConnections.TryGetValue(connectionId, out var info))
                {
                    info.LastUsedAt = DateTime.Now;
                }
            }
            catch (InvalidOperationException ioEx) when (ioEx.Message.Contains("连接未关闭") || ioEx.Message.Contains("已打开") || ioEx.Message.Contains("Connection") || ioEx.Message.Contains("Open"))
            {
                // 连接已经是打开状态，这是正常的（可能来自连接池），继续使用
                // 检查连接状态，如果已经是打开的，就继续使用
                if (connection.State == System.Data.ConnectionState.Open)
                {
                    _logger.Info($"连接已经是打开状态（来自连接池），继续使用: ConnectionId={connectionId}");
                    
                    if (_activeConnections.TryGetValue(connectionId, out var info))
                    {
                        info.LastUsedAt = DateTime.Now;
                    }
                    // 不抛出异常，继续使用已打开的连接
                }
                else
                {
                    // 连接状态异常，抛出异常
                    _logger.Error($"连接状态异常: {connection.State}, 异常信息: {ioEx.Message}");
                    throw;
                }
            }
            catch (Exception ex)
            {
                _activeConnections.TryRemove(connectionId, out _);
                lock (_connectionIdMap)
                {
                    _connectionIdMap.Remove(connection);
                }
                _logger.Error($"打开数据库连接失败: {ex.Message}", ex);
                
                // 尝试重新构建连接字符串（可能是配置变更）
                await HandleConnectionFailureAsync(ex);
                
                // 确保连接被释放
                try
                {
                    connection?.Dispose();
                }
                catch { }
                
                throw;
            }

            return connection;
        }
        
        /// <summary>
        /// 存储连接ID的映射（用于跟踪）
        /// </summary>
        private readonly Dictionary<SqlConnection, Guid> _connectionIdMap = new();

        /// <summary>
        /// 执行带健康检查的数据库操作
        /// </summary>
        public async Task<T> ExecuteWithHealthCheckAsync<T>(
            Func<SqlConnection, Task<T>> operation,
            int maxRetries = 3)
        {
            for (int attempt = 1; attempt <= maxRetries; attempt++)
            {
                SqlConnection? connection = null;
                Guid? connectionId = null;

                try
                {
                    connection = await CreateConnectionAsync();
                    connectionId = GetConnectionId(connection);

                    // 执行健康检查
                    if (!await IsConnectionHealthyAsync(connection))
                    {
                        _logger.Warning($"连接健康检查失败 (尝试 {attempt}/{maxRetries})");
                        if (attempt < maxRetries)
                        {
                            await Task.Delay(1000 * attempt); // 指数退避
                            continue;
                        }
                    }

                    // 执行实际操作
                    var result = await operation(connection);
                    
                    // ✅ 操作成功，立即清除连接跟踪信息
                    if (connectionId.HasValue)
                    {
                        _activeConnections.TryRemove(connectionId.Value, out _);
                    }
                    lock (_connectionIdMap)
                    {
                        _connectionIdMap.Remove(connection);
                    }
                    
                    return result;
                }
                catch (SqlException sqlEx) when (IsTransientError(sqlEx))
                {
                    _logger.Warning($"临时数据库错误 (尝试 {attempt}/{maxRetries}): {sqlEx.Message}");
                    
                    if (connectionId.HasValue)
                    {
                        _activeConnections.TryRemove(connectionId.Value, out _);
                    }

                    if (connection != null)
                    {
                        lock (_connectionIdMap)
                        {
                            _connectionIdMap.Remove(connection);
                        }
                        try { connection.Close(); } catch { }
                        try { connection.Dispose(); } catch { }
                    }

                    if (attempt < maxRetries)
                    {
                        await Task.Delay(1000 * attempt); // 指数退避
                        continue;
                    }

                    throw;
                }
                catch (Exception ex)
                {
                    _logger.Error($"执行数据库操作失败: {ex.Message}", ex);
                    
                    // ✅ 异常情况下也要清除连接跟踪
                    if (connectionId.HasValue)
                    {
                        _activeConnections.TryRemove(connectionId.Value, out _);
                    }
                    if (connection != null)
                    {
                        lock (_connectionIdMap)
                        {
                            _connectionIdMap.Remove(connection);
                        }
                    }
                    
                    throw;
                }
                finally
                {
                    // ✅ finally 块中确保连接被关闭和释放
                    if (connection != null)
                    {
                        try
                        {
                            // 更新最后使用时间（如果连接仍在跟踪中）
                            if (connectionId.HasValue && _activeConnections.TryGetValue(connectionId.Value, out var info))
                            {
                                info.LastUsedAt = DateTime.Now;
                            }
                            
                            // 关闭和释放连接
                            if (connection.State != ConnectionState.Closed)
                            {
                                connection.Close();
                            }
                            connection.Dispose();
                            
                            // 确保从跟踪字典中移除
                            if (connectionId.HasValue)
                            {
                                _activeConnections.TryRemove(connectionId.Value, out _);
                            }
                            lock (_connectionIdMap)
                            {
                                _connectionIdMap.Remove(connection);
                            }
                        }
                        catch (Exception ex)
                        {
                            _logger.Warning($"关闭数据库连接时出错: {ex.Message}");
                            
                            // 即使关闭失败，也要清除跟踪信息
                            if (connectionId.HasValue)
                            {
                                _activeConnections.TryRemove(connectionId.Value, out _);
                            }
                            lock (_connectionIdMap)
                            {
                                _connectionIdMap.Remove(connection);
                            }
                        }
                    }
                }
            }

            throw new Exception($"执行数据库操作失败，已重试 {maxRetries} 次");
        }

        /// <summary>
        /// 检查连接是否健康
        /// </summary>
        private async Task<bool> IsConnectionHealthyAsync(SqlConnection connection)
        {
            try
            {
                if (connection.State != ConnectionState.Open)
                    return false;

                using var cmd = new SqlCommand("SELECT 1", connection)
                {
                    CommandTimeout = 5
                };
                var result = await cmd.ExecuteScalarAsync();
                return result != null && result.ToString() == "1";
            }
            catch (Exception ex)
            {
                _logger.Warning($"连接健康检查失败: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// 判断是否为临时错误（可重试）
        /// </summary>
        private bool IsTransientError(SqlException sqlEx)
        {
            // SQL Server 临时错误编号
            var transientErrors = new[]
            {
                -2,     // Timeout
                2,      // Connection timeout
                53,     // Network error
                10054,  // Connection reset
                10053,  // Connection broken
                10060,  // Connection timeout
                40197,  // Service error
                40501,  // Service busy
                40613,  // Database unavailable
                49918,  // Cannot process request
                49919,  // Cannot process create/update request
                49920   // Cannot process request
            };

            return Array.IndexOf(transientErrors, sqlEx.Number) >= 0;
        }

        /// <summary>
        /// 处理连接失败
        /// </summary>
        private async Task HandleConnectionFailureAsync(Exception ex)
        {
            _logger.Warning($"数据库连接失败，尝试重新构建连接字符串: {ex.Message}");
            
            // 等待一段时间后重新构建连接字符串
            await Task.Delay(1000);
            _optimizedConnectionString = BuildOptimizedConnectionString();
        }

        /// <summary>
        /// 启动健康检查定时器
        /// </summary>
        private void StartHealthCheck()
        {
            if (_poolSettings.HealthCheckInterval <= 0)
                return;

            _healthCheckTimer = new Timer(async _ =>
            {
                try
                {
                    await PerformHealthCheckAsync();
                }
                catch (Exception ex)
                {
                    _logger.Error($"健康检查定时器执行失败: {ex.Message}", ex);
                }
            }, null, TimeSpan.FromSeconds(_poolSettings.HealthCheckInterval), 
                TimeSpan.FromSeconds(_poolSettings.HealthCheckInterval));
            
            _logger.Info($"连接健康检查已启动，间隔: {_poolSettings.HealthCheckInterval} 秒");
        }

        /// <summary>
        /// 执行健康检查
        /// </summary>
        private async Task PerformHealthCheckAsync()
        {
            SqlConnection? connection = null;
            Guid? connectionId = null;
            
            try
            {
                connection = await CreateConnectionAsync();
                connectionId = GetConnectionId(connection);
                
                if (await IsConnectionHealthyAsync(connection))
                {
                    _logger.Info("数据库连接健康检查通过");
                }
                else
                {
                    _logger.Warning("数据库连接健康检查失败");
                }
            }
            catch (Exception ex)
            {
                _logger.Warning($"数据库连接健康检查异常: {ex.Message}");
            }
            finally
            {
                // ✅ 确保关闭和释放连接
                if (connection != null)
                {
                    try
                    {
                        if (connection.State != ConnectionState.Closed)
                        {
                            connection.Close();
                        }
                        connection.Dispose();
                        
                        // 清除跟踪信息
                        if (connectionId.HasValue)
                        {
                            _activeConnections.TryRemove(connectionId.Value, out _);
                        }
                        lock (_connectionIdMap)
                        {
                            _connectionIdMap.Remove(connection);
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.Warning($"关闭健康检查连接时出错: {ex.Message}");
                        
                        // 即使关闭失败，也要清除跟踪信息
                        if (connectionId.HasValue)
                        {
                            _activeConnections.TryRemove(connectionId.Value, out _);
                        }
                        lock (_connectionIdMap)
                        {
                            _connectionIdMap.Remove(connection);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// 启动连接泄漏检测定时器
        /// </summary>
        private void StartLeakDetection()
        {
            if (_poolSettings.LeakDetectionTimeout <= 0)
                return;

            _leakDetectionTimer = new Timer(_ =>
            {
                try
                {
                    DetectConnectionLeaks();
                }
                catch (Exception ex)
                {
                    _logger.Error($"连接泄漏检测定时器执行失败: {ex.Message}", ex);
                }
            }, null, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(60)); // 每分钟检查一次
            
            _logger.Info($"连接泄漏检测已启动，超时阈值: {_poolSettings.LeakDetectionTimeout} 秒");
        }

        /// <summary>
        /// 检测连接泄漏
        /// </summary>
        private void DetectConnectionLeaks()
        {
            var now = DateTime.Now;
            var leakThreshold = TimeSpan.FromSeconds(_poolSettings.LeakDetectionTimeout);
            var leakedConnections = new List<ConnectionInfo>();

            foreach (var kvp in _activeConnections)
            {
                var connectionInfo = kvp.Value;
                var idleTime = now - connectionInfo.LastUsedAt;
                
                if (idleTime > leakThreshold)
                {
                    connectionInfo.IsLeaked = true;
                    leakedConnections.Add(connectionInfo);
                    
                    _logger.Warning($"检测到可能的连接泄漏: ConnectionId={connectionInfo.ConnectionId}, " +
                                   $"空闲时间={idleTime.TotalSeconds:F1}秒, " +
                                   $"创建时间={connectionInfo.CreatedAt:yyyy-MM-dd HH:mm:ss}");
                    _logger.Warning($"连接泄漏堆栈跟踪:\n{connectionInfo.StackTrace}");
                }
            }

            if (leakedConnections.Count > 0)
            {
                _logger.Warning($"检测到 {leakedConnections.Count} 个可能的连接泄漏，建议检查代码是否正确关闭连接");
            }

            // 记录当前活跃连接数
            var activeCount = _activeConnections.Count;
            if (activeCount > 0)
            {
                _logger.Info($"当前活跃连接数: {activeCount}, 连接池最大大小: {_poolSettings.MaxPoolSize}");
            }
        }

        /// <summary>
        /// 创建一个包装的连接，用于跟踪连接ID
        /// </summary>
        private class TrackedConnection : IDisposable
        {
            public SqlConnection Connection { get; }
            public Guid ConnectionId { get; }
            private readonly ConcurrentDictionary<Guid, ConnectionInfo> _activeConnections;
            private readonly ILoggerService _logger;
            private bool _disposed;

            public TrackedConnection(SqlConnection connection, Guid connectionId, 
                ConcurrentDictionary<Guid, ConnectionInfo> activeConnections, ILoggerService logger)
            {
                Connection = connection;
                ConnectionId = connectionId;
                _activeConnections = activeConnections;
                _logger = logger;
            }

            public void Dispose()
            {
                if (_disposed)
                    return;

                _disposed = true;
                try
                {
                    if (Connection != null)
                    {
                        if (Connection.State == System.Data.ConnectionState.Open)
                        {
                            Connection.Close();
                        }
                        Connection.Dispose();
                    }
                }
                catch (Exception ex)
                {
                    _logger?.Warning($"释放连接时出错: {ex.Message}");
                }
                finally
                {
                    _activeConnections.TryRemove(ConnectionId, out _);
                }
            }
        }

        /// <summary>
        /// 获取连接 ID（用于跟踪）
        /// </summary>
        private Guid GetConnectionId(SqlConnection connection)
        {
            // 从映射字典中获取连接ID
            lock (_connectionIdMap)
            {
                if (_connectionIdMap.TryGetValue(connection, out var connectionId))
                {
                    return connectionId;
                }
            }
            
            // 如果找不到，返回最新创建的连接ID（备用方案）
            if (_activeConnections.Count > 0)
            {
                return _activeConnections.Keys.OrderByDescending(k => _activeConnections[k].CreatedAt).First();
            }
            
            return Guid.NewGuid();
        }

        /// <summary>
        /// 获取连接池统计信息
        /// </summary>
        public ConnectionPoolStatistics GetStatistics()
        {
            return new ConnectionPoolStatistics
            {
                ActiveConnections = _activeConnections.Count,
                LeakedConnections = _activeConnections.Values.Count(c => c.IsLeaked),
                MaxPoolSize = _poolSettings.MaxPoolSize,
                MinPoolSize = _poolSettings.MinPoolSize
            };
        }

        public void Dispose()
        {
            if (_isDisposed)
                return;

            _isDisposed = true;

            _healthCheckTimer?.Dispose();
            _leakDetectionTimer?.Dispose();

            var activeCount = _activeConnections.Count;
            if (activeCount > 0)
            {
                _logger.Warning($"Dispose 时仍有 {activeCount} 个活跃连接，可能存在连接泄漏");
            }

            _activeConnections.Clear();
            
            lock (_connectionIdMap)
            {
                _connectionIdMap.Clear();
            }
            
            _logger.Info("数据库连接管理器已释放");
        }
    }

    /// <summary>
    /// 连接池统计信息
    /// </summary>
    public class ConnectionPoolStatistics
    {
        public int ActiveConnections { get; set; }
        public int LeakedConnections { get; set; }
        public int MaxPoolSize { get; set; }
        public int MinPoolSize { get; set; }
    }
}
