using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;

namespace OODD.PropertyModel
{
    /// <summary>
    /// 属性节点树。惰性物化：未展开的节点不建子树，建好的子树保留，回缩不销毁。
    /// </summary>
    /// <remarks>
    /// 展开一定终止：父指针回指与集合自引用都会被识别成回环节点，
    /// 深度与路径长度也各有上限，超限的节点只留标记，不再往下递归。
    /// </remarks>
    public sealed class PropertyNodeTree : IDisposable
    {
        private readonly PropertyModelOptions _options;
        private readonly IDescriptorBuilder _descriptors;
        private readonly ValueAccessor _accessor;
        private readonly IdentityTable _identities = new IdentityTable();
        private readonly ChangeCoalescer _coalescer = new ChangeCoalescer();
        private readonly Dictionary<PropertyPath, PropertyNode> _nodes = new Dictionary<PropertyPath, PropertyNode>();
        private readonly HashSet<PropertyPath> _expanded = new HashSet<PropertyPath>();
        private readonly HashSet<ObservableObjectBridge> _bridges =
            new HashSet<ObservableObjectBridge>(ReferenceEqualityComparer.Instance);
        private readonly WeakReference<PropertyNodeTree> _weakSelf;
        private PropertySearchIndex? _searchIndex;
        private bool _disposed;

        /// <summary>创建属性树。</summary>
        /// <param name="root">根对象。</param>
        /// <param name="options">边界参数。</param>
        /// <param name="descriptors">描述符构建器。</param>
        public PropertyNodeTree(object root, PropertyModelOptions? options = null, IDescriptorBuilder? descriptors = null)
        {
            if (root == null)
            {
                throw new ArgumentNullException(nameof(root));
            }

            _options = options ?? new PropertyModelOptions();
            _descriptors = descriptors ?? new DescriptorBuilder();
            _accessor = new ValueAccessor(root, _descriptors);
            _weakSelf = new WeakReference<PropertyNodeTree>(this);

            Root = new PropertyNode(PropertyPath.Root, root.GetType().Name, null, root, null, 0);
            Root.IsExpandable = DescriptorTypeRules.IsExpandable(root.GetType());
            _nodes[PropertyPath.Root] = Root;
            Observe(Root);

            _coalescer.PathChanged += OnCoalescedChange;

            // 根节点默认展开，第一屏就能看到属性。
            SetExpanded(PropertyPath.Root, true);
        }

        /// <summary>根节点。</summary>
        public PropertyNode Root { get; }

        /// <summary>根节点的子节点。</summary>
        public IReadOnlyList<PropertyNode> Children => Root.Children;

        /// <summary>边界参数。</summary>
        public PropertyModelOptions Options => _options;

        /// <summary>值访问器。</summary>
        public ValueAccessor Accessor => _accessor;

        /// <summary>描述符构建器（搜索索引要与树用同一套描述符）。</summary>
        internal IDescriptorBuilder Descriptors => _descriptors;

        /// <summary>
        /// 内容版本号。写回、集合增删、通知刷新都会递增；搜索索引靠它判断缓存是否过期。
        /// 展开/折叠不改内容，刻意不递增。
        /// </summary>
        public int Revision { get; private set; }

        /// <summary>递增内容版本号，使搜索索引失效。</summary>
        internal void BumpRevision()
        {
            Revision++;
        }

        /// <summary>待处理的通知数量。</summary>
        public int PendingNotificationCount => _coalescer.PendingCount;

        /// <summary>搜索索引（懒建，整个会话一份）。</summary>
        internal PropertySearchIndex SearchIndex
        {
            get
            {
                if (_searchIndex == null)
                {
                    _searchIndex = new PropertySearchIndex(this);
                }

                return _searchIndex;
            }
        }

        /// <summary>走索引取命中路径；命中项会被定点物化。</summary>
        internal HashSet<PropertyPath> CollectSearchHits(PropertySearch search)
        {
            return SearchIndex.CollectHits(search);
        }

        /// <summary>
        /// 惰性集合里已经处于展开状态的下标。平铺投影靠它决定往哪几层递归，
        /// 免得为了"看一眼有没有展开"把 15 万个惰性节点全造出来。
        /// </summary>
        internal IReadOnlyList<int> GetExpandedChildIndices(PropertyPath parentPath)
        {
            var result = new List<int>();
            if (parentPath == null)
            {
                return result;
            }

            foreach (PropertyPath path in _expanded)
            {
                if (path.IsRoot)
                {
                    continue;
                }

                PathSegment last = path.LastSegment;
                if (last.IsIndex && path.Parent.Equals(parentPath))
                {
                    result.Add(last.Index);
                }
            }

            return result;
        }

        /// <summary>已经真正造出来的节点数（诊断用，也是懒投影的验收锚点）。</summary>
        public int MaterializedNodeCount => _nodes.Count;

        /// <summary>按路径查找节点；惰性集合的下标路径按需补造。</summary>
        /// <param name="path">路径。</param>
        public PropertyNode? Find(PropertyPath path)
        {
            if (path == null)
            {
                return null;
            }

            PropertyNode? node;
            if (_nodes.TryGetValue(path, out node))
            {
                return node;
            }

            if (path.IsRoot)
            {
                return null;
            }

            // 懒投影：集合节点只按访问过的下标造子节点。按路径找它时先补造，
            // 这样 Find 的对外语义与"全量物化"完全一致，只是成本按次摊。
            PropertyNode? parent = Find(path.Parent);
            var lazy = parent == null ? null : parent.Children as LazyChildList;
            PathSegment last = path.LastSegment;
            if (lazy != null && last.IsIndex && lazy.TryGetByIndex(last.Index, out node))
            {
                return node;
            }

            return null;
        }

        /// <summary>
        /// 沿路径逐级把节点补造出来（不改展开状态）。搜索命中后用它把命中行
        /// 及其祖先挂进路径字典，保持 <see cref="Find"/> 的可见性语义。
        /// </summary>
        /// <param name="path">目标路径。</param>
        /// <returns>路径末端的节点；路径不存在时返回 null。</returns>
        public PropertyNode? MaterializePath(PropertyPath path)
        {
            if (path == null || path.IsRoot)
            {
                return Root;
            }

            EnsureChildren(Root);
            PropertyPath prefix = PropertyPath.Root;
            PropertyNode? node = Root;
            for (int i = 0; i < path.Count; i++)
            {
                prefix = prefix.Append(path[i]);
                node = Find(prefix);
                if (node == null)
                {
                    return null;
                }

                EnsureChildren(node);
            }

            return node;
        }

        /// <summary>造一个集合元素节点并注册（供 <see cref="LazyChildList"/> 按需调用）。</summary>
        internal PropertyNode CreateListChild(PropertyNode parent, IList list, int index)
        {
            PropertyPath path = parent.Path.AppendIndex(index);
            PropertyNode? existing;
            if (_nodes.TryGetValue(path, out existing))
            {
                return existing;
            }

            object? childValue;
            try
            {
                childValue = list[index];
            }
            catch (Exception ex) when (ex is ArgumentOutOfRangeException || ex is InvalidOperationException)
            {
                childValue = null;
            }

            var child = new PropertyNode(path, "[" + index + "]", null, childValue, parent, parent.Depth + 1)
            {
                IsExpandable = childValue != null && DescriptorTypeRules.IsExpandable(childValue.GetType()),
            };
            RegisterNode(child);
            return child;
        }

        /// <summary>把节点挂进路径字典并订阅（幂等）。</summary>
        internal void RegisterNode(PropertyNode node)
        {
            if (node == null || _nodes.ContainsKey(node.Path))
            {
                return;
            }

            _nodes[node.Path] = node;
            Observe(node);
        }

        /// <summary>路径是否处于展开状态。</summary>
        /// <param name="path">路径。</param>
        public bool IsExpanded(PropertyPath path)
        {
            return path != null && _expanded.Contains(path);
        }

        /// <summary>设置展开状态。</summary>
        /// <param name="path">路径。</param>
        /// <param name="expanded">是否展开。</param>
        public void SetExpanded(PropertyPath path, bool expanded)
        {
            if (path == null)
            {
                return;
            }

            PropertyNode? node = Find(path);
            if (expanded)
            {
                if (node != null)
                {
                    EnsureChildren(node);
                }

                _expanded.Add(path);
            }
            else
            {
                _expanded.Remove(path);
            }

            if (node != null)
            {
                node.IsExpanded = expanded;
            }
        }

        /// <summary>切换展开状态。</summary>
        /// <param name="path">路径。</param>
        public void Toggle(PropertyPath path)
        {
            SetExpanded(path, !IsExpanded(path));
        }

        /// <summary>展开到指定路径，逐级展开祖先。</summary>
        /// <param name="path">路径。</param>
        public void ExpandTo(PropertyPath path)
        {
            if (path == null || path.IsRoot)
            {
                return;
            }

            for (int i = 0; i < path.Count; i++)
            {
                PropertyPath prefix = PropertyPath.Root;
                for (int j = 0; j <= i; j++)
                {
                    prefix = prefix.Append(path[j]);
                }

                SetExpanded(prefix, true);
            }
        }

        /// <summary>物化节点的子节点。</summary>
        /// <param name="node">节点。</param>
        public void EnsureChildren(PropertyNode node)
        {
            if (node == null || node.IsMaterialized)
            {
                return;
            }

            Materialize(node);
        }

        /// <summary>物化整棵子树，用于搜索这类需要看全量的场景。</summary>
        public void MaterializeDescendants()
        {
            var pending = new Stack<PropertyNode>();
            pending.Push(Root);
            while (pending.Count > 0)
            {
                PropertyNode node = pending.Pop();
                EnsureChildren(node);
                for (int i = 0; i < node.Children.Count; i++)
                {
                    pending.Push(node.Children[i]);
                }
            }
        }

        /// <summary>重读所有已物化节点的值。</summary>
        public void Refresh()
        {
            var paths = new List<PropertyPath>(_nodes.Keys);
            for (int i = 0; i < paths.Count; i++)
            {
                RefreshNode(paths[i]);
            }
        }

        /// <summary>
        /// 重读单个节点的值（及必要的子树重建）。
        /// 用于"网格自己改了模型"这类不走 INotifyPropertyChanged 的场景：
        /// 直接写模型后节点缓存不会自动刷新，调用方显式把这一格拉回最新。
        /// </summary>
        /// <param name="path">要刷新的节点路径。</param>
        public void Refresh(PropertyPath path)
        {
            if (path == null) return;
            RefreshNode(path);
        }

        /// <summary>排空待处理的通知。必须在渲染线程调用。</summary>
        /// <returns>本次发出的通知数量。</returns>
        public int DrainNotifications()
        {
            return _coalescer.Drain();
        }

        /// <summary>路径上的值发生变化。</summary>
        public event EventHandler<PropertyPathChangedEventArgs>? PathChanged;

        /// <summary>释放订阅。</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _coalescer.PathChanged -= OnCoalescedChange;
            _identities.Clear();
            _bridges.Clear();
        }

        private void Materialize(PropertyNode node)
        {
            node.IsMaterialized = true;
            object? value = node.Value;
            if (value == null)
            {
                return;
            }

            if (_options.DetectCycles)
            {
                PropertyPath? cycleTarget = FindAncestorWithValue(node, value);
                if (cycleTarget != null)
                {
                    node.IsCycle = true;
                    node.CycleTargetPath = cycleTarget;
                    return;
                }
            }

            if (_options.MaxDepth > 0 && node.Depth >= _options.MaxDepth)
            {
                node.IsDepthLimited = true;
                return;
            }

            if (_options.MaxPathLength > 0 && node.Path.Count >= _options.MaxPathLength)
            {
                node.IsPathLimited = true;
                return;
            }

            var children = new List<PropertyNode>();
            if (value is IDictionary dictionary)
            {
                BuildDictionaryChildren(node, dictionary, children);
            }
            else if (value is IList list)
            {
                int cap = _options.MaxChildrenPerNode;
                if (_options.UseLazyChildren)
                {
                    // 惰性集合：网格任意时刻只画几十行，没必要为 15 万个元素各建一个节点、
                    // 各插一次路径字典、各挂一份变更订阅。Count 走集合长度，节点按访问造。
                    node.Children = new LazyChildList(this, node, list, cap);
                    if (cap > 0 && list.Count > cap)
                    {
                        node.IsTruncated = true;
                    }

                    return;
                }

                // 负对照路径：关掉懒投影，退回"一次性建满所有子节点"的 eager 旧实现。
                // 仅用于性能专项的关机制测试；产品默认走上面的懒路径。落到下面的公共
                // 截断 + 注册逻辑，与属性/字典分支共用同一套节点落地流程。
                int eagerCap = cap > 0 ? cap : int.MaxValue;
                for (int i = 0; i < list.Count && i < eagerCap; i++)
                {
                    object? childValue;
                    try
                    {
                        childValue = list[i];
                    }
                    catch (Exception ex) when (ex is ArgumentOutOfRangeException || ex is InvalidOperationException)
                    {
                        childValue = null;
                    }

                    PropertyPath path = node.Path.AppendIndex(i);
                    var child = new PropertyNode(path, "[" + i + "]", null, childValue, node, node.Depth + 1)
                    {
                        IsExpandable = childValue != null && DescriptorTypeRules.IsExpandable(childValue.GetType()),
                    };
                    children.Add(child);
                }
            }
            else if (value is IEnumerable enumerable && !(value is string))
            {
                // 非 IList 的可枚举集合：队列 / 栈 / 集合 / 链表 等。
                // 它们没有下标写入能力，但能枚举，逐个展开成 [0] [1] …，元素继续递归。
                BuildEnumerableChildren(node, enumerable, children);
            }
            else
            {
                BuildPropertyChildren(node, value, children);
            }

            if (_options.MaxChildrenPerNode > 0 && children.Count > _options.MaxChildrenPerNode)
            {
                children.RemoveRange(_options.MaxChildrenPerNode, children.Count - _options.MaxChildrenPerNode);
                node.IsTruncated = true;
            }

            node.Children = children;
            for (int i = 0; i < children.Count; i++)
            {
                _nodes[children[i].Path] = children[i];
                Observe(children[i]);
            }
        }

        private void BuildPropertyChildren(PropertyNode node, object value, List<PropertyNode> children)
        {
            IReadOnlyList<PropertyDescriptor> descriptors = _descriptors.GetDescriptors(value);
            for (int i = 0; i < descriptors.Count; i++)
            {
                PropertyDescriptor descriptor = descriptors[i];
                PropertyPath path = node.Path.AppendName(descriptor.Name);
                object? childValue = ReadChild(value, descriptor, path);
                var child = new PropertyNode(path, descriptor.DisplayName, descriptor, childValue, node, node.Depth + 1)
                {
                    IsExpandable = descriptor.IsExpandable && childValue != null,
                };
                children.Add(child);
            }
        }

        private void BuildEnumerableChildren(PropertyNode node, IEnumerable enumerable, List<PropertyNode> children)
        {
            int cap = _options.MaxChildrenPerNode > 0 ? _options.MaxChildrenPerNode : int.MaxValue;
            int index = 0;
            foreach (object? element in enumerable)
            {
                // 多枚举一条，交给 Materialize 截断并标记，避免对可能无限的集合穷举。
                if (index >= cap + 1)
                {
                    break;
                }

                PropertyPath path = node.Path.AppendIndex(index);
                var child = new PropertyNode(path, "[" + index + "]", null, element, node, node.Depth + 1)
                {
                    IsExpandable = element != null && DescriptorTypeRules.IsExpandable(element.GetType()),
                };
                children.Add(child);
                index++;
            }
        }

        private void BuildDictionaryChildren(PropertyNode node, IDictionary dictionary, List<PropertyNode> children)
        {
            foreach (DictionaryEntry entry in dictionary)
            {
                object key = entry.Key;
                if (key == null)
                {
                    // 空键无法用路径寻址，放弃这个条目而不是给出一个指不回去的节点。
                    continue;
                }

                PropertyPath path = node.Path.AppendKey(key);
                object? childValue = entry.Value;
                var child = new PropertyNode(path, Convert.ToString(key, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty, null, childValue, node, node.Depth + 1)
                {
                    IsExpandable = childValue != null && DescriptorTypeRules.IsExpandable(childValue.GetType()),
                };
                children.Add(child);
            }
        }

        private object? ReadChild(object owner, PropertyDescriptor descriptor, PropertyPath path)
        {
            try
            {
                if (descriptor.Getter != null)
                {
                    return descriptor.Getter(owner);
                }

                return _accessor.ReadChild(owner, PathSegment.ForName(descriptor.Name), path);
            }
            catch (PropertyModelException)
            {
                return null;
            }
        }

        private static PropertyPath? FindAncestorWithValue(PropertyNode node, object value)
        {
            for (PropertyNode? ancestor = node.Parent; ancestor != null; ancestor = ancestor.Parent)
            {
                if (ancestor.Value != null && ReferenceEquals(ancestor.Value, value))
                {
                    return ancestor.Path;
                }
            }

            return null;
        }

        private void Observe(PropertyNode node)
        {
            object? value = node.Value;
            if (value == null || !node.IsExpandable)
            {
                return;
            }

            ObservableObjectBridge bridge = _identities.GetOrCreate(value);
            bridge.RegisterOccurrence(node.Path);
            if (_bridges.Add(bridge))
            {
                // 同一实例只订阅一次：桥是按实例唯一的多处出现不会重复通知。
                WeakReference<PropertyNodeTree> weak = _weakSelf;
                bridge.PropertyChanged += (sender, args) =>
                {
                    if (weak.TryGetTarget(out PropertyNodeTree? tree))
                    {
                        tree.HandlePropertyChanged(sender as ObservableObjectBridge, args);
                    }
                };
                bridge.CollectionChanged += (sender, args) =>
                {
                    if (weak.TryGetTarget(out PropertyNodeTree? tree))
                    {
                        tree.HandleCollectionChanged(sender as ObservableObjectBridge, args);
                    }
                };
            }
        }

        private void HandlePropertyChanged(ObservableObjectBridge? bridge, PropertyChangedEventArgs args)
        {
            if (bridge == null)
            {
                return;
            }

            string? name = args.PropertyName;
            IReadOnlyList<PropertyPath> occurrences = bridge.Occurrences;
            for (int i = 0; i < occurrences.Count; i++)
            {
                PropertyPath path = string.IsNullOrEmpty(name)
                    ? occurrences[i]
                    : occurrences[i].AppendName(name!);
                _coalescer.Post(path, null);
            }
        }

        private void HandleCollectionChanged(ObservableObjectBridge? bridge, NotifyCollectionChangedEventArgs args)
        {
            if (bridge == null)
            {
                return;
            }

            IReadOnlyList<PropertyPath> occurrences = bridge.Occurrences;
            for (int i = 0; i < occurrences.Count; i++)
            {
                _coalescer.Post(occurrences[i], null);
            }
        }

        private void OnCoalescedChange(object? sender, PropertyPathChangedEventArgs args)
        {
            RefreshNode(args.Path);
            PathChanged?.Invoke(this, args);
        }

        private void RefreshNode(PropertyPath path)
        {
            PropertyNode? node = Find(path);
            if (node == null)
            {
                return;
            }

            object? oldValue = node.Value;
            object? value;
            try
            {
                value = _accessor.GetValue(path);
            }
            catch (PropertyModelException)
            {
                return;
            }

            node.Value = value;
            BumpRevision();

            // 子树要重建的两种情形：值被换成了另一个实例（定长数组增删是"造新数组写回父属性"，
            // 旧节点还攥着被替换掉的那个数组，不重建就永远看不到新增的那一格），
            // 或者这一格本来就是个容器（集合/字典的下标缓存：从中间删一项，缓存里 index→元素
            // 全错位；删空再补一项，缓存还会把刚删掉的那个旧节点当成新的一格端出来）。
            // 判据用"值是不是容器"而不是"现在有几个子节点"：空集合刚被追加第一项时计数还没变过来，
            // 按计数判就漏掉了唯一需要重建的那一格。
            bool replaced = !ReferenceEquals(oldValue, value);
            bool isContainer = value is IList || value is IDictionary;
            if (node.IsMaterialized && (replaced || isContainer))
            {
                RebuildChildren(node);
            }
        }

        private void RebuildChildren(PropertyNode node)
        {
            RemoveSubtree(node);
            node.Children = Array.Empty<PropertyNode>();
            node.IsMaterialized = false;
            Materialize(node);
        }

        private void RemoveSubtree(PropertyNode node)
        {
            if (node.Children is LazyChildList)
            {
                // 清理不能反过来把 15 万个惰性节点全造出来：只从路径字典里摘掉
                // 已经造过的后代，惰性视图本身会随 Children 被替换而丢弃。
                RemoveDescendantsFromIndex(node.Path);
                return;
            }

            for (int i = 0; i < node.Children.Count; i++)
            {
                PropertyNode child = node.Children[i];
                RemoveSubtree(child);
                Unobserve(child);
                _nodes.Remove(child.Path);
            }
        }

        /// <summary>
        /// 剪掉一个节点时把它那次观察登记撤销。
        /// 不注销的代价是真实的：桥里的路径还挂着，目标一变化就照旧往这些**已经不在树上的路径**
        /// Post，刷新打在空气上；而 <c>_occurrences</c> 随折叠/重建的次数单调增长，
        /// 长会话下线性变宽（同一个实例每次换到下标都会多登记一条）。
        /// </summary>
        /// <param name="node">即将从树上摘掉的节点。</param>
        private void Unobserve(PropertyNode node)
        {
            object? value = node.Value;
            if (value == null || !node.IsExpandable)
            {
                return;
            }

            if (_identities.TryGet(value, out ObservableObjectBridge? bridge) && bridge != null)
            {
                bridge.UnregisterOccurrence(node.Path);
            }
        }

        private void RemoveDescendantsFromIndex(PropertyPath path)
        {
            if (_nodes.Count == 0)
            {
                return;
            }

            List<PropertyPath>? stale = null;
            foreach (PropertyPath key in _nodes.Keys)
            {
                if (!path.IsAncestorOf(key))
                {
                    continue;
                }

                if (stale == null)
                {
                    stale = new List<PropertyPath>();
                }

                stale.Add(key);
            }

            if (stale == null)
            {
                return;
            }

            for (int i = 0; i < stale.Count; i++)
            {
                if (_nodes.TryGetValue(stale[i], out PropertyNode? descendant))
                {
                    Unobserve(descendant);
                }

                _nodes.Remove(stale[i]);
            }
        }
    }
}
