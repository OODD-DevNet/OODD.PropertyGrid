// 千分位特性。给数值属性标上"显示时按千分位分组"（如 1234567 → "1,234,567"）。
//
// 只描述"显示成什么样"，不参与写回的语义：模型里存的仍然是纯数值。
// 分组用不变文化的 ','（组分隔）与 '.'（小数点），与数值编辑器其余口径一致。
// 缺省关闭——不标这个特性的属性显示与写回行为一字不变。

using System;

namespace OODD.PropertyModel
{
    /// <summary>给数值属性标注千分位分组显示（如 1234567 显示成 "1,234,567"）。</summary>
    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false, Inherited = true)]
    public sealed class ThousandsSeparatorAttribute : Attribute
    {
        /// <summary>是否启用千分位分组。缺省 true；显式传 false 可覆盖继承来的启用。</summary>
        public bool Enabled { get; }

        /// <summary>构造特性。</summary>
        /// <param name="enabled">是否启用千分位分组，缺省启用。</param>
        public ThousandsSeparatorAttribute(bool enabled = true)
        {
            Enabled = enabled;
        }
    }
}