// 宿主契约：内核与七条宿主腿之间唯一的接缝。
//
// 纪律：内核只认这里的接口，不认 WPF / Avalonia / MAUI / Eto / WinUI / Uno / WinForms 的任何类型。
// 反过来也一样——宿主腿只允许实现这里的接口，不允许反向依赖内核的具体控件。
// 这条纪律是"七宿主外观与行为完全一致"的唯一保障：差异只能出现在适配层，
// 而适配层被压缩到"表面 + 输入 + 弹层 + 剪贴板"这几件事上。

using System;
using System.Collections.Generic;
using SkiaSharp;

namespace OODD.Ui.Core
{
    /// <summary>宿主光标。内核请求，宿主执行。</summary>
    public enum UiCursor
    {
        Default,
        Text,
        ResizeHorizontal,
        ResizeVertical,
        Hand,
        Wait
    }

    /// <summary>
    /// 宿主提供的绘制目标与回程通道。
    /// 一帧的流程：宿主调 <see cref="UiRoot.Render"/> → 内核从 <see cref="Canvas"/> 取画布 →
    /// 内核绘制 → 内核调 <see cref="Invalidate"/> 把脏矩形交还宿主。
    /// </summary>
    public interface IUiHost
    {
        /// <summary>本帧画布。宿主负责保证在渲染期间有效。</summary>
        SKCanvas Canvas { get; }

        /// <summary>宿主表面的设备像素尺寸。</summary>
        SKSizeI PixelSize { get; }

        /// <summary>
        /// 设备像素 / 逻辑单位（DIP、pt）。
        /// 宿主交给内核的画布**已经**按这个比例缩放过（各腿实测如此：WPF 腿自己 canvas.Scale，
        /// Avalonia 腿由框架把缩放预乘进 CTM），内核绘制时不再缩放。
        /// 内核只在需要设备像素矩形（脏矩形、IME 候选窗定位、弹层定位）时才乘一次它，
        /// 所以"DPI 只换算一次"这条纪律在内核里成立。
        /// </summary>
        float ScaleFactor { get; }

        /// <summary>请求重绘。参数是设备像素矩形；传 <see cref="SKRectI.Empty"/> 表示整面重绘。</summary>
        void Invalidate(SKRectI dirtyPixelRect);

        /// <summary>
        /// 请宿主"安排一次重绘"。与 <see cref="Invalidate"/> 的区别：这一条只负责把一次绘制排入宿主的消息循环，
        /// 不带任何脏区——它是"交互发生后，必须有人去触发那次绘制"的那只手。
        /// 内核在每次请求帧时立刻调它一次（一帧至多一次），宿主据此唤醒自己的绘制回调；
        /// 真正的脏区仍由 <see cref="Invalidate"/> 在帧尾报告。两者配合，交互后画面才不会停在旧帧。
        /// </summary>
        void RequestRepaint();

        /// <summary>设置光标。宿主若不支持可忽略。</summary>
        void SetCursor(UiCursor cursor);

        /// <summary>IME 桥。可空表示该宿主没有输入法能力。</summary>
        ITextInputSource? TextInput { get; }

        /// <summary>重量层宿主。可空表示只能走轻量层（会被裁切，这是已知限制）。</summary>
        IPopupLayerHost? PopupHost { get; }
    }

    /// <summary>
    /// 零拷贝外部内存表面提供者。宿主若能给出外部内存（WriteableBitmap、Bitmap.Scan0、
    /// Image.Scan0 等），内核用它建表面；否则内核自建。
    /// </summary>
    public interface ISurfaceProvider
    {
        /// <summary>返回与 <paramref name="info"/> 匹配、可被内核写入的表面；返回 null 表示不提供。</summary>
        SKSurface? TryCreateSurface(SKImageInfo info);
    }

    /// <summary>
    /// 输入法桥。内核只描述"我要什么"，怎么实现（IMM32 / 隐藏代理 / 平台原生）是宿主的事。
    /// </summary>
    public interface ITextInputSource
    {
        /// <summary>是否处于组合中（拼音未上屏）。</summary>
        bool IsComposing { get; }

        /// <summary>当前组合串（未提交）。</summary>
        string CompositionText { get; }

        /// <summary>请求开始组合。</summary>
        void StartComposition();

        /// <summary>更新组合串。caretOffset 是组合串内的插入符位置。</summary>
        void UpdateComposition(string composing, int caretOffset);

        /// <summary>结束组合。committedText 非空表示要上屏的最终文本。</summary>
        void EndComposition(string? committedText);

        /// <summary>
        /// 告知候选窗应该出现在哪。矩形是**设备像素**——宿主要拿它去定位原生候选窗，
        /// 内核在这里已经乘过一次 DPI，换成别的口径就等于换算两次。
        /// </summary>
        void SetCaretDeviceRect(SKRect deviceRect);
    }

    /// <summary>
    /// 弹出层请求。非空即表示"这一层共享层画不下，宿主该开一块独立表面了"。
    /// 强制轻量层时它恒为 null——共享层自己在主表面里画，于是必然被裁切，这就是负对照。
    /// </summary>
    public struct PopupRequest
    {
        /// <summary>逻辑坐标（96dpi 基准）下的弹出区矩形，相对控件表面。</summary>
        public SKRect LogicalRect;

        /// <summary>设备像素下的同一矩形，供 OS 弹出窗口直接定位。</summary>
        public SKRect DeviceRect;

        /// <summary>候选项。空表示由宿主自行取内容。</summary>
        public IReadOnlyList<string> Items;

        /// <summary>当前选中项下标，-1 表示无选中。</summary>
        public int SelectedIndex;

        /// <summary>
        /// 打开这个下拉的格子下标；没有有效锚点时为 -1。
        /// 宿主拿到它就知道"用户选中的那一项要写回哪一格"，不必从几何反推——
        /// 各宿主反推过一次，等高行下可靠、不等高行就认错。
        /// </summary>
        public int OwnerCellIndex;

        /// <summary>宿主侧内容载荷。内核不解释它。</summary>
        public object? Payload;
    }

    /// <summary>重量层宿主：在宿主窗口之上开独立表面（OS 弹出窗口）。</summary>
    public interface IPopupLayerHost
    {
        /// <summary>
        /// 请求打开重量层。返回 false 表示该宿主不支持或拒绝，此时调用方须降级到轻量层。
        /// </summary>
        bool TryShowPopup(PopupRequest request);

        /// <summary>关闭重量层。无重量层在显示时是无害的。</summary>
        void HidePopup();
    }

    /// <summary>
    /// 剪贴板。宿主可选实现——七个宿主对剪贴板的权限口径不一样（WinForms 最强，
    /// 浏览器/WASM 上根本没有），内核靠"有没有这个接口"决定复制粘贴是不是空操作，
    /// 而不是靠宿主类型判断。
    /// </summary>
    public interface IUiClipboard
    {
        /// <summary>读剪贴板文本。没有文本时返回空串。</summary>
        /// <returns>剪贴板文本。</returns>
        string GetClipboardText();

        /// <summary>写剪贴板文本。</summary>
        /// <param name="text">文本。</param>
        void SetClipboardText(string text);
    }

    /// <summary>可获得焦点的控件。</summary>
    public interface IUiFocusable    {
        /// <summary>是否可获焦。为 false 的控件不参与 Tab 序。</summary>
        bool CanFocus { get; }

        /// <summary>获得焦点。</summary>
        void FocusIn();

        /// <summary>失去焦点。此处应当提交或回滚未决编辑。</summary>
        void FocusOut();
    }
}
