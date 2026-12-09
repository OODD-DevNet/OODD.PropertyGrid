using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;

namespace OODD.PropertyModel
{
    /// <summary>
    /// 会话级扁平搜索索引。把「名称 / 显示名 / 分类 / 描述 / 值」压成一份线性条目表，
    /// 搜索时只扫这张表，不再为了匹配而把整棵树物化出来。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 旧路径的 2.4~3.6 秒不花在字符串比较上，而花在
    /// <c>MaterializeDescendants()</c>：15 万个集合元素每个都要建节点、
    /// 建路径、插字典、挂变更订阅，再对每个节点做五字段匹配。
    /// 索引绕开这一切——它直接扫模型的值图，只产出"可搜索文本 + 路径"，
    /// 不建 <see cref="PropertyNode"/>。
    /// </para>
    /// <para>
    /// 遍历的边界（回环、深度、路径长度、子节点上限）与
    /// <see cref="PropertyNodeTree.Materialize"/> 保持一致，否则索引会漏项或多出 phantom 命中。
    /// 这一致性由测试里的交叉验证断言钉住：索引条目路径集合必须等于
    /// 全量物化后树的节点路径集合。
    /// </para>
    /// <para>
    /// 失效靠 <see cref="PropertyNodeTree.Revision"/>：写回、集合增删、通知刷新都会让
    /// 投影作废并递增版本号，索引发现版本不匹配时重建。命中路径会被定点物化，
    /// 所以 <c>Find(命中项)</c> 的对外语义与全量物化路径一致。
    /// </para>
    /// </remarks>
    internal sealed class PropertySearchIndex
    {
        /// <summary>
        /// 字段边界。词项由 <see cref="PropertySearch"/> 按空白切分而来，绝不含换行符，
        /// 所以合并文本里不会跨字段拼出假命中；这条口径由 SearchIndexWiringTests 钉住。
        /// </summary>
        private const string FieldSeparator = "\n";

        private readonly PropertyNodeTree _tree;
        private readonly List<Entry> _entries = new List<Entry>();
        private int _revision = -1;

        internal PropertySearchIndex(PropertyNodeTree tree)
        {
            _tree = tree ?? throw new ArgumentNullException(nameof(tree));
        }

        /// <summary>索引条目数（诊断用）。</summary>
        internal int EntryCount => _entries.Count;

        /// <summary>重建次数（诊断用：缓存生效时连续搜索不应该反复重建）。</summary>
        internal int RebuildCount { get; private set; }

        /// <summary>索引条目的路径集合，供交叉验证断言使用。</summary>
        internal IReadOnlyList<PropertyPath> Paths
        {
            get
            {
                EnsureBuilt();
                var paths = new List<PropertyPath>(_entries.Count);
                for (int i = 0; i < _entries.Count; i++)
                {
                    paths.Add(_entries[i].Path);
                }

                return paths;
            }
        }

        /// <summary>取得命中路径集合；命中项在树里被定点物化。</summary>
        internal HashSet<PropertyPath> CollectHits(PropertySearch search)
        {
            EnsureBuilt();
            var hits = new HashSet<PropertyPath>();
            for (int i = 0; i < _entries.Count; i++)
            {
                Entry entry = _entries[i];
                // 五字段已在建索引时拼成一份文本：每个词项一次 IndexOf，
                // 而不是逐条目最多五次（15 万条 × 词项数 × 5 是原来的秒级长尾）。
                if (search.MatchesCombined(entry.Combined))
                {
                    hits.Add(entry.Path);
                }
            }

            // 命中项要能在树里被找到（原全量物化路径保证了这一点）。
            // 只物化命中的那几条路径，不为兄弟节点付出任何代价。
            foreach (PropertyPath path in hits)
            {
                _tree.MaterializePath(path);
            }

            return hits;
        }

        private void EnsureBuilt()
        {
            if (_revision == _tree.Revision)
            {
                return;
            }

            _entries.Clear();
            RebuildCount++;
            _revision = _tree.Revision;

            var ancestors = new List<object>();
            var root = _tree.Root;
            Scan(new Item(root.Path, root.DisplayName, null, null, root.Value, 0, root.IsExpandable), ancestors);
        }

        private void Scan(Item item, List<object> ancestors)
        {
            string pathText = item.Path.ToString();
            string? valueText = PropertySearch.FormatValue(item.Value);

            // 用 Concat 的定参重载拼，避免 params 数组在建索引时再多分配 15 万个小数组。
            string combined = string.Concat(
                string.Concat(pathText, FieldSeparator, item.Display, FieldSeparator),
                string.Concat(item.Category ?? string.Empty, FieldSeparator,
                              item.Description ?? string.Empty, FieldSeparator),
                valueText ?? string.Empty);
            _entries.Add(new Entry(item.Path, combined));

            object? value = item.Value;
            if (!item.IsExpandable || value == null)
            {
                return;
            }

            PropertyModelOptions options = _tree.Options;
            if (options.DetectCycles && HasAncestorValue(ancestors, value))
            {
                return;
            }

            if (options.MaxDepth > 0 && item.Depth >= options.MaxDepth)
            {
                return;
            }

            if (options.MaxPathLength > 0 && item.Path.Count >= options.MaxPathLength)
            {
                return;
            }

            int cap = options.MaxChildrenPerNode > 0 ? options.MaxChildrenPerNode : int.MaxValue;
            ancestors.Add(value);

            if (value is IDictionary dictionary)
            {
                int added = 0;
                foreach (DictionaryEntry entry in dictionary)
                {
                    if (entry.Key == null || added >= cap)
                    {
                        continue;
                    }

                    PropertyPath path = item.Path.AppendKey(entry.Key);
                    string display = Convert.ToString(entry.Key, CultureInfo.InvariantCulture) ?? string.Empty;
                    Scan(MakeItem(path, display, null, entry.Value, item.Depth + 1), ancestors);
                    added++;
                }
            }
            else if (value is IList list)
            {
                int count = list.Count > cap ? cap : list.Count;
                for (int i = 0; i < count; i++)
                {
                    object? childValue = ReadListElement(list, i);
                    PropertyPath path = item.Path.AppendIndex(i);
                    Scan(MakeItem(path, "[" + i + "]", null, childValue, item.Depth + 1), ancestors);
                }
            }
            else if (value is IEnumerable enumerable && !(value is string))
            {
                int added = 0;
                foreach (object? element in enumerable)
                {
                    if (added >= cap)
                    {
                        break;
                    }

                    PropertyPath path = item.Path.AppendIndex(added);
                    Scan(MakeItem(path, "[" + added + "]", null, element, item.Depth + 1), ancestors);
                    added++;
                }
            }
            else
            {
                IReadOnlyList<PropertyDescriptor> descriptors = _tree.Descriptors.GetDescriptors(value);
                int count = descriptors.Count > cap ? cap : descriptors.Count;
                for (int i = 0; i < count; i++)
                {
                    PropertyDescriptor descriptor = descriptors[i];
                    PropertyPath path = item.Path.AppendName(descriptor.Name);
                    object? childValue = ReadChild(value, descriptor, path);
                    Scan(new Item(
                        path,
                        descriptor.DisplayName,
                        descriptor.Category,
                        descriptor.Description,
                        childValue,
                        item.Depth + 1,
                        descriptor.IsExpandable && childValue != null), ancestors);
                }
            }

            ancestors.RemoveAt(ancestors.Count - 1);
        }

        private static Item MakeItem(PropertyPath path, string display, PropertyDescriptor? descriptor, object? value, int depth)
        {
            return new Item(
                path,
                display,
                descriptor?.Category,
                descriptor?.Description,
                value,
                depth,
                value != null && DescriptorTypeRules.IsExpandable(value.GetType()));
        }

        private object? ReadChild(object owner, PropertyDescriptor descriptor, PropertyPath path)
        {
            try
            {
                if (descriptor.Getter != null)
                {
                    return descriptor.Getter(owner);
                }

                return _tree.Accessor.ReadChild(owner, PathSegment.ForName(descriptor.Name), path);
            }
            catch (PropertyModelException)
            {
                return null;
            }
        }

        private static object? ReadListElement(IList list, int index)
        {
            try
            {
                return list[index];
            }
            catch (Exception ex) when (ex is ArgumentOutOfRangeException || ex is InvalidOperationException)
            {
                return null;
            }
        }

        private static bool HasAncestorValue(List<object> ancestors, object value)
        {
            for (int i = 0; i < ancestors.Count; i++)
            {
                if (ReferenceEquals(ancestors[i], value))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 一条可搜索记录：只留路径与预拼文本。旧版每条目存五份字段引用，
        /// 搜索时每个词项最多做五次 IndexOf；现在每词项一次，struct 也从六份引用缩成两份。
        /// </summary>
        private readonly struct Entry
        {
            internal readonly PropertyPath Path;
            internal readonly string Combined;

            internal Entry(PropertyPath path, string combined)
            {
                Path = path;
                Combined = combined;
            }
        }

        private readonly struct Item
        {
            internal readonly PropertyPath Path;
            internal readonly string Display;
            internal readonly string? Category;
            internal readonly string? Description;
            internal readonly object? Value;
            internal readonly int Depth;
            internal readonly bool IsExpandable;

            internal Item(PropertyPath path, string display, string? category, string? description,
                object? value, int depth, bool isExpandable)
            {
                Path = path;
                Display = display;
                Category = category;
                Description = description;
                Value = value;
                Depth = depth;
                IsExpandable = isExpandable;
            }
        }
    }
}
