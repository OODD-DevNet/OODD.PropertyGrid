using System;
using System.Collections.Generic;

namespace OODD.PropertyModel
{
    /// <summary>
    /// 多对象选择下的"多值"标记。多个对象的同一属性取值不同时显示它。
    /// </summary>
    public sealed class MultiValueToken
    {
        private MultiValueToken()
        {
        }

        /// <summary>共享实例。</summary>
        public static MultiValueToken Instance { get; } = new MultiValueToken();

        /// <summary>显示文本。</summary>
        public override string ToString()
        {
            return "<多值>";
        }
    }

    /// <summary>
    /// 多对象选择。多个根对象取属性交集，取值不一致时显示"多值"，写入对每个对象各生成一条变更。
    /// </summary>
    public sealed class PropertySelection
    {
        private readonly List<ValueAccessor> _accessors = new List<ValueAccessor>();
        private readonly List<object> _roots = new List<object>();
        private readonly IDescriptorBuilder _descriptors;

        /// <summary>创建多对象选择。</summary>
        /// <param name="roots">根对象集合，至少一个。</param>
        /// <param name="descriptors">描述符构建器。</param>
        public PropertySelection(IEnumerable<object> roots, IDescriptorBuilder? descriptors = null)
        {
            if (roots == null)
            {
                throw new ArgumentNullException(nameof(roots));
            }

            _descriptors = descriptors ?? new DescriptorBuilder();
            foreach (object root in roots)
            {
                if (root == null)
                {
                    throw new ArgumentException("根对象集合里不允许 null。", nameof(roots));
                }

                _roots.Add(root);
                _accessors.Add(new ValueAccessor(root, _descriptors));
            }

            if (_roots.Count == 0)
            {
                throw new ArgumentException("至少要有一个根对象。", nameof(roots));
            }
        }

        /// <summary>根对象数量。</summary>
        public int Count => _roots.Count;

        /// <summary>根对象集合。</summary>
        public IReadOnlyList<object> Roots => _roots;

        /// <summary>各根对象的访问器。</summary>
        public IReadOnlyList<ValueAccessor> Accessors => _accessors;

        /// <summary>
        /// 属性交集：所有根对象都有的属性，按首个根对象的顺序排列。
        /// </summary>
        public IReadOnlyList<PropertyDescriptor> Descriptors
        {
            get
            {
                var result = new List<PropertyDescriptor>();
                IReadOnlyList<PropertyDescriptor> first = _descriptors.GetDescriptors(_roots[0]);
                for (int i = 0; i < first.Count; i++)
                {
                    PropertyDescriptor candidate = first[i];
                    if (!candidate.IsBrowsable)
                    {
                        continue;
                    }

                    bool present = true;
                    for (int r = 1; r < _roots.Count; r++)
                    {
                        if (_descriptors.FindDescriptor(_roots[r], candidate.Name) == null)
                        {
                            present = false;
                            break;
                        }
                    }

                    if (present)
                    {
                        result.Add(candidate);
                    }
                }

                return result;
            }
        }

        /// <summary>取值。</summary>
        /// <param name="path">路径，相对每个根对象。</param>
        /// <param name="value">取值，多个对象不一致时为 <see cref="MultiValueToken"/>。</param>
        /// <param name="isMultiValue">是否多值。</param>
        public bool TryGetValue(PropertyPath path, out object? value, out bool isMultiValue)
        {
            if (path == null)
            {
                throw new ArgumentNullException(nameof(path));
            }

            object? first = null;
            bool hasValue = false;
            bool same = true;

            for (int i = 0; i < _accessors.Count; i++)
            {
                object? current;
                try
                {
                    current = _accessors[i].GetValue(path);
                }
                catch (PropertyModelException)
                {
                    current = null;
                }

                if (!hasValue)
                {
                    first = current;
                    hasValue = true;
                    continue;
                }

                if (!Equals(first, current))
                {
                    same = false;
                    break;
                }
            }

            isMultiValue = !same;
            value = same ? first : MultiValueToken.Instance;
            return hasValue;
        }

        /// <summary>该路径在多个对象上是否是多值。</summary>
        /// <param name="path">路径。</param>
        public bool IsMultiValue(PropertyPath path)
        {
            TryGetValue(path, out object? _, out bool isMultiValue);
            return isMultiValue;
        }

        /// <summary>
        /// 写入所有根对象，每个对象生成一条变更，调用方把它们并成一条批量命令。
        /// </summary>
        /// <param name="path">路径。</param>
        /// <param name="value">新值。</param>
        /// <returns>每个根对象一条变更。</returns>
        public IReadOnlyList<PropertyValueChange> SetValue(PropertyPath path, object? value)
        {
            if (path == null)
            {
                throw new ArgumentNullException(nameof(path));
            }

            var changes = new List<PropertyValueChange>(_accessors.Count);
            for (int i = 0; i < _accessors.Count; i++)
            {
                object? oldValue = _accessors[i].GetValue(path);
                _accessors[i].SetValue(path, value);
                changes.Add(new PropertyValueChange(path, oldValue, value));
            }

            return changes;
        }
    }
}
