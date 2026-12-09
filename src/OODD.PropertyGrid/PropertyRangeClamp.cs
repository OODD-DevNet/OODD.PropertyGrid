// [Range] 在非数值类型上的值级钳制。
//
// 为什么放在这里：数值编辑器在提交口就把屏幕与模型一起钳到边界（NumericEditor.Clamp），
// 而 DateTime / DateTimeOffset / TimeSpan 的编辑器只负责"文本长什么样"，
// 描述符里的 Minimum / Maximum（RangeAttribute 给的是 string 或装箱值）从来没人读，
// 于是给这些属性标 [Range] 会被静默忽略。
//
// 落点是网格唯一的写回出口（PropertyGridWidget.ApplyEditorValue），不是模型层：
//   · 编辑器提交、剪贴板粘贴、剪切复位都汇流到那一处，一次覆盖所有写回路径；
//   · 钳的是转换之后的**值对象**，与各编辑器各自的文本格式无关；
//   · 数值刻意不在这里做第二套钳制——它有编辑器那一套，两套口径必然分叉。
//
// 边界形状：RangeAttribute 的类型化构造给的是字符串（如 "2030-12-31"、"01:00:00"），
// 外部契约也可以直接给装箱好的 DateTime / TimeSpan。解析不了就忽略那一侧边界，
// 不猜、不抛——坏配置不该把一次正常的写回变成异常。

using System;
using System.Globalization;
using OODD.PropertyModel;

namespace OODD.PropertyGrid
{
    /// <summary>把写回值钳到描述符给出的区间（仅日期 / 时长族）。</summary>
    public static class PropertyRangeClamp
    {
        private delegate object? CoerceBoundary(object? raw);

        /// <summary>
        /// 试着把 <paramref name="value"/> 钳到 <paramref name="descriptor"/> 的区间。
        /// </summary>
        /// <param name="descriptor">属性描述符；null 或没给区间时不钳。</param>
        /// <param name="value">已经由转换器转好的值对象。</param>
        /// <param name="clamped">钳制后的值；没发生钳制时原样返回 <paramref name="value"/>。</param>
        /// <returns>是否真的改写了值。值没变一律返回 false（脏值闸门）。</returns>
        public static bool TryClamp(PropertyDescriptor? descriptor, object? value, out object? clamped)
        {
            clamped = value;
            if (descriptor == null || value == null) return false;
            if (descriptor.Minimum == null && descriptor.Maximum == null) return false;

            Type declared = descriptor.ValueType ?? value.GetType();
            Type target = Nullable.GetUnderlyingType(declared) ?? declared;

            CoerceBoundary coerce;
            if (target == typeof(TimeSpan)) coerce = CoerceTimeSpan;
            else if (target == typeof(DateTime)) coerce = CoerceDateTime;
            else if (target == typeof(DateTimeOffset)) coerce = CoerceDateTimeOffset;
            else return false;

            // 比较靠 IComparable.CompareTo(object)：两侧必须是同一运行时类型。
            // 描述符说是日期、值却是别的类型时不做钳制，让模型层按既有路径处理。
            if (value.GetType() != target) return false;

            object? min = coerce(descriptor.Minimum);
            object? max = coerce(descriptor.Maximum);
            if (min == null && max == null) return false;

            // 下界比上界还大是坏配置：钳任何一侧都会造出一个"合法"的错误值，索性不动。
            if (min != null && max != null && ((IComparable)min).CompareTo(max) > 0) return false;

            object bounded = value;
            if (min != null && ((IComparable)bounded).CompareTo(min) < 0) bounded = min;
            if (max != null && ((IComparable)bounded).CompareTo(max) > 0) bounded = max;

            if (object.Equals(bounded, value)) return false;
            clamped = bounded;
            return true;
        }

        private static object? CoerceTimeSpan(object? raw)
        {
            if (raw is TimeSpan span) return span;
            string? text = raw as string;
            TimeSpan parsed;
            if (text != null && TimeSpan.TryParse(text, out parsed)) return parsed;
            return null;
        }

        private static object? CoerceDateTime(object? raw)
        {
            if (raw is DateTime moment) return moment;
            string? text = raw as string;
            DateTime parsed;
            if (text != null && DateTime.TryParse(text, CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out parsed))
            {
                return parsed;
            }

            return null;
        }

        private static object? CoerceDateTimeOffset(object? raw)
        {
            if (raw is DateTimeOffset moment) return moment;
            string? text = raw as string;
            DateTimeOffset parsed;
            if (text != null && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out parsed))
            {
                return parsed;
            }

            return null;
        }
    }
}
