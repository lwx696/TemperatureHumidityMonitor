using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace TemperatureHumidityMonitor.Services
{
    /// <summary>
    /// UI更新节流服务
    /// 防止高频更新导致UI卡顿
    /// </summary>
    public class UIThrottleService : IDisposable
    {
        private readonly ConcurrentDictionary<string, ThrottleState> _throttleStates = new();
        private readonly Dispatcher _dispatcher;
        private bool _isDisposed;

        private class ThrottleState
        {
            public Timer? Timer { get; set; }
            public Action? PendingAction { get; set; }
            public DateTime LastExecutionTime { get; set; }
            public bool IsScheduled { get; set; }
        }

        public UIThrottleService(Dispatcher dispatcher)
        {
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        }

        /// <summary>
        /// 节流执行操作（限制执行频率）
        /// </summary>
        /// <param name="key">唯一标识</param>
        /// <param name="action">要执行的操作</param>
        /// <param name="intervalMs">最小执行间隔（毫秒）</param>
        public void Throttle(string key, Action action, int intervalMs = 100)
        {
            if (_isDisposed)
                return;

            var state = _throttleStates.GetOrAdd(key, k => new ThrottleState
            {
                LastExecutionTime = DateTime.MinValue
            });

            lock (state)
            {
                var now = DateTime.Now;
                var timeSinceLastExecution = now - state.LastExecutionTime;

                // 如果距离上次执行时间足够长，立即执行
                if (timeSinceLastExecution.TotalMilliseconds >= intervalMs)
                {
                    state.LastExecutionTime = now;
                    state.PendingAction = null;

                    _dispatcher.InvokeAsync(action, DispatcherPriority.Normal);
                }
                else
                {
                    // 否则，延迟执行
                    state.PendingAction = action;

                    if (!state.IsScheduled)
                    {
                        state.IsScheduled = true;
                        var delay = intervalMs - (int)timeSinceLastExecution.TotalMilliseconds;

                        state.Timer?.Dispose();
                        state.Timer = new Timer(_ =>
                        {
                            lock (state)
                            {
                                if (state.PendingAction != null)
                                {
                                    var actionToExecute = state.PendingAction;
                                    state.LastExecutionTime = DateTime.Now;
                                    state.PendingAction = null;
                                    state.IsScheduled = false;

                                    _dispatcher.InvokeAsync(actionToExecute, DispatcherPriority.Normal);
                                }
                            }
                        }, null, delay, Timeout.Infinite);
                    }
                }
            }
        }

        /// <summary>
        /// 防抖执行操作（延迟执行，重复调用会重置计时器）
        /// </summary>
        /// <param name="key">唯一标识</param>
        /// <param name="action">要执行的操作</param>
        /// <param name="delayMs">延迟时间（毫秒）</param>
        public void Debounce(string key, Action action, int delayMs = 300)
        {
            if (_isDisposed)
                return;

            var state = _throttleStates.GetOrAdd(key, k => new ThrottleState());

            lock (state)
            {
                // 取消之前的定时器
                state.Timer?.Dispose();
                state.PendingAction = action;

                // 创建新的定时器
                state.Timer = new Timer(_ =>
                {
                    lock (state)
                    {
                        if (state.PendingAction != null)
                        {
                            var actionToExecute = state.PendingAction;
                            state.PendingAction = null;

                            _dispatcher.InvokeAsync(actionToExecute, DispatcherPriority.Normal);
                        }
                    }
                }, null, delayMs, Timeout.Infinite);
            }
        }

        /// <summary>
        /// 批量更新（收集多个更新，一次性执行）
        /// </summary>
        public class BatchUpdater : IDisposable
        {
            private readonly UIThrottleService _service;
            private readonly string _key;
            private readonly Action _action;
            private readonly int _intervalMs;
            private bool _isDisposed;

            public BatchUpdater(UIThrottleService service, string key, Action action, int intervalMs)
            {
                _service = service;
                _key = key;
                _action = action;
                _intervalMs = intervalMs;
            }

            public void Update()
            {
                if (!_isDisposed)
                {
                    _service.Throttle(_key, _action, _intervalMs);
                }
            }

            public void Dispose()
            {
                _isDisposed = true;
            }
        }

        /// <summary>
        /// 创建批量更新器
        /// </summary>
        public BatchUpdater CreateBatchUpdater(string key, Action action, int intervalMs = 100)
        {
            return new BatchUpdater(this, key, action, intervalMs);
        }

        public void Dispose()
        {
            if (_isDisposed)
                return;

            _isDisposed = true;

            foreach (var kvp in _throttleStates)
            {
                try
                {
                    kvp.Value.Timer?.Dispose();
                }
                catch { }
            }

            _throttleStates.Clear();
        }
    }
}
