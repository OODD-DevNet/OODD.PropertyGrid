// WinUI 3 宿主适配 · 重量层弹层契约（纯逻辑侧）。
//
// 为什么把弹层窗口抽象成接口：
//   WinUI 那一侧它是一个真正的顶层 Window（WinUiPopupLayer），要 UI 线程、要 WindowsAppSDK
//   运行时才建得起来——无头测试一次都跑不动。而"弹层被要求显示/隐藏了几次、
//   摆在了哪儿、选中一项之后到底有没有写回并收起"这三件事全是**换算与记账**，
//   与窗口本身无关。所以把窗口收成接口，真实实现交给 B 层，测试换成记账的假实现。
//
// 一条纪律写在契约上而不是写在注释里：**Activate 不许被适配层调用**。
//   弹层一抢焦点，主表面的键盘通道就断了（探针 FINDINGS 记过同款表现：
//   "下拉一开就再也打不了字"）。把它留在契约里，是为了让"抢焦点"
//   在无头测试里可被记账、可被证伪，而不是靠人记得别调。
//
// 这一层在 netstandard2.0 上，所以接口里不许出现 Window / PointInt32 / SizeInt32 之类
// 的框架类型——几何一律用 SkiaSharp 的 SKRectI（设备像素，与内核 UiRects 同一口径）。
//
// 本文件按 netstandard2.0 的 API 面编写。

using System;
using System.Collections.Generic;
using SkiaSharp;

namespace OODD.Ui.Hosts.WinUi
{
    /// <summary>重量层弹层窗口。真实实现是独立顶层窗；测试里换成记账的假实现。</summary>
    public interface IWinUiPopupWindow
    {
        /// <summary>
        /// 用户在窗口里点中了第 index 行（0 起）。
        /// 窗口只报下标，不改模型、不关窗——那是 <see cref="WinUiPopupLayerLogic"/> 交回内核的事。
        /// </summary>
        event Action<int>? ItemPicked;

        /// <summary>
        /// 把弹层摆到屏幕上的某个矩形并显示。坐标与尺寸都是**设备像素**。
        /// </summary>
        /// <param name="screenRect">屏幕上的设备像素矩形（适配层已经加过表面原点）。</param>
        /// <param name="items">候选项。</param>
        /// <param name="selectedIndex">当前选中项下标，-1 表示无选中。</param>
        /// <param name="scale">设备像素 / 逻辑单位。窗口内部按它画内容，只画这一次。</param>
        /// <param name="itemHeight">单项高度（逻辑单位，取自内核编辑器的口径，不是从矩形反推的）。</param>
        void ShowAt(SKRectI screenRect, IReadOnlyList<string> items, int selectedIndex, double scale, float itemHeight);

        /// <summary>隐藏弹层（不销毁：模型下一帧可能又要开）。</summary>
        void Hide();

        /// <summary>
        /// 重画弹层内容（不挪位置、不改尺寸）。
        ///
        /// 为什么需要它：flags 勾一位之后弹层还开着，勾选标记变了，
        /// 不重画用户看到的就是旧标记。候选项文本是内核那份**活列表**，
        /// 所以窗口只要重画一遍就会读到新文本。
        /// </summary>
        void InvalidateSurface();

        /// <summary>
        /// 更新键盘高亮行。方向键挪高亮时内容只改自己的高亮、已提交值不动，
        /// 窗口若只重画仍读开层时那份下标，用户就看不到高亮走到哪儿。
        /// </summary>
        void SetHighlightedIndex(int index);

        /// <summary>
        /// 激活弹层（抢焦点）。
        ///
        /// 这一条**只存在于契约里，不许被适配层调用**：
        /// 弹层一抢焦点，主表面的键盘通道就断了。
        /// </summary>
        void Activate();
    }

    /// <summary>自绘表面的原点在屏幕上的位置（设备像素）。</summary>
    public interface IWinUiSurfaceOrigin
    {
        /// <summary>取表面原点的屏幕坐标。</summary>
        /// <param name="screenX">屏幕 x（设备像素）。</param>
        /// <param name="screenY">屏幕 y（设备像素）。</param>
        void GetSurfaceOrigin(out int screenX, out int screenY);
    }
}
