// 弹层键盘导航契约（可选第二面）。
//
// 为什么是可选接口而不是往 IPopupContent 上加成员：IPopupContent 已有 5 个实现者
// （含 3 个测试假件），往里加 Move/Confirm 等于逼每家都答一份不需要的卷——
// 与 IPopupDismissAware / IPopupWindowedListContent 单开一面的理由同一条。
// 认得这份卷的内容（下拉、字体族窗口化列表）才有键盘路径；
// 不认的（flags 复选表、日历、拾色器）按键原样落回焦点控件，老契约一字不改。
//
// 语义口径（与桌面组合框一致）：
//   · 方向键挪的是**键盘高亮**（HighlightedIndex），不是已提交值——
//     Enter 才确认写值，Esc 收层不写。高亮与已提交行初始重合，挪开即分叉。
//   · Move 的 delta 是行数，钳在 [0, Items.Count-1]；到头没动也算消费
//     （弹层开着时方向键不该漏给焦点导航）。
//
// 消费者：PopupLayerManager.HandleKey（内核统一入口）→ UiEventHandler.OnKeyDown
// 先问弹层再问焦点控件。重量层弹层窗不抢焦点（WS_EX_NOACTIVATE），键盘仍走主表面，
// 所以这一条契约同时覆盖轻量层与 WinForms 重量层，不需要每个宿主各写一遍。

using System.Collections.Generic;

namespace OODD.Ui.Layer
{
    /// <summary>认键盘的弹层内容：方向键挪高亮、回车确认。可选实现。</summary>
    public interface IPopupKeyboardContent
    {
        /// <summary>键盘高亮当前停在全量下标空间的哪一行。</summary>
        int HighlightedIndex { get; }

        /// <summary>
        /// 移动键盘高亮。<paramref name="delta"/> 是行数（Up=-1 / Down=+1 / Home=-行数 / End=+行数），
        /// 结果钳在 [0, Items.Count-1]。返回 false 只在空列表没得挪时出现；到头没动仍是 true。
        /// </summary>
        bool Move(int delta);

        /// <summary>确认当前高亮行（写成值）。返回 false 表示没有可确认的行。</summary>
        bool Confirm();
    }
}
