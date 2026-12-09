// WPF 宿主适配的**纯逻辑层**：内核接线 + 宿主事件出口。
//
// 这一层是七条宿主腿里"跨平台通用的那部分"在 WPF 上的落法：
// 内核根对象、输入路由、IME 桥、弹层请求、剪贴板——全部在这里接好，
// 框架壳层（WpfPropertyGridControl）只剩"怎么把 WPF 的事件翻成这里的调用"。
//
// 两条纪律都是**编译期**兑现的，不是注释里的承诺：
//   1. 本文件在 netstandard2.0 那一档原样编过（见 csproj），
//      于是"只用 netstandard2.0 的 API"这条由编译器把关；
//   2. 本文件**不出现任何框架类型**：没有 System.Windows / PresentationFramework /
//      WindowsBase，也没有 COM Interop 与 System.Drawing.Common。
//      于是"这一层 100% 可无头测"这条由编译器把关。
//
// 坐标口径（全工程只在这一层与 WpfHostGeometry 里出现一次换算）：
//   · 指针坐标一律是逻辑单位（DIP）。WPF 的 e.GetPosition 拿到的本来就是 DIP，
//     进来之后不再乘也不再除——再除一次就是换算两遍，
//     "200% 下点击命中偏下的一格"正是这么来的。
//   · 设备像素矩形（脏区、插入符、弹层）由内核产出，本层只转交，宿主摆放时各除一次 scale。
//   · ScaleFactor 只用来做逻辑↔设备换算，绝不拿去缩放指针坐标。
//
// 插入符这一条特别说明（2026-11 与 WinForms 腿对齐时删掉的东西）：
//   本层**不**算插入符位置。内核在每次指针按下、按键、正文输入、组合串变化之后都会
//   把插入符的设备像素矩形推给宿主（src/OODD.Ui/Input/UiEventHandler.cs 的
//   PushCaretToDevice → UiHostBase.SetCaretDeviceRect → 本层 OnCaretDeviceRect），
//   这里以前另有一份"按焦点格几何反推"的算法，每帧再覆盖一次内核给的值——
//   两份真相的表现在 200% 缩放下最清楚：内核算的落在编辑器的整形宽度上，
//   宿主反推的落在另一套估算上，候选窗与光标各走各的。
//   反推那份已经删除，本层只剩"接住内核给的矩形、转交宿主"这一件事。

using System;
using SkiaSharp;
using OODD.PropertyGrid;
using OODD.PropertyModel;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Editors;
using OODD.Ui.Hosting;
using OODD.Ui.Input;
using OODD.Ui.Layer;

namespace OODD.Ui.Hosts.Wpf
{
    /// <summary>
    /// WPF 宿主适配的纯逻辑层：把属性网格接到自绘内核上，并把内核的请求转成宿主事件。
    /// 这一层不认识 WPF，因此可以在没有窗口、没有消息循环的情况下完整自检。
    /// </summary>
    public sealed class WpfPropertyGridHost : UiHostBase, IUiPathPickerService, IDisposable
    {
        private bool _disposed;
        private bool _lastComposing;

        /// <summary>最近一次内核推下来的插入符矩形（设备像素）。本层不写入别的值。</summary>
        private SKRect _caretDeviceRect = SKRect.Empty;

        /// <summary>构造宿主，被描述的根对象由它派生属性行。</summary>
        /// <param name="root">被描述的对象。</param>
        public WpfPropertyGridHost(object root)
            : this(new PropertyModelSession(root))
        {
        }

        /// <summary>构造宿主，使用已有的属性模型会话。</summary>
        /// <param name="session">属性模型会话。</param>
        public WpfPropertyGridHost(PropertyModelSession session)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            Grid = new PropertyGridWidget(session);
            Root.Root.Add(Grid);
        }

        /// <summary>被承载的属性网格。宿主腿只认它，不认识别的控件类型。</summary>
        public PropertyGridWidget Grid { get; }

        // ---------- 宿主事件出口 ----------
        // 框架壳层订阅这些出口；无头自检也订阅它们，于是"内核到底要了什么"可被断言。

        /// <summary>内核请求重绘。参数是设备像素脏矩形；全零表示整面重绘。</summary>
        public event Action<SKRectI>? InvalidateRequested;

        /// <summary>内核请求设置光标。</summary>
        public event Action<UiCursor>? CursorRequested;

        /// <summary>内核请求打开重量层弹层。宿主据此开一块独立表面。</summary>
        public event Action<PopupRequest>? PopupRequested;

        /// <summary>内核要求收起重量层弹层。</summary>
        public event Action? PopupClosed;

        /// <summary>
        /// 插入符位置（设备像素，相对表面）。宿主据此摆输入法代理/候选窗。
        /// 这个事件只由内核触发（<see cref="OnCaretDeviceRect"/>），
        /// 外加 <see cref="BlurGrid"/> 那一次归零——本层不自己算位置。
        /// </summary>
        public event Action<SKRect>? CaretRectRequested;

        /// <summary>输入法组合态变化。参数为 true 表示进入组合中。</summary>
        public event Action<bool>? CompositionStateChanged;

        /// <summary>读剪贴板的出口。宿主接上真实剪贴板；不接则读出空串。</summary>
        public Func<string>? ClipboardGet { get; set; }

        /// <summary>写剪贴板的出口。</summary>
        public Action<string>? ClipboardSet { get; set; }

        // ---------- 原生路径选择器 ----------
        // 与 WinForms 腿同一个形状：本层编在 netstandard2.0 上，不许出现 WPF 类型，
        // 所以只挂一个委托，Microsoft.Win32 的对话框留在壳层（net8.0-windows）new。

        /// <summary>真正的对话框处理函数，由框架壳层注入。</summary>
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

        // ---------- 绘制 ----------

        /// <summary>
        /// 渲染一帧。宿主在自己的绘制回调里调它。
        /// </summary>
        /// <param name="canvas">本帧画布（设备像素）。</param>
        /// <param name="deviceWidth">表面设备像素宽。</param>
        /// <param name="deviceHeight">表面设备像素高。</param>
        /// <param name="scale">设备像素 / 逻辑单位（DIP）。</param>
        /// <remarks>
        /// 缩放由基座代乘一次（<see cref="UiHostBase.CanvasPreScaled"/> 为 false），
        /// 宿主不要自己再乘一遍。
        /// </remarks>
        public void RenderTo(SKCanvas canvas, int deviceWidth, int deviceHeight, float scale)
        {
            if (canvas == null) throw new ArgumentNullException(nameof(canvas));
            RenderFrame(canvas, new SKSizeI(deviceWidth, deviceHeight), scale);
        }

        // ---------- 指针 ----------

        /// <summary>指针按下。坐标必须是逻辑坐标（DIP）。</summary>
        /// <param name="x">逻辑 x。</param>
        /// <param name="y">逻辑 y。</param>
        /// <param name="button">按键。</param>
        public void PointerDown(float x, float y, PointerButton button)
        {
            PreparePopupAnchor(x, y);
            base.PointerDown(new PointerPoint(x, y, Dpi, button));
        }

        /// <summary>指针移动。坐标必须是逻辑坐标（DIP）。</summary>
        /// <param name="x">逻辑 x。</param>
        /// <param name="y">逻辑 y。</param>
        public void PointerMove(float x, float y)
        {
            base.PointerMove(new PointerPoint(x, y, Dpi, PointerButton.None));
        }

        /// <summary>指针抬起。坐标必须是逻辑坐标（DIP）。</summary>
        /// <param name="x">逻辑 x。</param>
        /// <param name="y">逻辑 y。</param>
        public void PointerUp(float x, float y)
        {
            base.PointerUp(new PointerPoint(x, y, Dpi, PointerButton.None));
        }

        /// <summary>滚轮。delta 为正表示向上滚。</summary>
        /// <param name="x">逻辑 x。</param>
        /// <param name="y">逻辑 y。</param>
        /// <param name="delta">滚动量（WPF 与 Win32 同为 ±120 一档，原样传）。</param>
        public void Wheel(float x, float y, float delta)
        {
            base.PointerWheel(new PointerPoint(x, y, Dpi, PointerButton.None), delta);
        }

        // ---------- 键盘 ----------

        /// <summary>按键按下。</summary>
        /// <param name="key">按键。</param>
        /// <remarks>
        /// 基座已有同名方法，这里显式遮住它：宿主腿对外只暴露
        /// "归一化键盘输入进内核"这一个入口，避免调用点直接摸 <c>Root</c>。
        /// </remarks>
        public new void KeyDown(KeyInfo key)
        {
            base.KeyDown(key);
        }

        /// <summary>按键抬起。</summary>
        /// <param name="key">按键。</param>
        public new void KeyUp(KeyInfo key)
        {
            base.KeyUp(key);
        }

        // ---------- 输入法 ----------

        /// <summary>
        /// 直接进来的正文（英文、数字、符号，或输入法提交后的文本）。
        /// 这一路**不进入组合态**：组合态只由 <see cref="ImeComposition"/> 建立。
        /// </summary>
        /// <param name="text">正文。</param>
        /// <remarks>
        /// 这里不再自己通知组合态：内核消费正文时会走
        /// <c>UiEventHandler.OnTextInput</c> → <c>CloseHostComposition</c> →
        /// <see cref="UiHostBase.EndComposition"/> → <see cref="OnEndComposition"/>，
        /// 通知在那条钩子上发一次就够；再发一次是同一件事说两遍
        /// （而且会在内核没接住这笔输入时把"宿主以为在组合"这件事写进事件流）。
        /// </remarks>
        public void ImeText(string text)
        {
            base.ReportTextInput(text ?? string.Empty);
        }

        /// <summary>组合串变化（拼音未上屏）。</summary>
        /// <param name="composing">组合串。</param>
        /// <param name="caretOffset">组合串内的插入符位置。</param>
        /// <remarks>
        /// 组合态的通知点在基座的 <see cref="OnStartComposition"/> /
        /// <see cref="OnUpdateComposition"/> 钩子上，这里不重复通知。
        /// </remarks>
        public void ImeComposition(string composing, int caretOffset)
        {
            base.ReportComposition(composing ?? string.Empty, caretOffset);
        }

        /// <summary>组合提交（上屏）。</summary>
        /// <param name="text">上屏文本。</param>
        /// <remarks>
        /// 提交路径**只**由基座通知一次：内核的
        /// <c>UiEventHandler.OnCompositionCompleted</c> 无条件调
        /// <c>EndComposition</c>（哪怕没有编辑器接住这笔上屏），
        /// 那条钩子已经让组合态落回 false；这里再通知一次就是两个真相。
        /// </remarks>
        public void ImeCommit(string text)
        {
            base.ReportCompositionCompleted(text ?? string.Empty);
        }

        // ---------- 焦点 ----------

        /// <summary>
        /// 把内核焦点交给网格。
        /// 不在此处算插入符：焦点变了不代表有插入符，插入符只在内核推矩形时才有位置。
        /// </summary>
        public void FocusGrid()
        {
            Root.SetFocus(Grid);
        }

        /// <summary>把内核焦点从网格上拿走（并结掉未提交的编辑）。</summary>
        /// <remarks>
        /// 这里把记住的插入符矩形归零并广播一次，是内核留下的一个空档：
        /// <c>UiEventHandler.PushCaretToDevice</c>（src/OODD.Ui/Input/UiEventHandler.cs:331）
        /// 在"没有插入符"时直接 return，**不会推一个空矩形**给宿主——
        /// 网格的 <c>CaretLogicalRect</c> 在没有格子处于编辑态时正是空矩形。
        /// 于是失焦之后宿主手里的矩形还停在上一格的位置，输入法代理会挂在一个已经不存在的插入符上。
        /// 归零是"把已知状态清掉"，不是另算一份几何：值取 <see cref="SKRect.Empty"/>，
        /// 与内核给的口径同名同义，不构成第二处真相。
        /// </remarks>
        public void BlurGrid()
        {
            Root.SetFocus(null);
            if (_caretDeviceRect != SKRect.Empty)
            {
                _caretDeviceRect = SKRect.Empty;
                CaretRectRequested?.Invoke(_caretDeviceRect);
            }
        }

        // ---------- 弹层 ----------

        /// <summary>
        /// 请求宿主打开重量层弹层。返回宿主是否接下了这次请求。
        /// 没人接（没有订阅者）时返回 false，内核据此降级到轻量层。
        /// </summary>
        /// <param name="request">弹层请求。</param>
        /// <returns>是否开成了。</returns>
        public bool TryOpenPopup(PopupRequest request)
        {
            Action<PopupRequest>? handler = PopupRequested;
            if (handler == null) return false;
            handler(request);
            return true;
        }

        /// <summary>关闭弹层（内核侧与宿主侧一起收）。</summary>
        public void ClosePopup()
        {
            Events.Popups.Close();
        }

        /// <summary>
        /// 重量层里选中一项之后的收层。
        ///
        /// 与 <see cref="ClosePopup"/> 的区别：内容声明"勾完保持打开"（flags 复选）时，
        /// 这里**不收**，返回 false。收不收由内核决定，宿主不自己判断。
        /// </summary>
        /// <returns>弹层已经收掉时 true；保持打开时 false。</returns>
        public bool ClosePopupAfterSelect()
        {
            return Events.Popups.CloseAfterSelect();
        }

        /// <summary>
        /// 重量层里选中一项。宿主画的那张列表被点中时走这里，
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

        // ---------- 插入符 ----------

        /// <summary>
        /// 最近一次由内核推过来的插入符位置（设备像素）。没有插入符时是空矩形。
        /// 值只在 <see cref="OnCaretDeviceRect"/> 与 <see cref="BlurGrid"/> 里改变——
        /// 本层不自己算。
        /// </summary>
        public SKRect CaretDeviceRect
        {
            get { return _caretDeviceRect; }
        }

        // ---------- 生命周期 ----------

        /// <summary>
        /// 释放宿主与网格持有的原生资源。
        /// 说明：基座的 <c>Dispose</c> 不是 virtual，这里用 <c>new</c> 隐藏它，
        /// 好把网格一起释放（网格持有行、编辑器与常驻画笔，基座不管这些）。
        /// 本类型重新声明了 IDisposable，因此 <c>((IDisposable)host).Dispose()</c> 走的也是这一份。
        /// </summary>
        public new void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Grid.Dispose();
            base.Dispose();
        }

        // ---------- 基座钩子 ----------

        /// <summary>WPF 支持重量层：弹层交给 WPF 的 Popup 开，不受父容器裁切。</summary>
        protected override bool SupportsHeavyPopup
        {
            get { return true; }
        }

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
            return TryOpenPopup(request);
        }

        /// <inheritdoc />
        protected override void OnHidePopup()
        {
            PopupClosed?.Invoke();
        }

        /// <inheritdoc />
        protected override void OnStartComposition()
        {
            NotifyCompositionState();
        }

        /// <inheritdoc />
        protected override void OnUpdateComposition(string composing, int caretOffset)
        {
            NotifyCompositionState();
        }

        /// <inheritdoc />
        protected override void OnEndComposition(string? committedText)
        {
            NotifyCompositionState();
        }

        /// <inheritdoc />
        protected override void OnCaretDeviceRect(SKRect deviceRect)
        {
            // 本层唯一的插入符入口：值是内核算好并推下来的（设备像素、相对表面），
            // 这里只转交，不校验、不重算、不再乘除。
            _caretDeviceRect = deviceRect;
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
            if (set != null) set(text ?? string.Empty);
        }

        // ---------- 内部 ----------

        /// <summary>当前 DPI（逻辑像素每英寸）。指针事件用它标注自己的坐标口径。</summary>
        public double Dpi
        {
            get { return ScaleFactor * 96.0; }
        }

        /// <summary>
        /// 把基座那头的组合态翻成一次"变了"通知。
        /// 只在基座钩子（OnStart/OnUpdate/OnEndComposition）里调——
        /// 那三处是内核对"我在组合/我不在组合"的正式表态，宿主的公开出口
        /// CompositionStateChanged 语义就是"变了"，所以去重留在这里，
        /// 而不是让输入法的每一帧 pre-edit 都推一次 true。
        /// </summary>
        private void NotifyCompositionState()
        {
            bool now = IsComposing;
            if (now == _lastComposing) return;
            _lastComposing = now;
            CompositionStateChanged?.Invoke(now);
        }

        /// <summary>
        /// 把落点所在行的下拉编辑器锚点补上。
        ///
        /// 为什么宿主要补：内核的 <c>DropdownEditor.OwnerCellIndex</c> 是弹层请求的锚点，
        /// 宿主靠它知道"用户选的那一项写回哪一格"。属性网格目前没有给下拉编辑器写这个值，
        /// 于是请求里的锚点是 -1。宿主是唯一知道"用户点的是哪一行"的角色，
        /// 所以这一处由宿主补齐，并在指针按下**之前**补——
        /// 弹层请求是在这次按下里同步发出的，晚一步就来不及了。
        /// </summary>
        private void PreparePopupAnchor(float x, float y)
        {
            SKPoint point = new SKPoint(x, y);
            for (int i = 0; i < Grid.Rows.Count; i++)
            {
                PropertyGridRowWidget? row = Grid.RowWidgetAt(i);
                if (row == null) continue;

                // 行 Bounds 在内容坐标里，映射到表面坐标才是指针坐标。
                SKRect surface = Grid.Viewport.MapToSurface(row.Bounds);
                if (!surface.Contains(point)) continue;

                var hosting = row.Editor as IPopupHostingEditor;
                if (hosting != null) hosting.OwnerCellIndex = i;
                return;
            }
        }
    }
}
