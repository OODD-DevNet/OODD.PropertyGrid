using System;
using System.Collections.Generic;

namespace OODD.PropertyModel
{
    /// <summary>
    /// 变更通知的合并器。后台线程只负责投递，事件在渲染帧里统一发出。
    /// </summary>
    /// <remarks>
    /// 直接在通知线程上把事件抛给 UI 是错的：UI 只能在它自己的线程上更新，
    /// 而且一帧内对同一路径的几十次修改只需要一次重绘。
    /// 合并按路径去重，保留首次出现的顺序。
    /// </remarks>
    public sealed class ChangeCoalescer
    {
        private readonly object _gate = new object();
        private readonly List<PropertyPath> _order = new List<PropertyPath>();
        private readonly Dictionary<PropertyPath, object?> _values = new Dictionary<PropertyPath, object?>();

        /// <summary>是否有待处理的通知。</summary>
        public bool HasPending
        {
            get
            {
                lock (_gate)
                {
                    return _order.Count > 0;
                }
            }
        }

        /// <summary>待处理通知的路径数量（已按路径去重）。</summary>
        public int PendingCount
        {
            get
            {
                lock (_gate)
                {
                    return _order.Count;
                }
            }
        }

        /// <summary>投递一次变更。线程安全，可在任意线程调用。</summary>
        /// <param name="path">变化的路径。</param>
        /// <param name="newValue">新值。</param>
        public void Post(PropertyPath path, object? newValue)
        {
            if (path == null)
            {
                throw new ArgumentNullException(nameof(path));
            }

            lock (_gate)
            {
                if (!_values.ContainsKey(path))
                {
                    _order.Add(path);
                }

                _values[path] = newValue;
            }
        }

        /// <summary>
        /// 取出并发出待处理的通知。必须在渲染线程上调用。
        /// </summary>
        /// <returns>本次发出的通知数量。</returns>
        public int Drain()
        {
            List<PropertyPath> paths;
            List<object?> values;

            lock (_gate)
            {
                if (_order.Count == 0)
                {
                    return 0;
                }

                paths = new List<PropertyPath>(_order);
                values = new List<object?>(paths.Count);
                for (int i = 0; i < paths.Count; i++)
                {
                    values.Add(_values[paths[i]]);
                }

                _order.Clear();
                _values.Clear();
            }

            for (int i = 0; i < paths.Count; i++)
            {
                PathChanged?.Invoke(this, new PropertyPathChangedEventArgs(paths[i], values[i]));
            }

            Drained?.Invoke(this, EventArgs.Empty);
            return paths.Count;
        }

        /// <summary>待处理通知被发出时触发。</summary>
        public event EventHandler<PropertyPathChangedEventArgs>? PathChanged;

        /// <summary>一次排空结束时触发。</summary>
        public event EventHandler? Drained;
    }
}
