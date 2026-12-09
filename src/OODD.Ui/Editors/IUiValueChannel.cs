// 编辑器取值通道。
//
// 为什么要有这条通道：属性网格的刷新路径原先对每种编辑器各写一个分支——
// 文本框一个、复选一个、下拉一个。v1 编辑器清单有二十来种，按类型加分支必然漏，
// 而漏掉的分支表现是"值改了，格子不刷新"，这种缺陷在只读展示上完全看不出来。
//
// 契约只要求两件事：
//   1. 交出当前显示文本；
//   2. 接受外部刷新，把模型里的值重新显示出来（不触发写回事件）。
// 网格那边就只剩一个分支，新增编辑器不必改网格。
//
// 写回路径刻意不变：编辑器仍然只发 Action<string>，由属性模型层的
// PropertyValueConverter 决定这段文本能不能变成目标类型的值。
// 编辑器不负责类型转换——那是模型层的事，编辑器只管"显示"和"收集文本"。

namespace OODD.Ui.Editors
{
    /// <summary>取值通道：显示文本与外部刷新。</summary>
    public interface IUiValueChannel
    {
        /// <summary>当前显示文本。网格用它做复制粘贴与比较。</summary>
        string DisplayText { get; }

        /// <summary>
        /// 外部刷新。把模型里的值重新显示到编辑器上。
        /// 实现方应同时参考原始值（结构化的值比文本更可靠）与显示文本。
        /// 本次刷新不触发写回事件。
        /// </summary>
        /// <param name="value">模型里的值，可能为 null。</param>
        /// <param name="displayText">模型值格式化后的文本。</param>
        void ShowValue(object? value, string displayText);
    }
}
