// 输入层识别"另一个下拉格"的契约。
//
// 命中链在网格里终止于行控件（PropertyGridRowWidget.HitChild 直接 return this），
// 值格编辑器是它的子节点，所以 UiEventHandler 沿父链找 IPopupHostingEditor 永远找不到。
// 弹层开着时点击"另一个下拉格"，输入层需要知道这一击不是点空白：
// 点空白该收层并吃掉这一击（既有契约），点另一个下拉格则应该收掉旧层后继续派发，
// 让用户一次点击就切过去。
//
// 这里只暴露一个布尔，不把编辑器类型漏到输入层：新增会开弹层的编辑器不需要改内核。

namespace OODD.Ui.Editors
{
    /// <summary>
    /// 自己不画弹层、但当前代理着一个可开弹层的编辑器的宿主控件。
    /// </summary>
    public interface IPopupAnchorHost
    {
        /// <summary>当前是否有一个可用（未禁用）的弹层锚点。</summary>
        bool HasPopupAnchor { get; }
    }
}
