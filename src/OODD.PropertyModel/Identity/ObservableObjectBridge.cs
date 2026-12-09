using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;

namespace OODD.PropertyModel
{
    /// <summary>
    /// 实例与通知之间的桥。每个被观察实例只有一个桥，因此同一实例被挂在多处时只会发一次通知。
    /// </summary>
    /// <remarks>
    /// 桥只弱引用目标实例：目标被回收后桥不再持有它，
    /// 而目标本身持有桥（事件订阅），所以桥的生命周期不会比目标长。
    /// </remarks>
    public sealed class ObservableObjectBridge : INotifyPropertyChanged
    {
        private readonly WeakReference _target;
        private readonly List<PropertyPath> _occurrences = new List<PropertyPath>();
        private readonly object _gate = new object();

        /// <summary>创建桥并订阅目标的通知。</summary>
        /// <param name="target">被观察实例。</param>
        public ObservableObjectBridge(object target)
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            _target = new WeakReference(target);

            if (target is INotifyPropertyChanged notifying)
            {
                notifying.PropertyChanged += OnTargetPropertyChanged;
            }

            if (target is INotifyCollectionChanged collection)
            {
                collection.CollectionChanged += OnTargetCollectionChanged;
            }
        }

        /// <summary>被观察实例，可能已被回收。</summary>
        public object? Target => _target.Target;

        /// <summary>目标属性变化事件。</summary>
        public event PropertyChangedEventHandler? PropertyChanged;

        /// <summary>目标集合结构变化事件。</summary>
        public event EventHandler<NotifyCollectionChangedEventArgs>? CollectionChanged;

        /// <summary>该实例在树中出现过的路径。同一个实例出现多次时，这里有多条。</summary>
        public IReadOnlyList<PropertyPath> Occurrences
        {
            get
            {
                lock (_gate)
                {
                    return _occurrences.ToArray();
                }
            }
        }

        /// <summary>登记一次出现。</summary>
        /// <param name="path">出现位置的路径。</param>
        public void RegisterOccurrence(PropertyPath path)
        {
            if (path == null)
            {
                throw new ArgumentNullException(nameof(path));
            }

            lock (_gate)
            {
                if (!_occurrences.Contains(path))
                {
                    _occurrences.Add(path);
                }
            }
        }

        /// <summary>撤销一次出现。</summary>
        /// <param name="path">出现位置的路径。</param>
        public void UnregisterOccurrence(PropertyPath path)
        {
            lock (_gate)
            {
                _occurrences.Remove(path);
            }
        }

        private void OnTargetPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            PropertyChanged?.Invoke(this, e);
        }

        private void OnTargetCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            CollectionChanged?.Invoke(this, e);
        }
    }
}
