using System;
using System.Collections.Generic;

namespace OODD.PropertyModel
{
    /// <summary>
    /// 节点地址。由段序列构成，是读、写、通知、撤销、序列化的唯一寻址方式。
    /// </summary>
    /// <remarks>
    /// 路径是不可变的：任何"改一个属性"的意图都表达为"在某条路径上写一个值"。
    /// 之所以不采用"对象引用 + 父指针"，是因为父指针在共享子对象时会形成多父，
    /// 而多父场景（同一实例被挂在多处）正是身份图必须处理的核心情形。
    /// </remarks>
    public sealed class PropertyPath : IEquatable<PropertyPath>
    {
        private readonly PathSegment[] _segments;
        private int _hash;
        private bool _hashComputed;

        /// <summary>创建路径。</summary>
        /// <param name="segments">段序列，按顺序拼接。</param>
        public PropertyPath(params PathSegment[] segments)
        {
            _segments = segments ?? Array.Empty<PathSegment>();
        }

        /// <summary>根路径（空序列）。</summary>
        public static PropertyPath Root { get; } = new PropertyPath();

        /// <summary>段数量。</summary>
        public int Count => _segments.Length;

        /// <summary>取第 <paramref name="index"/> 段。</summary>
        /// <param name="index">段下标。</param>
        public PathSegment this[int index] => _segments[index];

        /// <summary>段序列视图。</summary>
        public IReadOnlyList<PathSegment> Segments => _segments;

        /// <summary>是否是根路径。</summary>
        public bool IsRoot => _segments.Length == 0;

        /// <summary>最后一段。</summary>
        /// <exception cref="InvalidOperationException">路径是根路径。</exception>
        public PathSegment LastSegment
        {
            get
            {
                if (_segments.Length == 0)
                {
                    throw new InvalidOperationException("根路径没有最后一段。");
                }

                return _segments[_segments.Length - 1];
            }
        }

        /// <summary>父路径（去掉最后一段）。</summary>
        /// <exception cref="InvalidOperationException">路径是根路径。</exception>
        public PropertyPath Parent
        {
            get
            {
                if (_segments.Length == 0)
                {
                    throw new InvalidOperationException("根路径没有父路径。");
                }

                var copy = new PathSegment[_segments.Length - 1];
                Array.Copy(_segments, copy, copy.Length);
                return new PropertyPath(copy);
            }
        }

        /// <summary>在末尾追加一段，得到新路径。</summary>
        /// <param name="segment">要追加的段。</param>
        public PropertyPath Append(PathSegment segment)
        {
            var copy = new PathSegment[_segments.Length + 1];
            Array.Copy(_segments, copy, _segments.Length);
            copy[_segments.Length] = segment;
            return new PropertyPath(copy);
        }

        /// <summary>在末尾追加名字段。</summary>
        /// <param name="name">属性名或字段名。</param>
        public PropertyPath AppendName(string name)
        {
            return Append(PathSegment.ForName(name));
        }

        /// <summary>在末尾追加下标段。</summary>
        /// <param name="index">列表下标。</param>
        public PropertyPath AppendIndex(int index)
        {
            return Append(PathSegment.ForIndex(index));
        }

        /// <summary>在末尾追加键段。</summary>
        /// <param name="key">字典键。</param>
        public PropertyPath AppendKey(object key)
        {
            return Append(PathSegment.ForKey(key));
        }

        /// <summary>
        /// 判断本路径是否为 <paramref name="other"/> 的前缀（允许相等）。
        /// </summary>
        /// <param name="other">待比较路径。</param>
        public bool IsPrefixOf(PropertyPath other)
        {
            if (other == null)
            {
                return false;
            }

            if (_segments.Length > other._segments.Length)
            {
                return false;
            }

            for (int i = 0; i < _segments.Length; i++)
            {
                if (!_segments[i].Equals(other._segments[i]))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// 判断本路径是否为 <paramref name="other"/> 的严格祖先（不含相等）。
        /// </summary>
        /// <param name="other">待比较路径。</param>
        public bool IsAncestorOf(PropertyPath other)
        {
            return other != null && _segments.Length < other._segments.Length && IsPrefixOf(other);
        }

        /// <summary>按段序列做结构相等比较。</summary>
        /// <param name="other">待比较路径。</param>
        public bool Equals(PropertyPath? other)
        {
            if (other == null)
            {
                return false;
            }

            if (ReferenceEquals(this, other))
            {
                return true;
            }

            if (other._segments.Length != _segments.Length)
            {
                return false;
            }

            for (int i = 0; i < _segments.Length; i++)
            {
                if (!_segments[i].Equals(other._segments[i]))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>按段序列做结构相等比较。</summary>
        /// <param name="obj">待比较对象。</param>
        public override bool Equals(object? obj)
        {
            return obj is PropertyPath other && Equals(other);
        }

        /// <summary>与 <see cref="Equals(PropertyPath)"/> 一致的哈希值。</summary>
        public override int GetHashCode()
        {
            if (_hashComputed)
            {
                return _hash;
            }

            unchecked
            {
                int hash = 17;
                for (int i = 0; i < _segments.Length; i++)
                {
                    hash = (hash * 31) + _segments[i].GetHashCode();
                }

                _hash = hash;
            }

            _hashComputed = true;
            return _hash;
        }

        /// <summary>返回可回读的稳定路径文本。</summary>
        public override string ToString()
        {
            return PathCodec.Format(_segments);
        }

        /// <summary>解析路径文本。</summary>
        /// <param name="text">路径文本。</param>
        /// <exception cref="FormatException">文本不是合法路径。</exception>
        public static PropertyPath Parse(string text)
        {
            return PathCodec.Parse(text);
        }

        /// <summary>尝试解析路径文本。</summary>
        /// <param name="text">路径文本。</param>
        /// <param name="path">解析出的路径，失败时为 null。</param>
        public static bool TryParse(string text, out PropertyPath? path)
        {
            try
            {
                path = PathCodec.Parse(text);
                return true;
            }
            catch (FormatException)
            {
                path = null;
                return false;
            }
            catch (ArgumentNullException)
            {
                path = null;
                return false;
            }
        }
    }
}
