// Avalonia 宿主适配 · **纯逻辑层**。
//
// 这一层里**不得出现任何 Avalonia 类型**（也没有 WPF / WinForms / WinUI / Uno / MAUI / Eto 的类型）。
// 它只认识内核（OODD.Ui）、属性网格（OODD.PropertyGrid）与 SkiaSharp。
// 于是这一层的 100% 行为可以在"没有窗口、没有 Avalonia 运行时"的情况下被测到——
// 见 tests/OODD.Ui.Hosts.Avalonia.Tests。
//
// 唯一的例外登记在 AvaloniaPropertyGridHost.PathPicker.cs：那一半是同一个类型的另一份源码，
// 专门放"绕不开 Avalonia.Platform.Storage 这个类型名"的路径选择器接线
// （活判据的原料就是窗口上的 provider）。本文件仍然零框架类型，分层断言扫的仍然是本文件——
// 例外的理由与代价写在那一半的头注释里。
//
// 分层理由（能被测试看见的那条分界线）：
//   A 层 = 本文件：内核接线 + 坐标口径 + 事件出口。**没有框架类型**（选择器那半份除外）。
//   B 层 = AvaloniaPropertyGridControl 等：Avalonia 控件，薄薄一层，只做翻译。
//   测试里有一条断言专门守着这条线（见 tests/.../HostLayeringTests.cs）：
//   A 层所在的那几个文件里 grep 不到 "Avalonia." 前缀的框架类型引用。
//
// 坐标口径（全工程只在这一层出现一次换算）：
//   * 内核一律用逻辑单位（96dpi 基准）绘制；
//   * **Avalonia 已经把 RenderScaling 乘进画布矩阵了**（11.3.18 实测：
//     DrawingContextImpl 构造时 _postTransform = CreateScale(dpi/96)，
//     ServerVisualRenderContext 又把视觉的全局矩阵写进 Canvas.Transform，
//     租出来的 SKCanvas 的 CTM 已经是设备像素），
//     所以 CanvasPreScaled 恒为 true，基座**绝不再乘一次**；
//   * 宿主给的指针坐标是逻辑坐标（DIP/pt），这里不再换算、不再除 scale；
//   * 设备像素矩形（脏区、IME 候选窗、弹层位置）由内核产出，
//     宿主摆放时**只在摆放那一处**除一次 scale（见 B 层）。
//
// 线程纪律（这条腿最容易翻车的地方，FINDINGS 第 1 条）：
//   Avalonia 11.3.18 的合成器挂在独立 IRenderLoop 上，ICustomDrawOperation.Render 发生在
//   **渲染线程**；而指针、键盘、计时器全在 UI 线程。
//   内核的渲染会**清空并重建命中表**（行控件、编辑器几何），输入处理又在读同一批数据——
//   在渲染线程里直接对内核开画就是数据竞争。
//   所以本层把"内核渲染只准在 UI 线程发生"做成硬约束：
//   RenderTo 发现自己不在登记的 UI 线程上就直接抛，而不是让它悄悄跑出一个偶发错位的画面。

using System;
using System.Threading;
using SkiaSharp;
using OODD.PropertyGrid;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Editors;
using OODD.Ui.Hosting;
using OODD.Ui.Input;

namespace OODD.Ui.Hosts.Avalonia
{
    /// <summary>
    /// Avalonia 宿主适配的纯逻辑层：把属性网格接到自绘内核上，并把内核的事件翻译成宿主出口。
    /// </summary>
    /// <remarks>
    /// <para>用法（框架壳那一侧）：</para>
    /// <code>
    /// var host = new AvaloniaPropertyGridHost(new PropertyGridWidget(root));
    /// host.InvalidateRequested += rect => control.InvalidateVisual();
    /// host.PopupRequested  += req  => control.OpenPopup(req);
    /// ...
    /// </code>
    /// <para>
    /// 本文件不引用任何 Avalonia 类型，因此可以在没有 Avalonia 运行时的进程里被完整地测。
    /// 唯一的例外在选择器那半份（<c>AvaloniaPropertyGridHost.PathPicker.cs</c>）：
    /// 它带来 <see cref="IUiAsyncPathPickerService"/> 的两个成员与一对注入钩子，
    /// 其中只有 <c>StorageProviderResolver</c> 的类型名绕不开 Avalonia。
    /// </para>
    /// </remarks>
    public sealed partial class AvaloniaPropertyGridHost : UiHostBase, IUiAsyncPathPickerService
    {
        private readonly PropertyGridWidget _grid;
        private readonly int _uiThreadId;

        /// <summary>
        /// 构造宿主并把网格挂进内核根对象。
        /// </summary>
        /// <param name="grid">被承载的属性网格。宿主取得它的所有权（挂进自己的根对象）。</param>
        public AvaloniaPropertyGridHost(PropertyGridWidget grid)
        {
            _grid = grid ?? throw new ArgumentNullException(nameof(grid));

            // 登记 UI 线程。Avalonia 的控件必须在 UI 线程上构造，所以这一行就是 UI 线程。
            _uiThreadId = Thread.CurrentThread.ManagedThreadId;

            Root.Root.Add(_grid);
        }

        /// <summary>被承载的属性网格。</summary>
        public PropertyGridWidget Grid
        {
            get { return _grid; }
        }

        /// <summary>
        /// 宿主的画布是否已经把缩放预乘进 CTM。
        /// </summary>
        /// <remarks>
        /// <para>
        /// Avalonia 腿恒为 <c>true</c>（11.3.18 实测，见文件头）。
        /// 基座的 <see cref="UiHostBase.CanvasPreScaled"/> 是 protected virtual，
        /// C# 不允许在重写时放宽访问修饰符，所以这里保留 protected 重写（**真正驱动内核**的那一份），
        /// 另外用 <see cref="CanvasIsPreScaled"/> 给无头测试一个公开出口。
        /// </para>
        /// </remarks>
        protected override bool CanvasPreScaled
        {
            get { return true; }
        }

        /// <summary>
        /// 宿主的画布是否已经把缩放预乘进 CTM（公开出口）。
        /// </summary>
        /// <remarks>
        /// 值直接取自 <see cref="CanvasPreScaled"/>，与内核实际读到的是同一份。
        /// </remarks>
        public bool CanvasIsPreScaled
        {
            get { return CanvasPreScaled; }
        }

        /// <summary>
        /// 登记的 UI 线程 id。内核渲染只允许发生在这一条线程上。
        /// </summary>
        public int UiThreadId
        {
            get { return _uiThreadId; }
        }

        /// <summary>
        /// 最近一次**真正驱动内核渲染**的线程 id。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 内核渲染会清空并重建命中表，所以它必须待在 UI 线程上。
        /// 渲染线程（<c>ICustomDrawOperation.Render</c> 所在的那条）只能重放录好的画面，
        /// 一旦它经由本层回到内核，就是数据竞争。
        /// </para>
        /// <para>
        /// 这个出口是为了让无头测试能**量出**这件事：渲染线程上的调用会被拒，
        /// 于是"最后一次内核渲染发生在哪条线程"始终是 UI 线程。
        /// </para>
        /// </remarks>
        public int LastRenderThreadId { get; private set; }

        // ---------------------------------------------------------------- 渲染

        /// <summary>
        /// 渲染一帧。宿主在自己的绘制回调（UI 线程）里调它。
        /// </summary>
        /// <param name="canvas">本帧画布。</param>
        /// <param name="deviceWidth">表面设备像素宽。</param>
        /// <param name="deviceHeight">表面设备像素高。</param>
        /// <param name="scale">设备像素 / 逻辑单位。</param>
        /// <remarks>
        /// <para>
        /// <paramref name="canvas"/> 的 CTM 是否已经乘过缩放，由 <see cref="CanvasPreScaled"/> 声明。
        /// Avalonia 恒为"已经乘过"，所以基座不会再乘一次。
        /// </para>
        /// <para>
        /// 本方法**只允许在 UI 线程调用**。内核渲染会重建命中表，
        /// 跨线程渲染 = 数据竞争（FINDINGS 第 1 条）。从渲染线程调进来会抛。
        /// </para>
        /// </remarks>
        public void RenderTo(SKCanvas canvas, int deviceWidth, int deviceHeight, float scale)
        {
            if (canvas == null) throw new ArgumentNullException(nameof(canvas));
            EnsureUiThread("RenderTo");
            LastRenderThreadId = Thread.CurrentThread.ManagedThreadId;
            RenderFrame(canvas, new SKSizeI(deviceWidth, deviceHeight), scale);
        }

        // ---------------------------------------------------------------- 指针

        /// <summary>
        /// 指针按下。坐标必须是逻辑坐标（DIP/pt），这里不再换算。
        /// </summary>
        /// <param name="x">逻辑 x。</param>
        /// <param name="y">逻辑 y。</param>
        /// <param name="button">按键。</param>
        public void PointerDown(float x, float y, PointerButton button)
        {
            AnchorPopupToHitRow(x, y);
            Root.OnPointerDown(new PointerPoint(x, y, Dpi, button));
        }

        /// <summary>指针移动。坐标必须是逻辑坐标。</summary>
        /// <param name="x">逻辑 x。</param>
        /// <param name="y">逻辑 y。</param>
        public void PointerMove(float x, float y)
        {
            Root.OnPointerMove(new PointerPoint(x, y, Dpi, PointerButton.None));
        }

        /// <summary>指针抬起。坐标必须是逻辑坐标。</summary>
        /// <param name="x">逻辑 x。</param>
        /// <param name="y">逻辑 y。</param>
        public void PointerUp(float x, float y)
        {
            Root.OnPointerUp(new PointerPoint(x, y, Dpi, PointerButton.None));
        }

        /// <summary>滚轮。delta 为正表示向上滚。</summary>
        /// <param name="x">逻辑 x。</param>
        /// <param name="y">逻辑 y。</param>
        /// <param name="delta">滚动量。</param>
        public void Wheel(float x, float y, float delta)
        {
            Root.OnPointerWheel(new PointerPoint(x, y, Dpi, PointerButton.None), delta);
        }

        // ---------------------------------------------------------------- 键盘

        // 按键按下 / 按键抬起沿用基座的 UiHostBase.KeyDown / UiHostBase.KeyUp：
        // 它们本来就是 public 的（签名 KeyInfo → Root.OnKeyDown/OnKeyUp），
        // 这里再声明一遍只会变成"隐藏基座成员"的警告（CS0108），没有新语义。

        // ---------------------------------------------------------------- 输入法

        /// <summary>直接输入的正文（不经输入法组合：英文、数字、符号）。</summary>
        /// <param name="text">正文。</param>
        public void ImeText(string text)
        {
            ReportTextInput(text);
        }

        /// <summary>组合串变化（拼音未上屏）。</summary>
        /// <param name="composing">组合串。</param>
        /// <param name="caretOffset">组合串内的插入符位置。</param>
        /// <remarks>
        /// 只有落到一个正在打字的格子上，内核才会回调 <see cref="UiHostBase.OnStartComposition"/>
        /// 把"进组合了"报回来。没有编辑目标时报了也没用——候选窗会挂在没有预编辑文本的格子上。
        /// </remarks>
        public void ImeComposition(string composing, int caretOffset)
        {
            ReportComposition(composing, caretOffset);
        }

        /// <summary>组合提交（输入法上屏）。</summary>
        /// <param name="text">上屏文本。</param>
        /// <remarks>
        /// 这一路只把正文交给内核（<see cref="UiHostBase.ReportCompositionCompleted"/>）。
        /// "组合结束了"由内核回调 <see cref="UiHostBase.EndComposition"/> 报回来——
        /// 宿主自己再调一次就是同一件事报两遍，收 preedit 的那段代码会被走两次。
        /// </remarks>
        public void ImeCommit(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            ReportCompositionCompleted(text);
        }

        // ---------------------------------------------------------------- 焦点

        /// <summary>把焦点交给网格。</summary>
        public void FocusGrid()
        {
            Root.SetFocus(_grid);
        }

        /// <summary>把焦点从网格上拿走（并结掉未决的编辑）。</summary>
        public void BlurGrid()
        {
            Root.SetFocus(null);
        }

        // ---------------------------------------------------------------- 弹层

        /// <summary>
        /// 请求宿主开一块独立表面（重量层弹层）。
        /// </summary>
        /// <param name="request">弹层请求。</param>
        /// <returns>宿主是否接下了。</returns>
        public bool TryOpenPopup(PopupRequest request)
        {
            return TryShowPopup(request);
        }

        /// <summary>关闭弹层（内核的弹层状态与宿主的独立表面一起收掉）。</summary>
        public void ClosePopup()
        {
            Events.Popups.Close();
        }

        // ---------------------------------------------------------------- 宿主事件出口

        /// <summary>请求重绘。参数是设备像素脏矩形；全零表示整面重绘。</summary>
        public Action<SKRectI>? InvalidateRequested { get; set; }

        /// <summary>宿主设置光标。</summary>
        public Action<UiCursor>? CursorRequested { get; set; }

        /// <summary>宿主开一块独立表面（重量层弹层）。</summary>
        public Action<PopupRequest>? PopupRequested { get; set; }

        /// <summary>重量层被收掉（内核关闭弹层或宿主自行关闭）。</summary>
        public Action? PopupClosedRequested { get; set; }

        /// <summary>插入符位置（设备像素）。宿主摆放 IME 候选窗时**只在这一处**除一次 scale。</summary>
        public Action<SKRect>? CaretRectRequested { get; set; }

        /// <summary>读剪贴板。</summary>
        public Func<string>? ClipboardGet { get; set; }

        /// <summary>写剪贴板。</summary>
        public Action<string>? ClipboardSet { get; set; }

        /// <summary>组合状态变化：true = 进入组合，false = 组合结束。</summary>
        public Action<bool>? CompositionStateChanged { get; set; }

        // ---------------------------------------------------------------- 基座钩子

        /// <inheritdoc />
        protected override void OnInvalidate(SKRectI dirtyPixelRect)
        {
            InvalidateRequested?.Invoke(dirtyPixelRect);
        }

        /// <inheritdoc />
        protected override void OnSetCursor(UiCursor cursor)
        {
            CursorRequested?.Invoke(cursor);
        }

        /// <inheritdoc />
        protected override bool OnShowPopup(PopupRequest request)
        {
            PopupRequested?.Invoke(request);
            return true;
        }

        /// <inheritdoc />
        protected override void OnHidePopup()
        {
            PopupClosedRequested?.Invoke();
        }

        /// <inheritdoc />
        protected override void OnStartComposition()
        {
            CompositionStateChanged?.Invoke(true);
        }

        /// <inheritdoc />
        protected override void OnUpdateComposition(string composing, int caretOffset)
        {
            CompositionStateChanged?.Invoke(true);
        }

        /// <inheritdoc />
        protected override void OnEndComposition(string? committedText)
        {
            CompositionStateChanged?.Invoke(false);
        }

        /// <inheritdoc />
        protected override void OnCaretDeviceRect(SKRect deviceRect)
        {
            CaretRectRequested?.Invoke(deviceRect);
        }

        /// <inheritdoc />
        protected override string OnClipboardGet()
        {
            Func<string>? get = ClipboardGet;
            if (get == null) return string.Empty;
            return get() ?? string.Empty;
        }

        /// <inheritdoc />
        protected override void OnClipboardSet(string text)
        {
            Action<string>? set = ClipboardSet;
            if (set == null) return;
            set(text ?? string.Empty);
        }

        /// <summary>Avalonia 有独立的 Popup 类型，所以支持重量层弹层。</summary>
        protected override bool SupportsHeavyPopup
        {
            get { return true; }
        }

        // ---------------------------------------------------------------- 内部

        /// <summary>逻辑单位下的 dpi。内核的 PointerPoint.Dpi 只用于"换算只做一次"的自证。</summary>
        private double Dpi
        {
            get { return 96d * (ScaleFactor > 0f ? ScaleFactor : 1f); }
        }

        /// <summary>
        /// 内核渲染只允许在 UI 线程：从渲染线程调进来直接抛。
        /// </summary>
        /// <param name="operation">操作名（进异常消息）。</param>
        private void EnsureUiThread(string operation)
        {
            int current = Thread.CurrentThread.ManagedThreadId;
            if (current == _uiThreadId) return;

            throw new InvalidOperationException(
                operation + " 必须在 UI 线程调用：内核渲染会重建命中表，跨线程触碰就是数据竞争"
                + "（Avalonia 11.3.18 的 ICustomDrawOperation.Render 发生在渲染线程，见 FINDINGS 第 1 条）。"
                + "登记的 UI 线程 = " + _uiThreadId + "，当前线程 = " + current + "。");
        }

        /// <summary>
        /// 弹层锚点补写。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 内核的 <c>PropertyGridWidget.CreateEditor</c> 建下拉编辑器时**没有**把行下标写进
        /// <c>DropdownEditor.OwnerCellIndex</c>，于是经点击打开的下拉弹层请求里
        /// <c>PopupRequest.OwnerCellIndex</c> 恒为 -1——宿主拿不到"用户选的那一项该写回哪一格"。
        /// 这是内核的缺口（见交付报告"内核改动建议"），本适配层在派发指针事件之前补上：
        /// 命中行由**内核自己的命中测试**给出（<see cref="UiEventHandler.HitTest"/>），
        /// 适配层不另算一套几何，也就不存在两套几何漂移的问题。
        /// </para>
        /// </remarks>
        /// <param name="x">逻辑 x。</param>
        /// <param name="y">逻辑 y。</param>
        private void AnchorPopupToHitRow(float x, float y)
        {
            UiWidget? hit = Events.HitTest(new SKPoint(x, y));
            var row = hit as PropertyGridRowWidget;
            if (row == null) return;

            var hosting = row.Editor as IPopupHostingEditor;
            if (hosting == null) return;

            hosting.OwnerCellIndex = row.RowIndex;
        }
    }
}
