// 二维向量（增量五里"向量"那一项的落点）。
//
// 为什么自带一个而不借 System.Numerics.Vector2：
//   · net461/net462/netstandard2.0 上 System.Numerics.Vectors 要额外引包，
//     项目硬约束是"不新增 NuGet 包而不报告"；
//   · System.Numerics.Vector2 是 float 且带 SIMD 语义，而属性网格里的分量
//     与 PointF 一样要按不变文化往返文本，double 更不容易在格式串上丢精度。
// 与 IntRange 一样放在属性模型层：样例模型与 PropertyValueConverter 都能引用，
// 样例不必反向依赖属性网格本体。

using System;
using System.Globalization;

namespace OODD.PropertyModel
{
    /// <summary>二维向量：X / Y 两个双精度分量。</summary>
    public struct Vector2D : IEquatable<Vector2D>
    {
        /// <summary>X 分量。</summary>
        public double X;

        /// <summary>Y 分量。</summary>
        public double Y;

        /// <summary>构造向量。</summary>
        /// <param name="x">X 分量。</param>
        /// <param name="y">Y 分量。</param>
        public Vector2D(double x, double y) { X = x; Y = y; }

        /// <inheritdoc />
        public bool Equals(Vector2D other)
        {
            return X.Equals(other.X) && Y.Equals(other.Y);
        }

        /// <inheritdoc />
        public override bool Equals(object? obj)
        {
            return obj is Vector2D other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            return X.GetHashCode() * 31 ^ Y.GetHashCode();
        }

        /// <summary>与转换器同口径的显示文本："x, y"（不变文化）。</summary>
        /// <returns>逗号分隔的两个分量。</returns>
        public override string ToString()
        {
            return X.ToString(CultureInfo.InvariantCulture) + ", " + Y.ToString(CultureInfo.InvariantCulture);
        }
    }
}
