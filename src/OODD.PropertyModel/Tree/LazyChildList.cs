using System;
using System.Collections;
using System.Collections.Generic;

namespace OODD.PropertyModel
{
    /// <summary>
    /// 集合节点的惰性子节点视图：只按访问过的下标造 <see cref="PropertyNode"/>。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 15 万个元素的 <see cref="IList"/> 一次性建满子节点时，成本不在"画一行"而在
    /// 「给每个元素建节点 + 塞进路径字典 + 挂变更订阅」。网格任意时刻只物化 43 行，
    /// 其余 149957 个节点纯属浪费。
    /// </para>
    /// <para>
    /// 本视图把 <see cref="Count"/> 变成 O(1) 的集合长度，把 <c>this[i]</c> 变成
    /// 「按需造一个节点」。它实现的是 <see cref="IReadOnlyList{T}"/>，所以对
    /// <see cref="RowFlattener"/>、回环检测、分类投影来说与全量子节点列表没有区别；
    /// 区别只在"节点何时存在"——未访问的节点不在路径字典里，需要时由
    /// <see cref="PropertyNodeTree.Find"/> 按需补上。
    /// </para>
    /// <para>
    /// 集合本身发生增删时由 <see cref="PropertyNodeTree"/> 重建子树，本视图随之丢弃，
    /// 因此缓存不会留着旧下标的节点。
    /// </para>
    /// </remarks>
    internal sealed class LazyChildList : IReadOnlyList<PropertyNode>
    {
        private readonly PropertyNodeTree _tree;
        private readonly PropertyNode _parent;
        private readonly IList _list;
        private readonly Dictionary<int, PropertyNode> _cache = new Dictionary<int, PropertyNode>();
        private readonly int _cap;

        /// <summary>创建惰性子节点视图。</summary>
        /// <param name="tree">所属树，负责造节点并注册。</param>
        /// <param name="parent">集合节点。</param>
        /// <param name="list">集合实例。</param>
        /// <param name="cap">子节点数量上限，0 表示不限。</param>
        internal LazyChildList(PropertyNodeTree tree, PropertyNode parent, IList list, int cap)
        {
            _tree = tree ?? throw new ArgumentNullException(nameof(tree));
            _parent = parent ?? throw new ArgumentNullException(nameof(parent));
            _list = list ?? throw new ArgumentNullException(nameof(list));
            _cap = cap > 0 ? cap : int.MaxValue;
        }

        /// <summary>可见子节点数（受 <c>MaxChildrenPerNode</c> 截断）。</summary>
        public int Count
        {
            get
            {
                int count = _list.Count;
                return count > _cap ? _cap : count;
            }
        }

        /// <summary>按需取得第 <paramref name="index"/> 个子节点。</summary>
        public PropertyNode this[int index]
        {
            get
            {
                if (index < 0 || index >= Count)
                {
                    throw new ArgumentOutOfRangeException(nameof(index));
                }

                PropertyNode? node;
                if (!_cache.TryGetValue(index, out node))
                {
                    node = _tree.CreateListChild(_parent, _list, index);
                    _cache[index] = node;
                }

                return node;
            }
        }

        /// <summary>底层集合实例，供搜索索引直接扫值，避免为了匹配而造节点。</summary>
        internal IList List => _list;

        /// <summary>按路径末段的索引取节点（不越界时）。供树的按需查找使用。</summary>
        internal bool TryGetByIndex(int index, out PropertyNode? node)
        {
            if (index < 0 || index >= Count)
            {
                node = null;
                return false;
            }

            node = this[index];
            return true;
        }

        /// <summary>已经真正造出来的节点数（诊断用）。</summary>
        internal int MaterializedCount => _cache.Count;

        public IEnumerator<PropertyNode> GetEnumerator()
        {
            for (int i = 0; i < Count; i++)
            {
                yield return this[i];
            }
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }
    }
}
