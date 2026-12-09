// 单位特性。给数值属性标上单位（如 "kW"、"px"、"ms"），数值编辑器据此在值右侧画弱化后缀。
//
// 只描述"显示成什么样"，不参与写回：模型里存的仍然是纯数值，单位只是给用户看的提示。

using System;

namespace OODD.PropertyModel
{
    /// <summary>给属性标注单位后缀（如 "kW"、"px"）。</summary>
    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false, Inherited = true)]
    public sealed class UnitAttribute : Attribute
    {
        /// <summary>单位后缀文本。</summary>
        public string Unit { get; }

        /// <summary>构造特性。</summary>
        /// <param name="unit">单位后缀，例如 "kW"。</param>
        public UnitAttribute(string unit)
        {
            Unit = unit ?? string.Empty;
        }
    }
}
