// 候选值契约：让宿主能给某条路径提供有限个候选值。
//
// 属性模型层只认"路径 + 描述符 + 值"，没有"候选值"这一说；
// 而下拉编辑器要的就是"这一格只有这几个值"。
// 所以这条契约定义在网格本体里，由宿主实现、由网格读取：
// 根对象实现了它，网格就把对应路径的值格装配成下拉。
//
// 没实现这条契约的模型不受影响：那一格按普通文本格处理。

using System.Collections.Generic;
using OODD.PropertyModel;

namespace OODD.PropertyGrid
{
    /// <summary>为某些路径提供候选值的根对象契约。</summary>
    public interface IPropertyCandidateSource
    {
        /// <summary>取某条路径上的候选值。返回空表示这一格没有候选。</summary>
        /// <param name="path">路径。</param>
        IReadOnlyList<string>? GetCandidates(PropertyPath path);
    }
}
