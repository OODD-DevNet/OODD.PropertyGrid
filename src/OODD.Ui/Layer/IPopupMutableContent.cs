// 会就地变化的弹层内容（日历翻月用）。
//
// 为什么要另立一个契约，而不是复用 IPopupCheckListContent.StateChanged：
//   StateChanged 的语义是"某一项的勾选态变了"，它挂在复选列表那条契约上，
//   还连带 KeepOpenAfterSelect / IsItemChecked / ToggleItem 一整套勾选语义。
//   日历不是复选列表——它是单选网格（IPopupGridContent），翻月只是把
//   "当前显示哪一个月"这份事实换了，没有任何勾选态。为了借一个事件去实现
//   一整套用不上的勾选成员，就是给假功能开口子。
//
// 这条契约只说一件事：**内容自己变了，宿主请重画**。
//   轻量层每击都 Kick 重绘，本来就会画到新月份；但 WinForms 重量层是一张
//   独立的窗，它只在 ContentChanged 时 Invalidate——翻月不通知它，
//   窗上就停在旧月份，那是一份过期的假信息。所以这条通知有真实消费者，
//   不是只有形状没有下文的 API。
//
// 与 IPopupGridContent 的分工：网格契约管"点落在哪一格"（命中），
// 这条管"内容变了要重画"（通知）。日历两个都要：点日格挑日子（命中、收层），
// 点箭头翻月（通知、不收层）。两件事各走各的契约，互不掺味。

using System;

namespace OODD.Ui.Layer
{
    /// <summary>会就地变化、需要宿主重画的弹层内容。</summary>
    public interface IPopupMutableContent : IPopupContent
    {
        /// <summary>
        /// 内容变了（如日历翻到另一月）。管理器把它转发成
        /// <see cref="PopupLayerManager.ContentChanged"/>，宿主据此重画弹层。
        /// 变化是内容自己的事实，内容不知道宿主是谁——中间这一跳由内核做。
        /// </summary>
        event Action? Changed;
    }
}