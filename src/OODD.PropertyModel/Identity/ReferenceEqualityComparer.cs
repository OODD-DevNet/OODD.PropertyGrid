using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace OODD.PropertyModel
{
    /// <summary>
    /// 引用相等比较器。netstandard2.0 没有 <c>System.Collections.Generic.ReferenceEqualityComparer</c>，
    /// 这里自己实现一份，四个目标框架共用。
    /// </summary>
    public sealed class ReferenceEqualityComparer : IEqualityComparer<object>
    {
        /// <summary>共享实例。</summary>
        public static ReferenceEqualityComparer Instance { get; } = new ReferenceEqualityComparer();

        /// <summary>按引用比较。</summary>
        /// <param name="x">左值。</param>
        /// <param name="y">右值。</param>
        public new bool Equals(object? x, object? y)
        {
            return ReferenceEquals(x, y);
        }

        /// <summary>取引用哈希。</summary>
        /// <param name="obj">对象。</param>
        public int GetHashCode(object obj)
        {
            return RuntimeHelpers.GetHashCode(obj);
        }
    }
}
