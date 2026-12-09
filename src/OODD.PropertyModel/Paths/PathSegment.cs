using System;

namespace OODD.PropertyModel
{
    /// <summary>
    /// 路径段的种类。属性/字段用 <see cref="Name"/>，列表下标用 <see cref="Index"/>，字典键用 <see cref="Key"/>。
    /// </summary>
    public enum PathSegmentKind
    {
        /// <summary>属性名或字段名。</summary>
        Name = 0,

        /// <summary>列表下标。</summary>
        Index = 1,

        /// <summary>字典键。</summary>
        Key = 2,
    }

    /// <summary>
    /// 路径的一段。段是不可变值类型，携带"名字 / 下标 / 键"三者之一。
    /// </summary>
    /// <remarks>
    /// 段本身不持有父指针，也不持有被寻址对象：路径是唯一的寻址方式，
    /// 任何写回都必须携带完整路径，否则无法撤销也无法定位通知。
    /// </remarks>
    public readonly struct PathSegment : IEquatable<PathSegment>
    {
        private readonly string? _name;
        private readonly int _index;
        private readonly object? _key;

        private PathSegment(PathSegmentKind kind, string? name, int index, object? key)
        {
            Kind = kind;
            _name = name;
            _index = index;
            _key = key;
        }

        /// <summary>段的种类。</summary>
        public PathSegmentKind Kind { get; }

        /// <summary>属性名或字段名。仅当 <see cref="Kind"/> 为 <see cref="PathSegmentKind.Name"/> 时有效。</summary>
        /// <exception cref="InvalidOperationException">段不是名字段。</exception>
        public string Name
        {
            get
            {
                if (Kind != PathSegmentKind.Name)
                {
                    throw new InvalidOperationException("该路径段不是名字段，其 Kind 为 " + Kind + "。");
                }

                return _name ?? string.Empty;
            }
        }

        /// <summary>列表下标。仅当 <see cref="Kind"/> 为 <see cref="PathSegmentKind.Index"/> 时有效。</summary>
        /// <exception cref="InvalidOperationException">段不是下标段。</exception>
        public int Index
        {
            get
            {
                if (Kind != PathSegmentKind.Index)
                {
                    throw new InvalidOperationException("该路径段不是下标段，其 Kind 为 " + Kind + "。");
                }

                return _index;
            }
        }

        /// <summary>字典键。仅当 <see cref="Kind"/> 为 <see cref="PathSegmentKind.Key"/> 时有效。</summary>
        /// <exception cref="InvalidOperationException">段不是键段。</exception>
        public object Key
        {
            get
            {
                if (Kind != PathSegmentKind.Key)
                {
                    throw new InvalidOperationException("该路径段不是键段，其 Kind 为 " + Kind + "。");
                }

                return _key!;
            }
        }

        /// <summary>是否名字段。</summary>
        public bool IsName => Kind == PathSegmentKind.Name;

        /// <summary>是否下标段。</summary>
        public bool IsIndex => Kind == PathSegmentKind.Index;

        /// <summary>是否键段。</summary>
        public bool IsKey => Kind == PathSegmentKind.Key;

        /// <summary>创建名字段。</summary>
        /// <param name="name">属性名或字段名。</param>
        /// <exception cref="ArgumentNullException"><paramref name="name"/> 为 null。</exception>
        public static PathSegment ForName(string name)
        {
            if (name == null)
            {
                throw new ArgumentNullException(nameof(name));
            }

            return new PathSegment(PathSegmentKind.Name, name, 0, null);
        }

        /// <summary>创建下标段。</summary>
        /// <param name="index">列表下标。</param>
        public static PathSegment ForIndex(int index)
        {
            return new PathSegment(PathSegmentKind.Index, null, index, null);
        }

        /// <summary>创建键段。</summary>
        /// <param name="key">字典键，按键自身的相等语义比较。</param>
        /// <exception cref="ArgumentNullException"><paramref name="key"/> 为 null。</exception>
        public static PathSegment ForKey(object key)
        {
            if (key == null)
            {
                throw new ArgumentNullException(nameof(key));
            }

            return new PathSegment(PathSegmentKind.Key, null, 0, key);
        }

        /// <summary>按段种类与载荷比较。</summary>
        /// <param name="other">另一个段。</param>
        public bool Equals(PathSegment other)
        {
            if (Kind != other.Kind)
            {
                return false;
            }

            switch (Kind)
            {
                case PathSegmentKind.Name:
                    return string.Equals(_name, other._name, StringComparison.Ordinal);
                case PathSegmentKind.Index:
                    return _index == other._index;
                default:
                    return Equals(_key, other._key);
            }
        }

        /// <summary>按段种类与载荷比较。</summary>
        /// <param name="obj">待比较对象。</param>
        public override bool Equals(object? obj)
        {
            return obj is PathSegment other && Equals(other);
        }

        /// <summary>与 <see cref="Equals(PathSegment)"/> 一致的哈希值。</summary>
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = (int)Kind * 397;
                switch (Kind)
                {
                    case PathSegmentKind.Name:
                        hash ^= _name == null ? 0 : _name.GetHashCode();
                        break;
                    case PathSegmentKind.Index:
                        hash ^= _index;
                        break;
                    default:
                        hash ^= _key == null ? 0 : _key.GetHashCode();
                        break;
                }

                return hash;
            }
        }

        /// <summary>返回该段的稳定文本形式。</summary>
        public override string ToString()
        {
            return PathCodec.FormatSegment(this);
        }
    }
}
