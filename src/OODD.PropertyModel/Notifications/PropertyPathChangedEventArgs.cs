using System;

namespace OODD.PropertyModel
{
    /// <summary>某个路径上的值发生了变化。</summary>
    public sealed class PropertyPathChangedEventArgs : EventArgs
    {
        /// <summary>创建事件参数。</summary>
        /// <param name="path">发生变化的路径。</param>
        /// <param name="newValue">新值，可能为 null（表示未知，调用方需自行重读）。</param>
        public PropertyPathChangedEventArgs(PropertyPath path, object? newValue)
        {
            Path = path ?? throw new ArgumentNullException(nameof(path));
            NewValue = newValue;
        }

        /// <summary>发生变化的路径。</summary>
        public PropertyPath Path { get; }

        /// <summary>新值。</summary>
        public object? NewValue { get; }
    }
}
