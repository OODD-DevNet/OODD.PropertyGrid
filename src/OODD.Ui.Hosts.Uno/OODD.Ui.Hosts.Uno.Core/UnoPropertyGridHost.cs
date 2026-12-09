// Uno 宿主适配 · **纯逻辑层**（A 层）。
//
// 这一层里**不得出现任何框架类型**（Microsoft.UI.Xaml / System.Windows /
// SkiaSharp.Views.Windows 一律不许出现）。它只认识内核（OODD.Ui）、
// 属性网格本体（OODD.PropertyGrid）与 SkiaSharp。
// 于是这一层的 100% 行为可以在"没有窗口、没有 Uno 运行时"的情况下被测到——
// 见 tests/OODD.Ui.Hosts.Uno.Tests。
//
// 分层理由（能被测试看见的那条分界线）：
//   A 层 = 本文件 + UnoHostGeometry.cs：内核接线 + 坐标口径 + 事件出口。**没有框架类型**。
//   B 层 = UnoPropertyGridControl 等：Uno 控件，薄薄一层，只做翻译。
//   分界线由**程序集**划出来：A 层在 OODD.Ui.Hosts.Uno.Core（netstandard2.0）里，
//   那个程序集的引用表里没有任何 Uno/WinUI/WPF 程序集——这条由无头测试断言。
//
// 坐标口径（全工程只在这一层出现一次换算）：
//   * 内核一律用逻辑单位（96dpi 基准）绘制；
//   * SKXamlCanvas 在 IgnorePixelScaling=false 时交给我们的是**设备像素**的表面，
//     所以宿主把画布交给基座时**没有**预乘缩放，基座替它乘一次
//     （CanvasPreScaled 恒为 false）；
//   * 宿主给的指针坐标是逻辑坐标（DIP/pt），这里不再换算、不再除 scale；
//   * 设备像素矩形（脏区、IME 候选窗、弹层位置）由内核产出，
//     宿主摆放时**只在摆放那一处**除一次 scale（见 B 层）。
//
// 本文件在 netstandard2.0 的 API 面上编写：不用 record / init / 范围运算符 /
// Span / HashCode / Math.Clamp / string.Contains(char) / Dictionary.TryAdd /
// Enumerable.ToHashSet / StringBuilder.AppendJoin / System.Text.Json / IAsyncEnumerable。

using System;
using SkiaSharp;
using OODD.PropertyGrid;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Editors;
using OODD.Ui.Hosting;
using OODD.Ui.Input;

namespace OODD.Ui.Hosts.Uno
{
    /// <summary>
    /// Uno 宿主适配的纯逻辑层：把属性网格接到自绘内核上，并把内核的事件翻译成宿主出口。
    /// </summary>
    /// <remarks>
    /// <para>用法（框架壳那一侧）：</para>
    /// <code>
    /// var host = new UnoPropertyGridHost(new PropertyGridWidget(root));
    /// host.InvalidateRequested += rect => canvas.Invalidate();
    /// host.PopupRequested  += req  => control.OpenPopup(req);
    /// ...
    /// </code>
    /// <para>
    /// 本类型不引用任何 Uno 类型，因此可以在没有 Uno 运行时的进程里被完整地测。
    /// </para>
    /// <para>
    /// 本类型同时是 <see cref="IUiAsyncPathPickerService"/>：Uno 的原生路径选择器只能异步完成，
    /// 而本层编在 netstandard2.0 写不出 Windows.Storage.Pickers，所以这里只持一个异步委托，
    /// 真选择器留在 B 层（见 <c>UnoPropertyGridControl</c>）。委托为 null 时 CanPick=false ⇒
    /// 网格不画浏览按钮。取舍与判据都在 <see cref="PathPickerHandler"/> 上写清。
    /// </para>
    /// </remarks>
    public sealed class UnoPropertyGridHost : UiHostBase, IUiAsyncPathPickerService
    {
        private readonly PropertyGridWidget _grid;

        /// <summary>
        /// 构造宿主并把网格挂进内核根对象。
        /// </summary>
        /// <param name="grid">被承载的属性网格。宿主取得它的所有权（挂进自己的根对象）。</param>
        public UnoPropertyGridHost(PropertyGridWidget grid)
        {
            _grid = grid ?? throw new ArgumentNullException(nameof(grid));

            Root.Root.Add(_grid);

            // 控件级的重绘请求也走同一条宿主出口（设备像素脏区）。
            // 基座没有替我们接这条线，接上它，脏区就只有一个来源。
            Root.RenderRequested = OnRenderRequested;
        }

        /// <summary>
        /// 构造宿主，并用被描述的对象自建一个属性网格。
        /// </summary>
        /// <param name="root">被描述的根对象。</param>
        public UnoPropertyGridHost(object root)
            : this(new PropertyGridWidget(root))
        {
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
        /// Uno 这条腿恒为 <c>false</c>：SKXamlCanvas 在 <c>IgnorePixelScaling=false</c> 时
        /// 交给我们的是**设备像素**的 SKSurface，缩放由基座在 <c>RenderFrame</c> 里乘一次
        /// （<c>canvas.Scale(ScaleFactor)</c>）。
        /// </para>
        /// <para>
        /// 基座的 <see cref="UiHostBase.CanvasPreScaled"/> 是 protected virtual，
        /// C# 不允许在重写时放宽访问修饰符，所以这里保留 protected 重写（**真正驱动内核**的那一份），
        /// 另外用 <see cref="CanvasIsPreScaled"/> 给无头测试一个公开出口。
        /// </para>
        /// </remarks>
        protected override bool CanvasPreScaled
        {
            get { return false; }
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

        // ---------------------------------------------------------------- 渲染

        /// <summary>
        /// 渲染一帧。宿主在自己的绘制回调里调它。
        /// </summary>
        /// <param name="canvas">本帧画布（设备像素）。</param>
        /// <param name="deviceWidth">表面设备像素宽。</param>
        /// <param name="deviceHeight">表面设备像素高。</param>
        /// <param name="scale">设备像素 / 逻辑单位。</param>
        /// <remarks>
        /// 画布的 CTM 里**没有**预乘缩放（见 <see cref="CanvasPreScaled"/>），
        /// 基座会在渲染前乘一次 scale——全工程只有这一处乘。
        /// </remarks>
        public void RenderTo(SKCanvas canvas, int deviceWidth, int deviceHeight, float scale)
        {
            if (canvas == null) throw new ArgumentNullException(nameof(canvas));
            RenderFrame(canvas, new SKSizeI(deviceWidth, deviceHeight), scale);

            // 这里**不**重算插入符位置。排版完成后插入符的真正落点由内核广播：
            // UiEventHandler.PushCaretToDevice() 在每次指针按下、按键被消费、
            // 正文进入、组合串变化/提交之后都会调一次
            // ITextInputSource.SetCaretDeviceRect，落点是文本引擎整形后的结果。
            // 宿主在帧尾再算一套就是第二份真相（曾经的 UpdateCaretRect），
            // 两份算法迟早漂——症状是候选窗压在已打出的字上，而画面上的光标在别处。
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

        // 按键上下行走基座的 KeyDown / KeyUp（基座里就是 Root.OnKeyDown / OnKeyUp）。
        // 这里不再另开一份：同名同签名的 public 方法会把基座的成员**隐藏**掉，
        // 编译器报 CS0108，而项目要求 0 警告。

        // ---------------------------------------------------------------- 输入法

        /// <summary>直接输入的正文（不经输入法组合：英文、数字、符号）。</summary>
        /// <param name="text">正文。</param>
        /// <remarks>
        /// 这一路**不进入组合态**：组合态只由 <see cref="ImeComposition"/> 打开、
        /// 由 <see cref="ImeCommit"/> 关闭。宿主在"桥关断"的负对照下走的就是这一路。
        /// </remarks>
        public void ImeText(string text)
        {
            ReportTextInput(text);
        }

        /// <summary>组合串变化（拼音未上屏）。</summary>
        /// <param name="composing">组合串。</param>
        /// <param name="caretOffset">组合串内的插入符位置。</param>
        /// <remarks>
        /// 这里**只把串交给内核**，不再自己喊"进组合了"。
        /// "进组合/换组合"由内核决定：组合串落到一个正在打字的格子上时，
        /// <c>UiEventHandler.OnComposition</c> 才回调基座的
        /// <see cref="UiHostBase.OnStartComposition"/> /
        /// <see cref="UiHostBase.OnUpdateComposition"/>，
        /// 那两个钩子已经把 <see cref="CompositionStateChanged"/> 报给宿主了。
        /// 宿主在这一行上再报一遍就是同一件事报两遍（曾经的 double fire）：
        /// 壳层每次响应都会走两次，候选窗重建、代理重复聚焦。
        /// 反过来，没有编辑目标时也不能报——候选窗会挂在一个没有预编辑文本的格子上。
        /// </remarks>
        public void ImeComposition(string composing, int caretOffset)
        {
            ReportComposition(composing, caretOffset);
        }

        /// <summary>组合提交（输入法上屏）。</summary>
        /// <param name="text">上屏文本。</param>
        /// <remarks>
        /// 同 <see cref="ImeComposition"/>：这一路只把上屏正文交给内核
        /// （<see cref="UiHostBase.ReportCompositionCompleted"/>）。
        /// "组合结束了"由内核回调 <see cref="UiHostBase.OnEndComposition"/> 报回来，
        /// 而且它是**无条件**报的（内核对没接住正文的只读格也要收尾组合态），
        /// 所以宿主这里再补一次就是两份。
        /// </remarks>
        public void ImeCommit(string text)
        {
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

        /// <summary>
        /// 插入符位置（设备像素）的唯一宿主出口。
        /// </summary>
        /// <remarks>
        /// 生产者只有一个：内核（<see cref="OnCaretDeviceRect"/> 的直接转发）。
        /// 宿主摆放 IME 候选窗时**只在这一处**除一次 scale——见 B 层
        /// <c>UnoPropertyGridControl.OnCaretRectRequested</c>。
        /// </remarks>
        public Action<SKRect>? CaretRectRequested { get; set; }

        /// <summary>读剪贴板。</summary>
        public Func<string>? ClipboardGet { get; set; }

        /// <summary>写剪贴板。</summary>
        public Action<string>? ClipboardSet { get; set; }

        /// <summary>组合状态变化：true = 进入组合，false = 组合结束。</summary>
        public Action<bool>? CompositionStateChanged { get; set; }

        // ---------------------------------------------------------------- 路径选择器（异步契约）
        //
        // 与 WPF/WinForms 的同步腿同一个形状：A 层编在 netstandard2.0，不许出现
        // Windows.Storage.Pickers 类型，所以只挂一个异步委托，真选择器留在 B 层 new。
        // 差别在两条异步腿特有的语义上：CanPick 是活判据、callback 必须回原线程。

        /// <summary>
        /// 真正的选择器处理函数，由框架壳层注入：入参是请求 + 结果出口，返回"是否成功发起"。
        /// </summary>
        /// <remarks>
        /// <para>
        /// **CanPick 的判据就是这里等不等 null**（活判据，不是"这个类实现了接口"）。
        /// 取证结论（见交付报告）：本腿的 head 是 Uno.WinUI 5.6.99 的 Skia.Wpf 桌面头，
        /// 那上面 FileOpenPicker.PickSingleFileAsync / FolderPicker.PickSingleFolderAsync
        /// **是实现**（无 [NotImplemented]，由 uno.winui.runtime.skia.wpf 里的
        /// FileOpenPickerExtension/FolderPickerExtension 走 win32 原生对话框），
        /// 所以 B 层在真窗口下**应当注入**这份委托（真功能，与同步腿同判据）。
        /// 反过来：一旦某条 head 取证为"挑不了"，正确做法是 B 层压根不注入 ⇒ 委托留 null ⇒
        /// CanPick=false ⇒ 不画按钮，**而不是**注入一个必然抛的委托。画一个点了没反应的按钮
        /// 是本仓明令禁止的假功能。
        /// </para>
        /// </remarks>
        public Func<UiPathPickerRequest, Action<string?>, bool>? PathPickerHandler { get; set; }

        /// <summary>
        /// "把一段工作投回发起线程"的钩子。B 层默认接 Uno 的 DispatcherQueue；
        /// 无头测试注入一份假钩子来验证投递这一跳真的发生。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 为什么要有这一跳：原生选择器的完成续体可能在别的线程上到；编辑器写回后要领一次重绘，
        /// 非 UI 线程调用会撞上"渲染通道内同步失效"（交接文档 14.2）。
        /// 所以 <see cref="BeginPick"/> 交出去的是包过这一层的回调，不是内核那个裸回调。
        /// </para>
        /// <para>
        /// 留 null（默认）时走同线程直调——无头测试若不注入钩子仍能验回调语义；
        /// 要验"投递确实发生"就注入一份记录型的假钩子（见 PathPickerHostTests）。
        /// </para>
        /// </remarks>
        public Action<Action>? UiThreadPost { get; set; }

        /// <inheritdoc />
        public bool CanPick
        {
            get { return PathPickerHandler != null; }
        }

        /// <inheritdoc />
        public bool BeginPick(UiPathPickerRequest request, Action<string?> callback)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            if (callback == null) throw new ArgumentNullException(nameof(callback));

            Func<UiPathPickerRequest, Action<string?>, bool>? handler = PathPickerHandler;

            // 没有壳层委托：不发起、绝不回调（契约"返回 false ⇒ 不得调用 callback"在这一行落实）。
            if (handler == null) return false;

            // 把内核的裸回调包一层"投回 UI 线程"，再交给委托。委托负责恰好调一次，
            // 线程归这一层管——两条职责分开，无头测试才能各自钉住。
            return handler(request, result => PostToUiThread(() => callback(result)));
        }

        /// <summary>把一段工作投回 UI 线程：有钩子走钩子，没钩子同线程直调。</summary>
        private void PostToUiThread(Action action)
        {
            Action<Action>? post = UiThreadPost;
            if (post != null) post(action);
            else action();
        }

        // ---------------------------------------------------------------- 生命周期

        /// <summary>
        /// 释放被承载的属性网格持有的原生资源（行、编辑器、画笔）。
        /// </summary>
        /// <remarks>
        /// 基座的 <see cref="IDisposable.Dispose"/> 只能释放内核根对象（文本引擎、常驻画笔），
        /// 网格自己那份资源要单独放——所以这里给一个具名入口，框架壳的
        /// <c>DisposeHost()</c> 把它和基座的 Dispose 一起调。
        /// </remarks>
        public void DisposeGrid()
        {
            _grid.Dispose();
        }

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
            PopupRequested?.Invoke(CompleteAnchor(request));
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

        /// <summary>
        /// 内核广播的插入符位置（设备像素）——本层关于插入符的**唯一**入口。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 生产者是内核：<c>UiEventHandler.PushCaretToDevice()</c>
        /// （src/OODD.Ui/Input/UiEventHandler.cs）在每次指针按下、按键被焦点控件消费、
        /// 正文进入、组合串变化与组合提交之后，取焦点控件的
        /// <c>IUiCaretRectProvider.CaretLogicalRect</c>（文本编辑器那份是文本引擎
        /// 整形后的真实插入符 x），逐层套视口映射成表面坐标，再乘一次
        /// <c>Host.ScaleFactor</c>，最后调 <c>ITextInputSource.SetCaretDeviceRect</c>
        /// 落回这里。乘除法都只有内核那一次，宿主拿到就是设备像素。
        /// </para>
        /// <para>
        /// 本层曾经另有一份按编辑器几何反推的实现（<c>ComputeCaretDeviceRect</c>），
        /// 它的前提——"内核没有任何产出插入符设备矩形的入口"——是错的：
        /// 那个入口一直在，只是这一腿没接。两份几何并存的后果是同一格候选窗与
        /// 画面光标各走各的，所以整份删掉，这里只做转发。
        /// </para>
        /// <para>
        /// 内核**没有**给的只有两样，本层都不补第二套真相：
        /// ① 焦点直接从外部落到/离开网格时（<see cref="FocusGrid"/> /
        /// <see cref="BlurGrid"/> 走的是 <c>UiRoot.SetFocus</c>，不经过输入处理器，
        /// 所以不会推插入符矩形）——这一刻并没有格子在打字，
        /// 候选窗本来就不该有锚点；
        /// ② 组合串内部的偏移（基座 <c>ReportComposition</c> 固定用
        /// start=0、length=串长，七个宿主同一口径）。
        /// </para>
        /// </remarks>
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

        /// <summary>Uno 有独立的 Popup 视觉层，所以支持重量层弹层。</summary>
        protected override bool SupportsHeavyPopup
        {
            get { return true; }
        }

        // ---------------------------------------------------------------- 内部

        /// <summary>控件级的重绘请求（设备像素脏区）。走同一条宿主出口。</summary>
        /// <param name="dirtyPixelRect">设备像素脏矩形。</param>
        private void OnRenderRequested(SKRectI dirtyPixelRect)
        {
            InvalidateRequested?.Invoke(dirtyPixelRect);
        }

        /// <summary>逻辑单位下的 dpi。内核的 PointerPoint.Dpi 只用于"换算只做一次"的自证。</summary>
        private double Dpi
        {
            get { return 96d * (ScaleFactor > 0f ? ScaleFactor : 1f); }
        }

        /// <summary>
        /// 弹层锚点补写（指针路径）。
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

        /// <summary>
        /// 弹层锚点补写（兜底）：内核给的锚点没有有效值时，用当前激活行补上。
        /// </summary>
        /// <remarks>
        /// 键盘打开下拉（Enter）时没有指针事件，<see cref="AnchorPopupToHitRow"/> 不会被调用；
        /// 这时"当前激活行"就是那一格（内核在派发编辑器事件前先 <c>SetActiveRow</c>），
        /// 所以拿它补锚点是内核自己的状态，不是几何反推。
        /// </remarks>
        /// <param name="request">内核给的弹层请求。</param>
        /// <returns>补好锚点的请求。</returns>
        private PopupRequest CompleteAnchor(PopupRequest request)
        {
            if (request.OwnerCellIndex >= 0) return request;

            int active = _grid.ActiveRowIndex;
            if (active < 0) return request;

            request.OwnerCellIndex = active;
            return request;
        }
    }
}
