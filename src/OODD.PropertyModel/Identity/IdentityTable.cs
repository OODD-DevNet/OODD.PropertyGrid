using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace OODD.PropertyModel
{
    /// <summary>
    /// 身份表。以引用相等为键的弱引用表，每个实例对应一个通知桥。
    /// </summary>
    /// <remarks>
    /// 同一实例第二次出现时复用同一个桥，于是"编辑必须三处同步"与"只能有一个通知订阅"
    /// 这两件事由数据结构本身保证，而不是靠调用方自觉。
    /// </remarks>
    public sealed class IdentityTable
    {
        private readonly Dictionary<int, List<Entry>> _buckets = new Dictionary<int, List<Entry>>();
        private readonly object _gate = new object();

        /// <summary>取实例的桥，没有就建一个。</summary>
        /// <param name="instance">实例。</param>
        public ObservableObjectBridge GetOrCreate(object instance)
        {
            if (instance == null)
            {
                throw new ArgumentNullException(nameof(instance));
            }

            if (TryGet(instance, out ObservableObjectBridge? existing) && existing != null)
            {
                return existing;
            }

            var bridge = new ObservableObjectBridge(instance);
            lock (_gate)
            {
                int hash = RuntimeHelpers.GetHashCode(instance);
                if (!_buckets.TryGetValue(hash, out List<Entry>? bucket))
                {
                    bucket = new List<Entry>();
                    _buckets[hash] = bucket;
                }

                for (int i = 0; i < bucket.Count; i++)
                {
                    Entry entry = bucket[i];
                    if (!entry.Target.IsAlive)
                    {
                        bucket.RemoveAt(i);
                        i--;
                        continue;
                    }

                    if (ReferenceEquals(entry.Target.Target, instance))
                    {
                        return entry.Bridge;
                    }
                }

                bucket.Add(new Entry(instance, bridge));
                return bridge;
            }
        }

        /// <summary>查实例的桥。</summary>
        /// <param name="instance">实例。</param>
        /// <param name="bridge">找到的桥。</param>
        public bool TryGet(object instance, out ObservableObjectBridge? bridge)
        {
            bridge = null;
            if (instance == null)
            {
                return false;
            }

            lock (_gate)
            {
                int hash = RuntimeHelpers.GetHashCode(instance);
                if (!_buckets.TryGetValue(hash, out List<Entry>? bucket))
                {
                    return false;
                }

                for (int i = 0; i < bucket.Count; i++)
                {
                    Entry entry = bucket[i];
                    if (!entry.Target.IsAlive)
                    {
                        bucket.RemoveAt(i);
                        i--;
                        continue;
                    }

                    if (ReferenceEquals(entry.Target.Target, instance))
                    {
                        bridge = entry.Bridge;
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>活着的桥数量。</summary>
        public int Count
        {
            get
            {
                lock (_gate)
                {
                    int count = 0;
                    foreach (KeyValuePair<int, List<Entry>> pair in _buckets)
                    {
                        for (int i = pair.Value.Count - 1; i >= 0; i--)
                        {
                            if (!pair.Value[i].Target.IsAlive)
                            {
                                pair.Value.RemoveAt(i);
                            }
                            else
                            {
                                count++;
                            }
                        }
                    }

                    return count;
                }
            }
        }

        /// <summary>移除实例的桥。</summary>
        /// <param name="instance">实例。</param>
        public void Remove(object instance)
        {
            if (instance == null)
            {
                return;
            }

            lock (_gate)
            {
                int hash = RuntimeHelpers.GetHashCode(instance);
                if (!_buckets.TryGetValue(hash, out List<Entry>? bucket))
                {
                    return;
                }

                for (int i = bucket.Count - 1; i >= 0; i--)
                {
                    Entry entry = bucket[i];
                    if (!entry.Target.IsAlive || ReferenceEquals(entry.Target.Target, instance))
                    {
                        bucket.RemoveAt(i);
                    }
                }
            }
        }

        /// <summary>清空身份表。</summary>
        public void Clear()
        {
            lock (_gate)
            {
                _buckets.Clear();
            }
        }

        private sealed class Entry
        {
            public Entry(object target, ObservableObjectBridge bridge)
            {
                Target = new WeakReference(target);
                Bridge = bridge;
            }

            public WeakReference Target { get; }

            public ObservableObjectBridge Bridge { get; }
        }
    }
}
