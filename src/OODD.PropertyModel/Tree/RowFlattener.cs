using System;
using System.Collections;
using System.Collections.Generic;

namespace OODD.PropertyModel
{
    /// <summary>行投影的形态。</summary>
    public enum RowFlattenMode
    {
        /// <summary>平铺：按树的自然顺序。</summary>
        Flat = 0,

        /// <summary>分类：按分类分组，组前插分类标题行。</summary>
        Category = 1,
    }

    /// <summary>行投影参数。折叠、搜索、分类都是同一份 flatten 的不同投影。</summary>
    public sealed class RowFlattenOptions
    {
        /// <summary>投影形态。</summary>
        public RowFlattenMode Mode { get; set; } = RowFlattenMode.Flat;

        /// <summary>搜索文本，为空表示不搜索。</summary>
        public string? SearchText { get; set; }

        /// <summary>搜索时是否物化尚未展开的子树。</summary>
        public bool SearchMaterializesHidden { get; set; } = true;

        /// <summary>
        /// 是否走搜索索引。关掉它必退回"全量物化整棵树再逐节点匹配"的慢路径，
        /// 这是性能专项的负对照开关，也是索引结果必须与慢路径逐字一致的验收锚点。
        /// </summary>
        public bool UseSearchIndex { get; set; } = true;
    }

    /// <summary>属性网格的一行。</summary>
    public sealed class PropertyRow
    {
        internal PropertyRow(PropertyNode node, int depth, bool isGroupHeader, string? groupName)
        {
            Node = node;
            Depth = depth;
            IsGroupHeader = isGroupHeader;
            GroupName = groupName;
        }

        /// <summary>对应的节点。</summary>
        public PropertyNode Node { get; }

        /// <summary>路径。</summary>
        public PropertyPath Path => Node.Path;

        /// <summary>缩进层级。</summary>
        public int Depth { get; }

        /// <summary>显示名。</summary>
        public string DisplayName => Node.DisplayName;

        /// <summary>分类名。</summary>
        public string? Category => Node.Descriptor?.Category;

        /// <summary>是否有子节点。</summary>
        public bool IsExpandable => Node.IsExpandable;

        /// <summary>是否已展开。</summary>
        public bool IsExpanded => Node.IsExpanded;

        /// <summary>是否是分类标题行。</summary>
        public bool IsGroupHeader { get; }

        /// <summary>分类标题名。</summary>
        public string? GroupName { get; }

        /// <summary>当前值。</summary>
        public object? Value => Node.Value;

        /// <summary>是否是引用回环节点。</summary>
        public bool IsCycle => Node.IsCycle;

        /// <summary>回环指向的路径。</summary>
        public PropertyPath? CycleTargetPath => Node.CycleTargetPath;

        /// <summary>返回该行的简短表示。</summary>
        public override string ToString()
        {
            return new string(' ', Depth * 2) + DisplayName;
        }
    }

    /// <summary>
    /// 一行的占位。只记「从哪个子节点列表的第几个取」，不预先造
    /// <see cref="PropertyNode"/>，更不预先造 <see cref="PropertyRow"/>。
    /// </summary>
    internal readonly struct RowSlot
    {
        internal readonly IReadOnlyList<PropertyNode> Source;
        internal readonly int Index;
        internal readonly PropertyNode? HeaderNode;
        internal readonly int Depth;
        internal readonly bool IsGroupHeader;
        internal readonly string? GroupName;

        private RowSlot(IReadOnlyList<PropertyNode> source, int index, PropertyNode? headerNode,
            int depth, bool isGroupHeader, string? groupName)
        {
            Source = source;
            Index = index;
            HeaderNode = headerNode;
            Depth = depth;
            IsGroupHeader = isGroupHeader;
            GroupName = groupName;
        }

        internal static RowSlot ForNode(IReadOnlyList<PropertyNode> source, int index, int depth, string? groupName)
        {
            return new RowSlot(source, index, null, depth, false, groupName);
        }

        internal static RowSlot ForHeader(IReadOnlyList<PropertyNode> source, PropertyNode parent, int depth, string groupName)
        {
            return new RowSlot(source, -1, parent, depth, true, groupName);
        }
    }

    /// <summary>
    /// 行视图：对外仍是 <see cref="IReadOnlyList{PropertyRow}"/>，但
    /// <see cref="PropertyRow"/> 只在按索引真正被读到时才造出来。
    /// 网格任意时刻只物化几十行，于是 15 万行的投影不再等于 15 万次对象分配。
    /// </summary>
    internal sealed class RowSlotListView : IReadOnlyList<PropertyRow>
    {
        private readonly PropertyNodeTree _tree;
        private readonly List<RowSlot> _slots;
        private readonly Dictionary<int, PropertyRow> _cache = new Dictionary<int, PropertyRow>();

        internal RowSlotListView(PropertyNodeTree tree, List<RowSlot> slots)
        {
            _tree = tree;
            _slots = slots;
        }

        /// <summary>已经真正造出来的行数（诊断用）。</summary>
        internal int MaterializedRowCount { get; private set; }

        /// <summary>占位行的数量，与索引访问保持 O(1)。</summary>
        public int Count => _slots.Count;

        public PropertyRow this[int index]
        {
            get
            {
                PropertyRow? row;
                if (_cache.TryGetValue(index, out row))
                {
                    return row;
                }

                RowSlot slot = _slots[index];
                PropertyNode node;
                if (slot.IsGroupHeader)
                {
                    node = slot.HeaderNode!;
                }
                else
                {
                    node = slot.Source[slot.Index];
                    _tree.RegisterNode(node);
                }

                row = new PropertyRow(node, slot.Depth, slot.IsGroupHeader, slot.GroupName);
                _cache[index] = row;
                MaterializedRowCount++;
                return row;
            }
        }

        public IEnumerator<PropertyRow> GetEnumerator()
        {
            for (int i = 0; i < _slots.Count; i++)
            {
                yield return this[i];
            }
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }
    }

    /// <summary>
    /// 行投影器。把树压成一维行数组，展开状态由路径决定。
    /// </summary>
    public sealed class RowFlattener
    {
        private readonly PropertyNodeTree _tree;
        private RowSlotListView? _cached;

        /// <summary>创建投影器。</summary>
        /// <param name="tree">属性树。</param>
        /// <param name="options">投影参数。</param>
        public RowFlattener(PropertyNodeTree tree, RowFlattenOptions? options = null)
        {
            _tree = tree ?? throw new ArgumentNullException(nameof(tree));
            Options = options ?? new RowFlattenOptions();
        }

        /// <summary>投影参数。</summary>
        public RowFlattenOptions Options { get; }

        /// <summary>当前的一维行。</summary>
        public IReadOnlyList<PropertyRow> Rows
        {
            get
            {
                if (_cached == null)
                {
                    _cached = Build();
                }

                return _cached;
            }
        }

        /// <summary>本次投影里真正造出来的 <see cref="PropertyRow"/> 数（诊断用）。</summary>
        public int MaterializedRowCount => _cached == null ? 0 : _cached.MaterializedRowCount;

        /// <summary>作废缓存，下次读取时重算。</summary>
        /// <remarks>
        /// 刻意<b>不</b>在这里递增 Revision：搜索索引扫的是模型值图，
        /// 行投影作废（换搜索词、展开折叠、物化命中）不改模型内容；
        /// 真正的内容变化（写回、集合增删、通知重读）由 PropertyNodeTree
        /// 的写回路径与 RefreshNode 自己递增。若在这里也 bump，每次换搜索词
        /// 都会把 15 万条索引全部重建——0.31 批实测（bigperf [5]）：
        /// 索引已建后再搜一个窄词仍要 919ms，根因就是它。
        /// </remarks>
        public void Invalidate()
        {
            _cached = null;
        }

        /// <summary>重新计算行投影。</summary>
        public IReadOnlyList<PropertyRow> Flatten()
        {
            _cached = null;
            return Rows;
        }

        private RowSlotListView Build()
        {
            var slots = new List<RowSlot>();
            var search = new PropertySearch(Options.SearchText);
            HashSet<PropertyPath>? hits = null;

            if (search.IsActive)
            {
                hits = CollectHits(search);
                ExpandHitAncestors(hits);
            }

            AppendLevel(_tree.Root, 0, slots, hits);
            return new RowSlotListView(_tree, slots);
        }

        /// <summary>
        /// 取命中集合。默认走索引（不物化整棵树）；
        /// <see cref="RowFlattenOptions.UseSearchIndex"/> 关掉后走原来的全量物化慢路径，
        /// 两者结果必须逐字一致——这是索引的负对照。
        /// </summary>
        private HashSet<PropertyPath> CollectHits(PropertySearch search)
        {
            if (Options.UseSearchIndex && Options.SearchMaterializesHidden)
            {
                return _tree.CollectSearchHits(search);
            }

            if (Options.SearchMaterializesHidden)
            {
                _tree.MaterializeDescendants();
            }

            var hits = new HashSet<PropertyPath>();
            var pending = new Stack<PropertyNode>();
            pending.Push(_tree.Root);
            while (pending.Count > 0)
            {
                PropertyNode node = pending.Pop();
                if (search.Matches(node))
                {
                    hits.Add(node.Path);
                }

                for (int i = 0; i < node.Children.Count; i++)
                {
                    pending.Push(node.Children[i]);
                }
            }

            return hits;
        }

        /// <summary>
        /// 把命中项的每一级祖先也标成命中。之后"某节点是否有命中后代"就是一次
        /// HashSet 查询，不必再对每个孩子递归整棵子树（原来是 O(子树规模)）。
        /// </summary>
        private static void ExpandHitAncestors(HashSet<PropertyPath> hits)
        {
            if (hits.Count == 0)
            {
                return;
            }

            var added = new List<PropertyPath>();
            foreach (PropertyPath path in hits)
            {
                if (path.IsRoot)
                {
                    continue;
                }

                PropertyPath parent = path.Parent;
                while (!parent.IsRoot)
                {
                    if (hits.Contains(parent))
                    {
                        break;
                    }

                    added.Add(parent);
                    parent = parent.Parent;
                }
            }

            for (int i = 0; i < added.Count; i++)
            {
                hits.Add(added[i]);
            }
        }

        private void AppendLevel(PropertyNode parent, int depth, List<RowSlot> slots, HashSet<PropertyPath>? hits)
        {
            if (parent.IsExpanded)
            {
                _tree.EnsureChildren(parent);
            }

            IReadOnlyList<PropertyNode> children = parent.Children;
            if (children.Count == 0)
            {
                return;
            }

            if (Options.Mode == RowFlattenMode.Category && !(children is LazyChildList))
            {
                AppendCategorized(parent, children, depth, slots, hits);
                return;
            }

            AppendRange(parent, children, depth, slots, hits, null);
        }

        /// <summary>
        /// 平铺一段子节点。只写占位，不取节点；判断是否要递归下去也尽量走路径集合，
        /// 免得为了"看一眼有没有展开"把 15 万个惰性节点全造出来。
        /// </summary>
        private void AppendRange(
            PropertyNode parent,
            IReadOnlyList<PropertyNode> children,
            int depth,
            List<RowSlot> slots,
            HashSet<PropertyPath>? hits,
            string? groupName)
        {
            LazyChildList? lazyList = children as LazyChildList;
            HashSet<int>? expandedSet = null;
            if (lazyList != null)
            {
                IReadOnlyList<int> expandedIndices = _tree.GetExpandedChildIndices(parent.Path);
                if (expandedIndices.Count > 0)
                {
                    expandedSet = new HashSet<int>(expandedIndices);
                }
            }

            for (int i = 0; i < children.Count; i++)
            {
                PropertyPath childPath = lazyList == null
                    ? children[i].Path
                    : parent.Path.AppendIndex(i);

                if (hits != null && !hits.Contains(childPath))
                {
                    continue;
                }

                slots.Add(RowSlot.ForNode(children, i, depth, groupName));

                bool expanded = lazyList != null
                    ? expandedSet != null && expandedSet.Contains(i)
                    : _tree.IsExpanded(childPath);
                bool hasHitDescendant = hits != null && HasHitDescendant(childPath, hits);
                if (expanded || hasHitDescendant)
                {
                    PropertyNode? childNode = lazyList == null ? children[i] : _tree.Find(childPath);
                    if (childNode != null)
                    {
                        AppendLevel(childNode, depth + 1, slots, hits);
                    }
                }
            }
        }

        /// <summary>
        /// 搜索态下判断是否需要往下展开一层：命中集合里存在以 childPath 为前缀的更深层路径。
        /// 命中项通常很少，这里按命中集合遍历，比递归整棵子树便宜。
        /// </summary>
        private static bool HasHitDescendant(PropertyPath childPath, HashSet<PropertyPath> hits)
        {
            foreach (PropertyPath path in hits)
            {
                if (childPath.IsAncestorOf(path))
                {
                    return true;
                }
            }

            return false;
        }

        private void AppendCategorized(
            PropertyNode parent,
            IReadOnlyList<PropertyNode> children,
            int depth,
            List<RowSlot> slots,
            HashSet<PropertyPath>? hits)
        {
            var groups = new List<KeyValuePair<string, List<int>>>();
            var index = new Dictionary<string, int>(StringComparer.Ordinal);

            for (int i = 0; i < children.Count; i++)
            {
                string category = children[i].Descriptor?.Category ?? string.Empty;
                if (!index.TryGetValue(category, out int position))
                {
                    position = groups.Count;
                    index[category] = position;
                    groups.Add(new KeyValuePair<string, List<int>>(category, new List<int>()));
                }

                groups[position].Value.Add(i);
            }

            for (int g = 0; g < groups.Count; g++)
            {
                KeyValuePair<string, List<int>> group = groups[g];
                List<int> members = group.Value;
                int start = slots.Count;

                for (int m = 0; m < members.Count; m++)
                {
                    int childIndex = members[m];
                    PropertyPath childPath = children[childIndex].Path;
                    if (hits != null && !hits.Contains(childPath))
                    {
                        continue;
                    }

                    // 分类模式下需要保留"该行属于哪个组"，但同样不预先造 PropertyRow。
                    slots.Add(RowSlot.ForNode(children, childIndex, depth, group.Key));

                    bool recurse = hits != null
                        ? HasHitDescendant(childPath, hits)
                        : children[childIndex].IsExpanded;
                    if (recurse)
                    {
                        AppendLevel(children[childIndex], depth + 1, slots, hits);
                    }
                }

                if (!string.IsNullOrEmpty(group.Key) && slots.Count > start)
                {
                    slots.Insert(start, RowSlot.ForHeader(children, parent, depth, group.Key));
                }
            }
        }
    }
}
