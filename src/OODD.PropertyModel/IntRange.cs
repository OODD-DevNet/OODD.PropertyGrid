// 区间类型（增量五的消费者之一）：两个 int —— Min / Max，语义上要求 Min ≤ Max。
// 放在属性模型库里，便于样例模型与产品层的 PropertyValueConverter 共同引用，
// 而样例不反向依赖属性网格本体。

using System;

namespace OODD.PropertyModel
{
    /// <summary>整数区间 [Min, Max]。</summary>
    public struct IntRange : IEquatable<IntRange>
    {
        public int Min;
        public int Max;

        public IntRange(int min, int max) { Min = min; Max = max; }

        public bool Equals(IntRange other) { return Min == other.Min && Max == other.Max; }

        public override bool Equals(object? obj) { return obj is IntRange other && Equals(other); }

        public override int GetHashCode() { return (Min * 31) ^ Max; }

        public override string ToString() { return Min + ", " + Max; }
    }
}
