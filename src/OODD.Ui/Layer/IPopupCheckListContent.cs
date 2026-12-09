// 可勾选的弹层内容（flags 多选用）。
//
// 为什么要另立一个契约，而不是把 IPopupContent 改宽：
//   IPopupContent 的语义是**单选**——Items 是候选文本、SelectedIndex 是唯一下标、
//   SelectItem 是"选中这一项，然后收层"。flags 要的是"多位同时勾着"，
//   这两件事在同一个契约里表达不了：
//     · 勾一个位不能覆盖别的位（写入语义）；
//     · 勾完一位弹层还开着，用户接着勾下一位（交互语义）。
//   把它们塞进一个接口，结果就是"返回值到底是成功还是保持打开"这种二义性，
//   而二义性的契约每加一个实现就多一份错法。
//
// 一条不能错的纪律：**勾选态是内容自己的事实，不是宿主的**。
// 宿主只负责把"点了第几项"报回来；勾没勾、勾完要不要关、要不要重画，
// 都由内核这一侧说了算。宿主自己再维护一份勾选表，就有两份真相。

using System;

namespace OODD.Ui.Layer
{
    /// <summary>可勾选的弹层内容。</summary>
    public interface IPopupCheckListContent : IPopupContent
    {
        /// <summary>某一项当前是不是勾上了。</summary>
        /// <param name="index">候选项下标（0 起）。</param>
        /// <returns>勾上了 true；下标越界或这一项不可勾选时 false。</returns>
        bool IsItemChecked(int index);

        /// <summary>
        /// 切换某一项的勾选态。**不是**"把值整份替换成这一项"——
        /// flags 的位是叠上去的，勾一位不动别的位。
        /// </summary>
        /// <param name="index">候选项下标（0 起）。</param>
        /// <returns>切换成功 true；下标越界或不可用时 false。</returns>
        bool ToggleItem(int index);

        /// <summary>
        /// 勾选之后弹层要不要继续开着。
        /// true = 保持打开（flags 多选）；false = 选完即收（普通单选）。
        /// </summary>
        bool KeepOpenAfterSelect { get; }

        /// <summary>
        /// 勾选态变了。宿主靠它重画弹层——勾选态变了却不重画，
        /// 用户看到的就是一份过期的勾选标记，那是假信息。
        /// </summary>
        event Action? StateChanged;
    }
}
