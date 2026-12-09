// 纯逻辑层：内核 ↔ WinForms 的接线。
//
// 这一层**不出现任何框架类型**（System.Windows.Forms / System.Drawing 都不许出现），
// 所以它能被无头测试直接调用：不需要窗口、不需要消息循环、不需要 STA 线程。
// 分界线不是靠约定，是靠编译器：这一层编在 netstandard2.0 上，
// 而 System.Windows.Forms 只在 net8.0-windows 上存在——引用不了就是引用不了。
//
// 坐标口径（与内核基座一致，全工程只在这里乘除一次）：
//   · 内核一律用逻辑单位（96dpi 基准）绘制；
//   · 宿主交给基座的画布**没有**预乘缩放，基座替它乘一次（CanvasPreScaled 保持 false）；
//   · 宿主给的指针坐标必须是逻辑坐标（DIP/pt），本层不再换算；
//   · 设备像素矩形（脏区、IME 候选窗位置、弹层位置）由内核产出，本层不再换算。

using System;
using SkiaSharp;
using OODD.PropertyGrid;
using OODD.PropertyModel;
using OODD.Ui.Core;
using OODD.Ui.Editors;
using OODD.Ui.Hosting;
using OODD.Ui.Input;
using OODD.Ui.Layer;

namespace OODD.Ui.Hosts.WinForms
{
    /// <summary>
    /// WinForms 宿主的纯逻辑接线层。
    ///
    /// 它做四件事：把属性网格挂进内核控件树、把宿主事件翻成归一化输入、
    /// 把内核的请求交给宿主出口、维持焦点与组合状态。
    /// 它**不做**：建窗口、读 DPI、搬剪贴板、开顶层窗——那些都在框架壳层。
    ///
    /// 生命周期：谁建的网格谁收。用 <see cref="WinFormsPropertyGridHost(object)"/>
    /// 这类构造函数时网格由本类创建，于是 <see cref="Dispose"/> 把它一起释放；
    /// 用 <see cref="WinFormsPropertyGridHost(PropertyGridWidget)"/> 传入现成网格时，
    /// 本类同样在 Dispose 时释放它——调用方交出来的就是所有权。
    /// </summary>
    public sealed class WinFormsPropertyGridHost : UiHostBase, IUiPathPickerService, IDisposable
    {
        private bool _disposed;

        /// <summary>
        /// 真正的对话框处理函数，由框架壳层（net8.0-windows）注入。
        /// 本层编在 netstandard2.0 上，不许出现 System.Windows.Forms 类型——
        /// 所以这里只挂一个委托，对话框留在壳层 new。
        /// </summary>
        public Func<UiPathPickerRequest, string?>? PathPickerHandler { get; set; }

        /// <summary>壳层没注入处理函数时明确报「不能挑」，PathEditor 因此不画按钮。</summary>
        public bool CanPick
        {
            get { return PathPickerHandler != null; }
        }

        /// <summary>把选择请求转交给壳层。没有壳层时返回 null（等同用户取消）。</summary>
        /// <param name="request">请求。</param>
        /// <returns>选中的路径或 null。</returns>
        public string? Pick(UiPathPickerRequest request)
        {
            Func<UiPathPickerRequest, string?>? handler = PathPickerHandler;
            return handler == null ? null : handler(request);
        }

        /// <summary>构造宿主并把网格挂进内核控件树。</summary>
        /// <param name="grid">要承载的属性网格。</param>
        public WinFormsPropertyGridHost(PropertyGridWidget grid)
        {
            Grid = grid ?? throw new ArgumentNullException(nameof(grid));
            Root.Root.Add(Grid);
        }

        /// <summary>构造宿主：被描述的对象由它派生属性行。</summary>
        /// <param name="modelRoot">被描述的对象。</param>
        public WinFormsPropertyGridHost(object modelRoot)
            : this(new PropertyModelSession(modelRoot))
        {
        }

        /// <summary>构造宿主：使用已有的属性模型会话。</summary>
        /// <param name="session">属性模型会话。</param>
        public WinFormsPropertyGridHost(PropertyModelSession session)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            Grid = new PropertyGridWidget(session);
            Root.Root.Add(Grid);
        }

        /// <summary>被承载的属性网格。</summary>
        public PropertyGridWidget Grid { get; }

        // ---------- 宿主事件出口（框架壳订阅） ----------

        /// <summary>请求重绘。参数是设备像素脏区；全零表示整面重绘。</summary>
        public Action<SKRectI>? InvalidateRequested { get; set; }

        /// <summary>请求设置光标。</summary>
        public Action<UiCursor>? CursorRequested { get; set; }

        /// <summary>内核要开一块独立表面（重量层弹层）。</summary>
        public Action<PopupRequest>? PopupRequested { get; set; }

        /// <summary>内核要求收起重量层弹层。</summary>
        public Action? PopupClosed { get; set; }

        /// <summary>插入符位置（IME 候选窗锚点）。设备像素，相对表面。</summary>
        public Action<SKRect>? CaretRectRequested { get; set; }

        /// <summary>读剪贴板文本。</summary>
        public Func<string>? ClipboardGet { get; set; }

        /// <summary>写剪贴板文本。</summary>
        public Action<string>? ClipboardSet { get; set; }

        /// <summary>组合状态变化。true = 进入组合，false = 结束。</summary>
        public Action<bool>? CompositionStateChanged { get; set; }

        /// <summary>
        /// 重量层弹层的实现。返回 true 表示真的开出了一块独立表面，
        /// false 表示宿主开不了（内核自动降级到轻量层，轻量层会被父容器裁切）。
        /// </summary>
        public Func<PopupRequest, bool>? HeavyPopupProvider { get; set; }

        // ---------- 渲染 ----------

        /// <summary>
        /// 渲染一帧到宿主给的画布。画布是**设备像素**且没有预乘缩放，
        /// 基座会替本层乘一次 ScaleFactor。
        /// </summary>
        /// <param name="canvas">设备像素画布。</param>
        /// <param name="deviceWidth">设备像素宽。</param>
        /// <param name="deviceHeight">设备像素高。</param>
        /// <param name="scale">设备像素 / 逻辑单位。</param>
        public void RenderTo(SKCanvas canvas, int deviceWidth, int deviceHeight, float scale)
        {
            if (canvas == null) throw new ArgumentNullException(nameof(canvas));
            RenderFrame(canvas, new SKSizeI(deviceWidth, deviceHeight), scale);
            SyncPopupAnchors();
        }

        // ---------- 指针（逻辑坐标） ----------

        /// <summary>指针按下。坐标是逻辑坐标（DIP/pt）。</summary>
        /// <param name="x">逻辑 x。</param>
        /// <param name="y">逻辑 y。</param>
        /// <param name="button">按键。</param>
        public void PointerDown(float x, float y, PointerButton button)
        {
            SyncPopupAnchors();
            Root.OnPointerDown(new PointerPoint(x, y, EffectiveDpi, button));
        }

        /// <summary>指针移动。坐标是逻辑坐标（DIP/pt）。</summary>
        /// <param name="x">逻辑 x。</param>
        /// <param name="y">逻辑 y。</param>
        public void PointerMove(float x, float y)
        {
            Root.OnPointerMove(new PointerPoint(x, y, EffectiveDpi, PointerButton.None));
        }

        /// <summary>指针抬起。坐标是逻辑坐标（DIP/pt）。</summary>
        /// <param name="x">逻辑 x。</param>
        /// <param name="y">逻辑 y。</param>
        public void PointerUp(float x, float y)
        {
            Root.OnPointerUp(new PointerPoint(x, y, EffectiveDpi, PointerButton.None));
        }

        /// <summary>滚轮。delta 为正表示向上滚。</summary>
        /// <param name="x">逻辑 x。</param>
        /// <param name="y">逻辑 y。</param>
        /// <param name="delta">滚动量。</param>
        public void Wheel(float x, float y, float delta)
        {
            Root.OnPointerWheel(new PointerPoint(x, y, EffectiveDpi, PointerButton.None), delta);
        }

        // ---------- 键盘 ----------

        /// <summary>
        /// 按键按下。行为与基座一致（基座把归一化按键交给内核），
        /// 这里显式重写一遍，是为了让本层的公开 API 面自洽——规格要求这一层
        /// 暴露 KeyDown/KeyUp。基座的方法不是虚方法，所以只能 new。
        /// </summary>
        /// <param name="key">归一化按键。</param>
        public new void KeyDown(KeyInfo key)
        {
            Root.OnKeyDown(key);
        }

        /// <summary>按键抬起。行为与基座一致，显式重写是为了 API 面自洽。</summary>
        /// <param name="key">归一化按键。</param>
        public new void KeyUp(KeyInfo key)
        {
            Root.OnKeyUp(key);
        }

        // ---------- 输入法 ----------

        /// <summary>
        /// 直接输入的正文（英文、数字、符号，或输入法已提交后的成品串）。
        /// 这一路**不进入组合态**。
        /// </summary>
        /// <param name="text">正文。</param>
        public void ImeText(string text)
        {
            ReportTextInput(text);
        }

        /// <summary>
        /// 组合串变化（拼音未上屏）。
        ///
        /// 注意：基座的 <c>ReportComposition</c> 会把插入符偏移丢掉
        /// （src/OODD.Ui/Hosting/UiHostBase.cs:308 固定用 start=0、length=串长），
        /// 七个宿主都一样，这里保持一致，不在宿主侧另立一套口径。
        /// </summary>
        /// <param name="composing">组合串。</param>
        /// <param name="caretOffset">组合串内的插入符位置。</param>
        public void ImeComposition(string composing, int caretOffset)
        {
            ReportComposition(composing, caretOffset);
        }

        /// <summary>组合上屏。</summary>
        /// <param name="text">上屏文本。</param>
        public void ImeCommit(string text)
        {
            ReportCompositionCompleted(text);
        }

        // ---------- 焦点 ----------

        /// <summary>把内核焦点交给属性网格。</summary>
        public void FocusGrid()
        {
            Root.SetFocus(Grid);
        }

        /// <summary>清掉内核焦点（同时会结掉未提交的编辑）。</summary>
        public void BlurGrid()
        {
            Root.SetFocus(null);
        }

        // ---------- 弹层 ----------

        /// <summary>
        /// 请求打开一块重量层弹层。框架壳在这里把请求变成真正的顶层窗口。
        /// 返回 false 表示开不了（内核降级到轻量层）。
        /// </summary>
        /// <param name="request">弹层请求。</param>
        /// <returns>是否开成了。</returns>
        public bool TryOpenPopup(PopupRequest request)
        {
            Func<PopupRequest, bool>? provider = HeavyPopupProvider;
            if (provider == null) return false;
            return provider(request);
        }

        /// <summary>
        /// 关闭弹层：内核侧与宿主侧一起收。
        ///
        /// 只收宿主那一侧是不够的——内核的弹层状态还挂在管理器上，
        /// 下一次点击会被它当成"点在弹层里"吃掉，症状是选完一项之后第一下点空。
        /// </summary>
        public void ClosePopup()
        {
            Events.Popups.Close();
        }

        /// <summary>
        /// 重量层里选中一项之后的收层。
        ///
        /// 与 <see cref="ClosePopup"/> 的区别：内容声明"勾完保持打开"（flags 复选）时，
        /// 这里**不收**，返回 false。收不收由内核决定，宿主不自己判断——
        /// 两边各判断一次，迟早会对不上。
        /// </summary>
        /// <returns>弹层已经收掉时 true；保持打开时 false。</returns>
        public bool ClosePopupAfterSelect()
        {
            return Events.Popups.CloseAfterSelect();
        }

        /// <summary>
        /// 重量层里选中一项。宿主那张列表被点中时走这里，
        /// 写回仍由内核完成（走编辑器的写回事件），宿主不直接改模型。
        /// </summary>
        /// <param name="index">候选项下标。</param>
        /// <returns>是否选上了。</returns>
        public bool SelectPopupItem(int index)
        {
            IPopupContent? content = Events.Popups.Content;
            if (content == null) return false;
            return content.SelectItem(index);
        }

        /// <summary>
        /// 重量层弹层里点了一下。入参是**窗口客户区逻辑坐标**，原点对齐弹层左上角
        /// （设备像素 → 逻辑的那一次除法在框架壳层做，本层不换算）。
        ///
        /// 网格内容（拾色器调色板）一行多格，「按 y 除行高算下标」那套会把列丢掉、行也算错，
        /// 所以交给内核 <see cref="PopupLayerManager.SelectAt"/> 做二维命中（它委派
        /// <see cref="IPopupGridContent.SelectAtPoint"/>，命中即选色收层）。竖直列表仍走老口径。
        /// 写回都由内核完成，宿主不直接改模型。
        /// </summary>
        /// <param name="logicalLocalX">窗口客户区逻辑 X（原点在弹层左上角）。</param>
        /// <param name="logicalLocalY">窗口客户区逻辑 Y（原点在弹层左上角）。</param>
        /// <returns>是否选上了。</returns>
        public bool SelectPopupAt(float logicalLocalX, float logicalLocalY)
        {
            IPopupContent? content = Events.Popups.Content;
            if (content == null) return false;

            if (content is IPopupGridContent)
            {
                SKRect sb = content.SurfaceBounds;
                return Events.Popups.SelectAt(new SKPoint(sb.Left + logicalLocalX, sb.Top + logicalLocalY));
            }

            // 窗口化列表（字体族）：可见窗口的第 row 行对应 Items[FirstVisible + row]，
            // 走内容自己的命中映射；下面"按 y 除行高"的全量下标数学会把滚动后的
            // 窗口首行当成 Items[0]——差一格就是选错一个族。
            var windowed = content as IPopupWindowedListContent;
            if (windowed != null)
            {
                SKRect sb = content.SurfaceBounds;
                bool picked = windowed.SelectVisibleAt(new SKPoint(sb.Left + logicalLocalX, sb.Top + logicalLocalY));
                if (picked) ClosePopupAfterSelect();
                return picked;
            }

            float itemHeight = content.ItemHeight;
            if (itemHeight <= 0f) return false;
            int index = (int)(logicalLocalY / itemHeight);
            if (index < 0 || index >= content.Items.Count) return false;
            if (!SelectPopupItem(index)) return false;
            ClosePopupAfterSelect();
            return true;
        }

        /// <summary>
        /// 重量层弹层里的滚轮。窗口化列表（字体族）滚动自己的可见窗口，返回 true；
        /// 其余内容不认滚轮，返回 false——滚轮落在弹层窗上本就没有"关层"语义，
        /// 宿主不额外处置。滚动量原样传（±120 一档，内核内部除回来）。
        /// </summary>
        /// <param name="delta">滚轮增量（Win32 口径，±120 一档）。</param>
        /// <returns>是否被弹层消费了。</returns>
        public bool SelectPopupWheel(float delta)
        {
            IPopupContent? content = Events.Popups.Content;
            if (content == null) return false;
            return Events.Popups.WheelScroll(delta);
        }

        // ---------- 生命周期 ----------

        /// <summary>
        /// 释放宿主与网格持有的原生资源。
        /// 基座的 Dispose 不是虚方法，这里用 new 遮住它，好把网格一起收
        /// （网格持有行、编辑器与常驻画笔，基座不管这些）。
        /// </summary>
        public new void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Grid.Dispose();
            base.Dispose();
        }

        // ---------- 基座钩子 ----------

        /// <summary>
        /// 本腿支持重量层：弹层开成一块无边框顶层窗，不受父容器裁切。
        /// 真正开不开得成由 <see cref="HeavyPopupProvider"/> 说了算——
        /// 壳层没接上它时这里返回 true 也无害，内核照样降级到轻量层。
        /// </summary>
        protected override bool SupportsHeavyPopup
        {
            get { return true; }
        }

        /// <inheritdoc />
        protected override void OnInvalidate(SKRectI dirtyPixelRect)
        {
            Action<SKRectI>? sink = InvalidateRequested;
            if (sink != null) sink(dirtyPixelRect);
        }

        /// <inheritdoc />
        protected override void OnSetCursor(UiCursor cursor)
        {
            Action<UiCursor>? sink = CursorRequested;
            if (sink != null) sink(cursor);
        }

        /// <inheritdoc />
        protected override bool OnShowPopup(PopupRequest request)
        {
            Action<PopupRequest>? sink = PopupRequested;
            if (sink != null) sink(request);
            return TryOpenPopup(request);
        }

        /// <inheritdoc />
        protected override void OnHidePopup()
        {
            // 弹层窗口由框架壳持有：它只知道要收，不知道内核为什么收
            // （选中一项、点外面、失焦三条路都走这里），所以关窗动作留给壳。
            Action? sink = PopupClosed;
            if (sink != null) sink();
        }

        /// <inheritdoc />
        protected override void OnStartComposition()
        {
            Action<bool>? sink = CompositionStateChanged;
            if (sink != null) sink(true);
        }

        /// <inheritdoc />
        protected override void OnUpdateComposition(string composing, int caretOffset)
        {
            Action<bool>? sink = CompositionStateChanged;
            if (sink != null) sink(true);
        }

        /// <inheritdoc />
        protected override void OnEndComposition(string? committedText)
        {
            Action<bool>? sink = CompositionStateChanged;
            if (sink != null) sink(false);
        }

        /// <inheritdoc />
        protected override void OnCaretDeviceRect(SKRect deviceRect)
        {
            Action<SKRect>? sink = CaretRectRequested;
            if (sink != null) sink(deviceRect);
        }

        /// <inheritdoc />
        protected override string OnClipboardGet()
        {
            Func<string>? getter = ClipboardGet;
            if (getter == null) return string.Empty;
            return getter() ?? string.Empty;
        }

        /// <inheritdoc />
        protected override void OnClipboardSet(string text)
        {
            Action<string>? setter = ClipboardSet;
            if (setter != null) setter(text ?? string.Empty);
        }

        // ---------- 内部 ----------

        /// <summary>内核当前认定的 DPI（96 基准 × 缩放）。</summary>
        private double EffectiveDpi
        {
            get { return 96d * ScaleFactor; }
        }

        /// <summary>
        /// 把每一行下拉编辑器的锚点下标刷成行下标。
        ///
        /// 内核的 <c>PopupRequest.OwnerCellIndex</c> 就靠它：
        /// <c>DropdownEditor.OwnerCellIndex</c> 默认是 -1，而属性网格本体
        /// （src/OODD.PropertyGrid/PropertyGridWidget.cs 的 CreateEditor）
        /// 建编辑器时没有填过它，于是内核发出来的请求里这一项恒为 -1，
        /// 宿主就不知道"用户选的那一项要写回哪一格"。
        /// 这里在宿主侧补上：属性网格一行一格值，行下标就是这一格的锚点。
        ///
        /// 这不是几何反推：值直接取自网格自己的行控件，不做坐标反算。
        /// </summary>
        private void SyncPopupAnchors()
        {
            PropertyGridWidget grid = Grid;
            var window = grid.Window;
            int first = window.FirstMaterializedRow;
            int last = window.LastMaterializedRow;
            for (int i = first; i <= last; i++)
            {
                PropertyGridRowWidget? row = grid.RowWidgetAt(i);
                if (row == null) continue;
                var hosting = row.Editor as IPopupHostingEditor;
                if (hosting != null) hosting.OwnerCellIndex = i;
            }
        }
    }
}
