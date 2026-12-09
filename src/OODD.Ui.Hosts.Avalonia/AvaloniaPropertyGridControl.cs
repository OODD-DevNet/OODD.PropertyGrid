// Avalonia 宿主适配 · 框架壳层。
//
// 这一层是**薄薄一层**：只做"翻译"，不写任何判定逻辑。
//   指针事件  → 逻辑坐标 → 内核
//   键盘事件  → 归一化按键 → 内核
//   IME 事件  → 组合/提交 → 内核
//   绘制回调  → 内核
//   内核出口  → 宿主动作（重绘、光标、弹层、剪贴板、候选窗位置）
//
// 判定逻辑全在 A 层（AvaloniaPropertyGridHost），所以 A 层 100% 可无头测：
// 不需要窗口、不需要 Avalonia 运行时。
//
// 三条接线纪律（全部来自 tools/probes/OODD.Probe.Avalonia 的实测）：
//   1. 绘制路径上一次缩放都不加（Avalonia 已经把 RenderScaling 乘进 CTM 了）；
//   2. 指针坐标是 DIP = 逻辑单位，一次都不换；
//   3. 命中测试两道保险都在：视觉自己的 ICustomHitTest + 绘制操作的 HitTest。
//
// IME 挂接点是路由事件 InputElement.TextInputMethodClientRequested（11.3.18 的形状）；
// 12.x 的 PlatformServices.CreateInputMethodJobForClient 在本机 11.3.18 编译不过，不要用。

using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Input.TextInput;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using SkiaSharp;
using OODD.PropertyGrid;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Editors;
using OODD.Ui.Input;
using KernelButton = OODD.Ui.PointerButton;

namespace OODD.Ui.Hosts.Avalonia
{
    /// <summary>
    /// Avalonia 上的属性网格控件：把自绘内核接到 Avalonia 的表面、输入、输入法与弹层上。
    /// </summary>
    public sealed class AvaloniaPropertyGridControl : AvaloniaSkiaPictureControl
    {
        /// <summary>Avalonia 在 Win32 上给的是"档数"（WM_MOUSEWHEEL 的 zDelta/120），内核要的是 ±120 一档。</summary>
        private const double WheelUnitsPerNotch = 120.0;

        private readonly AvaloniaPropertyGridHost _host;
        private readonly AvaloniaTextInputMethodClient _imeClient;
        private readonly bool _ownsGrid;

        private string _preedit = string.Empty;
        private bool _commitPending;
        private string _clipboardText = string.Empty;

        private Popup? _popup;
        private AvaloniaPopupSurface? _popupSurface;
        private bool _popupClosingFromHost;

        /// <summary>
        /// 正在写 <c>Popup.IsOpen = true</c>。这个 setter 会同步派发一批焦点/属性变更，
        /// 期间任何"收层"回灌都会重入进 setter（Avalonia 真机崩溃点）。
        /// </summary>
        private bool _popupOpening;

        /// <summary>用已有的网格构造控件。</summary>
        /// <param name="grid">属性网格。</param>
        public AvaloniaPropertyGridControl(PropertyGridWidget grid)
            : this(grid, false)
        {
        }

        /// <summary>用根对象构造控件（自建网格与会话）。</summary>
        /// <param name="root">被描述的根对象。</param>
        public AvaloniaPropertyGridControl(object root)
            : this(new PropertyGridWidget(root), true)
        {
        }

        private AvaloniaPropertyGridControl(PropertyGridWidget grid, bool ownsGrid)
        {
            _host = new AvaloniaPropertyGridHost(grid);
            _ownsGrid = ownsGrid;
            _imeClient = new AvaloniaTextInputMethodClient(this);

            Focusable = true;
            ClipToBounds = true;

            _host.InvalidateRequested += OnInvalidateRequested;
            _host.RepaintRequested += () => OnInvalidateRequested(SKRectI.Empty);
            _host.CursorRequested += OnCursorRequested;
            _host.PopupRequested += OnPopupRequested;
            _host.PopupClosedRequested += OnPopupClosedRequested;
            _host.CaretRectRequested += OnCaretRectRequested;
            _host.CompositionStateChanged += OnCompositionStateChanged;
            _host.ClipboardGet = GetClipboardText;
            _host.ClipboardSet = SetClipboardText;

            // 原生路径选择器（异步契约）：宿主那边的 CanPick 是活判据，判据的原料只有壳层拿得到，
            // 所以这里给的是"每次判定都重新解析"的委托，不是装配时抓的快照——
            // 装配这一刻控件还没挂上窗口，抓快照 = 造一个永远挑不了的假实现。
            _host.StorageProviderResolver = ResolveStorageProvider;

            // 选择结果必须回到 UI 线程再写模型：写回会领一次重绘，
            // 而渲染通道内同步失效在 Avalonia 11 里是直接抛（交接文档 14.2）。
            _host.PathPickerUiThreadPost = PostToUiThread;

            // 勾选态变了要重画弹层：flags 勾一位之后弹层还开着。
            // 候选项是内核那份活列表，重画一遍就会读到新的勾选标记。
            _host.Events.Popups.ContentChanged += OnPopupContentChanged;

            // 输入法客户端的挂接点（11.3.18：路由事件，不是 12.x 的 CreateInputMethodJobForClient）。
            TextInputMethodClientRequested += OnTextInputMethodClientRequested;
            KeyDown += OnKeyDown;
            TextInput += OnTextInput;
        }

        /// <summary>纯逻辑层宿主。测试与诊断用。</summary>
        public AvaloniaPropertyGridHost Host
        {
            get { return _host; }
        }

        /// <summary>被承载的属性网格。</summary>
        public PropertyGridWidget Grid
        {
            get { return _host.Grid; }
        }

        private AvaloniaSystemThemeBridge? _systemTheme;

        /// <summary>
        /// 跟随系统深浅色（默认不启用；启用后内核主题随 ActualThemeVariant 切换）。
        /// 与 <c>UseModernTheme</c>（宿主基类）互斥、后调者生效。
        /// 平台事件是否真的触发、开着弹层中途变色是否跟着换，归真机清单（U11）。
        /// </summary>
        public void UseSystemTheme()
        {
            if (_systemTheme == null)
            {
                _systemTheme = new AvaloniaSystemThemeBridge(_host);
            }
            _systemTheme.Start();
        }

        /// <summary>输入法客户端。</summary>
        public AvaloniaTextInputMethodClient TextInputClient
        {
            get { return _imeClient; }
        }

        // ---------------------------------------------------------------- 绘制

        /// <summary>
        /// 在 UI 线程录这一帧。内核渲染只允许发生在这里——
        /// <c>ICustomDrawOperation.Render</c> 在渲染线程，在那里碰内核就是数据竞争。
        /// </summary>
        /// <param name="canvas">录制画布（逻辑单位）。</param>
        /// <param name="nativeScaling">系统缩放倍率。</param>
        /// <param name="deviceWidth">设备像素宽。</param>
        /// <param name="deviceHeight">设备像素高。</param>
        protected override void RecordFrame(SKCanvas canvas, double nativeScaling, int deviceWidth, int deviceHeight)
        {
            _host.RenderTo(canvas, deviceWidth, deviceHeight, (float)nativeScaling);
            SyncTextInputClient();
        }

        // ---------------------------------------------------------------- 指针

        /// <inheritdoc />
        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);

            if (!IsFocused) Focus();

            // Avalonia 的 PointerPoint 与内核的同名类型不是一回事：这里必须写全名，
            // 否则 using OODD.Ui.Input 里的 OODD.Ui.PointerPoint 会把它顶掉（实测 CS0029）。
            global::Avalonia.Input.PointerPoint point = e.GetCurrentPoint(this);
            _host.PointerDown(
                (float)AvaloniaHostGeometry.ToLogicalX(point.Position.X),
                (float)AvaloniaHostGeometry.ToLogicalY(point.Position.Y),
                ButtonOf(point.Properties));
            e.Handled = true;
        }

        /// <inheritdoc />
        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            // Avalonia 的 PointerPoint 与内核的同名类型不是一回事：这里必须写全名，
            // 否则 using OODD.Ui.Input 里的 OODD.Ui.PointerPoint 会把它顶掉（实测 CS0029）。
            global::Avalonia.Input.PointerPoint point = e.GetCurrentPoint(this);
            _host.PointerMove(
                (float)AvaloniaHostGeometry.ToLogicalX(point.Position.X),
                (float)AvaloniaHostGeometry.ToLogicalY(point.Position.Y));
            e.Handled = true;
        }

        /// <inheritdoc />
        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            // Avalonia 的 PointerPoint 与内核的同名类型不是一回事：这里必须写全名，
            // 否则 using OODD.Ui.Input 里的 OODD.Ui.PointerPoint 会把它顶掉（实测 CS0029）。
            global::Avalonia.Input.PointerPoint point = e.GetCurrentPoint(this);
            _host.PointerUp(
                (float)AvaloniaHostGeometry.ToLogicalX(point.Position.X),
                (float)AvaloniaHostGeometry.ToLogicalY(point.Position.Y));
            e.Handled = true;
        }

        /// <inheritdoc />
        protected override void OnPointerExited(PointerEventArgs e)
        {
            base.OnPointerExited(e);
        }

        /// <inheritdoc />
        protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
        {
            base.OnPointerWheelChanged(e);
            double delta = e.Delta.Y * WheelUnitsPerNotch;
            if (Math.Abs(delta) < 0.0001) delta = e.Delta.X * WheelUnitsPerNotch;

            // Avalonia 的 PointerPoint 与内核的同名类型不是一回事：这里必须写全名，
            // 否则 using OODD.Ui.Input 里的 OODD.Ui.PointerPoint 会把它顶掉（实测 CS0029）。
            global::Avalonia.Input.PointerPoint point = e.GetCurrentPoint(this);
            _host.Wheel(
                (float)AvaloniaHostGeometry.ToLogicalX(point.Position.X),
                (float)AvaloniaHostGeometry.ToLogicalY(point.Position.Y),
                (float)delta);
            e.Handled = true;
        }

        /// <summary>Avalonia 的按键状态 → 内核的按键。</summary>
        /// <param name="props">按键状态。</param>
        /// <returns>内核按键。</returns>
        private static KernelButton ButtonOf(PointerPointProperties props)
        {
            if (props.IsLeftButtonPressed) return KernelButton.Primary;
            if (props.IsRightButtonPressed) return KernelButton.Secondary;
            if (props.IsMiddleButtonPressed) return KernelButton.Middle;
            return KernelButton.None;
        }

        // ---------------------------------------------------------------- 键盘

        /// <summary>键盘事件。</summary>
        /// <param name="sender">发送者。</param>
        /// <param name="e">事件参数。</param>
        private void OnKeyDown(object? sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                // 组合被取消：提交预期作废，否则下一条英文字符会被误判成 IME 提交。
                _commitPending = false;
            }

            KeyModifiers mods = e.KeyModifiers;
            bool shift = mods.HasFlag(KeyModifiers.Shift);
            bool ctrl = mods.HasFlag(KeyModifiers.Control);

            if (ctrl)
            {
                switch (e.Key)
                {
                    case Key.Z:
                        // Ctrl+Z 撤销、Ctrl+Shift+Z 重做：内核把"控制键 + 无功能键"当成撤销/重做。
                        _host.KeyDown(new KeyInfo(KeyAction.None, shift, true, mods.HasFlag(KeyModifiers.Alt)));
                        e.Handled = true;
                        return;
                    case Key.Y:
                        _host.KeyDown(new KeyInfo(KeyAction.None, false, true, mods.HasFlag(KeyModifiers.Alt)));
                        e.Handled = true;
                        return;
                    case Key.C:
                        CopyToClipboard();
                        e.Handled = true;
                        return;
                    case Key.X:
                        CutToClipboard();
                        e.Handled = true;
                        return;
                    case Key.V:
                        PasteFromClipboard();
                        e.Handled = true;
                        return;
                    default:
                        break;
                }
            }

            KeyAction? action = ActionOf(e.Key);
            if (!action.HasValue) return;

            _host.KeyDown(new KeyInfo(action.Value, shift, ctrl, mods.HasFlag(KeyModifiers.Alt)));
            e.Handled = true;
        }

        /// <summary>Avalonia 的键 → 内核的功能键。</summary>
        /// <param name="key">按键。</param>
        /// <returns>功能键；没有对应功能键时为空。</returns>
        private static KeyAction? ActionOf(Key key)
        {
            switch (key)
            {
                case Key.Left: return KeyAction.Left;
                case Key.Right: return KeyAction.Right;
                case Key.Up: return KeyAction.Up;
                case Key.Down: return KeyAction.Down;
                case Key.Home: return KeyAction.Home;
                case Key.End: return KeyAction.End;
                case Key.Enter: return KeyAction.Enter;
                // Avalonia 11.3.18 的 Key 枚举里没有独立的数字键盘 Enter（实测：
                // 只有 NumPad0–NumPad9 与 Enter），所以小键盘回车就是 Key.Enter。
                case Key.Escape: return KeyAction.Escape;
                case Key.Tab: return KeyAction.Tab;
                case Key.Back: return KeyAction.Backspace;
                case Key.Delete: return KeyAction.Delete;
                case Key.PageUp: return KeyAction.PageUp;
                case Key.PageDown: return KeyAction.PageDown;
                default: return null;
            }
        }

        // ---------------------------------------------------------------- 输入法

        /// <summary>挂接输入法客户端（11.3.18 的路由事件）。</summary>
        /// <param name="sender">发送者。</param>
        /// <param name="e">事件参数。</param>
        private void OnTextInputMethodClientRequested(object? sender, TextInputMethodClientRequestedEventArgs e)
        {
            e.Client = _imeClient;
        }

        /// <summary>文本输入通道。</summary>
        /// <param name="sender">发送者。</param>
        /// <param name="e">事件参数。</param>
        private void OnTextInput(object? sender, TextInputEventArgs e)
        {
            string text = e.Text ?? string.Empty;
            if (text.Length == 0) return;

            if (_commitPending)
            {
                // Avalonia 在 Windows 上把 IME 提交后的文本和英文直输混在同一个 TextInput 通道里
                // （Imm32：GCS_RESULTSTR 分支先 SetPreeditText(null) 再抛 RawTextInput）。
                // 这里用"preedit 刚由非空变空"把它认出来，走提交那条路。
                _commitPending = false;
                _preedit = string.Empty;
                _host.ImeCommit(text);
            }
            else
            {
                _host.ImeText(text);
            }

            e.Handled = true;
        }

        /// <summary>
        /// 平台推来的组合区（pre-edit）。
        /// </summary>
        /// <param name="preedit">组合串。</param>
        /// <param name="cursorPos">组合串内的插入符位置。</param>
        internal void OnPreeditText(string preedit, int? cursorPos)
        {
            string text = preedit ?? string.Empty;
            bool had = _preedit.Length > 0;
            if (string.Equals(_preedit, text, StringComparison.Ordinal)) return;

            _preedit = text;

            if (text.Length == 0)
            {
                // 平台在把结果串当成 TextInput 抛出来之前先清了 preedit，
                // 所以"由非空变空"就是**提交即将到达**的信号。
                // 这里绝不能清组合区——清了就把提交吃掉了。
                _commitPending = had;
                return;
            }

            int caret = cursorPos.HasValue ? Math.Min(text.Length, cursorPos.Value) : text.Length;
            _host.ImeComposition(text, caret);
        }

        /// <summary>组合状态变化：平台据此决定要不要继续回调 pre-edit。</summary>
        /// <param name="composing">是否在组合。</param>
        private void OnCompositionStateChanged(bool composing)
        {
            if (composing) return;
            _preedit = string.Empty;
            _commitPending = false;
        }

        // ---------------------------------------------------------------- 焦点

        /// <inheritdoc />
        protected override void OnGotFocus(GotFocusEventArgs e)
        {
            base.OnGotFocus(e);
            _host.FocusGrid();
            RequestFrame();
        }

        /// <inheritdoc />
        protected override void OnLostFocus(RoutedEventArgs e)
        {
            base.OnLostFocus(e);

            // 开重量层时焦点进了 Popup 窗口，这是打开动作的副作用、不是用户离开网格。
            // 把它当成失焦打进内核会收掉刚打开的弹层；内核另有一次性豁免兜底，
            // 这里在 setter 期间直接不转发，连焦点状态都不去动，最贴近真实语义。
            if (_popupOpening) return;

            _host.BlurGrid();
            _host.CaptureLost();
            RequestFrame();
        }

        /// <inheritdoc />
        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            if (_popupOpening) return;

            // 窗口隐藏 / 控件摘下来：焦点与指针捕获都要收掉，否则内核留着半截状态。
            // 控件还可能再挂回来，所以这里必须显式收内核弹层——只 ClosePopupHost() 关窗口的话，
            // 守卫会挡住回灌，内核残留 IsOpen=true，下一次点击会被弹层吞掉。
            _host.BlurGrid();
            _host.CaptureLost();
            _host.ClosePopup();
            ClosePopupHost();
        }

        /// <inheritdoc />
        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);

            // 输入法桥只挂在焦点元素上：没有焦点就没有 pre-edit 通道。
            InputMethod.SetIsInputMethodEnabled(this, true);
            RequestFrame();
        }

        // ---------------------------------------------------------------- 剪贴板

        /// <summary>读剪贴板（宿主出口）。</summary>
        /// <returns>剪贴板文本。</returns>
        private string GetClipboardText()
        {
            return _clipboardText;
        }

        /// <summary>写剪贴板（宿主出口）。</summary>
        /// <param name="text">文本。</param>
        private void SetClipboardText(string text)
        {
            _clipboardText = text ?? string.Empty;
            PushClipboard(_clipboardText);
        }

        /// <summary>把镜像写进平台剪贴板。</summary>
        /// <param name="text">文本。</param>
        private void PushClipboard(string text)
        {
            IClipboard? clipboard = ClipboardHost;
            if (clipboard == null) return;
            _ = clipboard.SetTextAsync(text);
        }

        /// <summary>Ctrl+C：把当前格的值复制进剪贴板。</summary>
        public void CopyToClipboard()
        {
            // 网格统一取值并消费剪贴板出口，宿主不再自己认编辑器是哪一族。
            _host.Grid.CopySelection();
        }

        /// <summary>Ctrl+X：复制当前格并把属性复位成默认值。</summary>
        public void CutToClipboard()
        {
            // 不需要像粘贴那样预取平台剪贴板：剪切是复制+复位，网格自己读宿主出口。
            _host.Grid.CutSelection();
        }

        /// <summary>Ctrl+V：把剪贴板里的文本贴进正在编辑的格子。</summary>
        private async void PasteFromClipboard()
        {
            IClipboard? clipboard = ClipboardHost;
            if (clipboard != null)
            {
                try
                {
                    // 粘贴用的是**当场取到的新值**，不是上一次缓存的旧值。
                    _clipboardText = await clipboard.TryGetTextAsync() ?? string.Empty;
                }
                catch (Exception)
                {
                    // 剪贴板被别的进程锁住是常态（Windows 上会抛），保留上一次缓存值继续判。
                }
            }

            if (_clipboardText.Length == 0) return;
            // 预取到的新值已经落在缓存里，网格通过 _host.GetClipboardText() 读到的就是它。
            _host.Grid.PasteFromClipboard();
        }

        /// <summary>平台剪贴板。</summary>
        private IClipboard? ClipboardHost
        {
            get
            {
                TopLevel? root = TopLevel.GetTopLevel(this);
                return root != null ? root.Clipboard : null;
            }
        }

        // ---------------------------------------------------------------- 原生路径选择器

        /// <summary>实时取窗口上的平台 provider；控件没挂上窗口时取不到。</summary>
        /// <returns>provider，或 null（宿主据此判定"此刻挑不了"，路径编辑器就不画按钮）。</returns>
        private IStorageProvider? ResolveStorageProvider()
        {
            // 11.3.18 实测：从控件拿平台服务只有这一条路（剪贴板走的也是同一个口子）——
            // TopLevel.GetTopLevel(this).StorageProvider。控件自己没有 StorageProvider。
            TopLevel? root = TopLevel.GetTopLevel(this);
            return root != null ? root.StorageProvider : null;
        }

        /// <summary>把续体排进 UI 线程队列。</summary>
        /// <param name="action">待执行的动作。</param>
        /// <remarks>
        /// 恒排队、不当场执行：平台选择器的续体九成果线程池线程回来，留一种行为就不必
        /// 在这里赌"此刻我在哪条线程"。
        /// </remarks>
        private static void PostToUiThread(Action action)
        {
            global::Avalonia.Threading.Dispatcher.UIThread.Post(action);
        }

        // ---------------------------------------------------------------- 宿主出口

        /// <summary>内核请求重绘。</summary>
        /// <param name="dirtyPixelRect">设备像素脏矩形。</param>
        private void OnInvalidateRequested(SKRectI dirtyPixelRect)
        {
            RequestFrame();
        }

        /// <summary>内核请求换光标。</summary>
        /// <param name="cursor">光标。</param>
        private void OnCursorRequested(UiCursor cursor)
        {
            Cursor = ToAvaloniaCursor(cursor);
        }

        /// <summary>内核给出插入符位置（设备像素）。候选窗定位要用控件本地 DIP，所以这里除一次 scale。</summary>
        /// <param name="deviceRect">设备像素矩形。</param>
        private void OnCaretRectRequested(SKRect deviceRect)
        {
            double scale = NativeScaling;
            Rect rect = new Rect(
                AvaloniaHostGeometry.ToLogicalX(deviceRect.Left, scale),
                AvaloniaHostGeometry.ToLogicalY(deviceRect.Top, scale),
                AvaloniaHostGeometry.ToLogicalX(deviceRect.Right, scale),
                AvaloniaHostGeometry.ToLogicalY(deviceRect.Bottom, scale));
            _imeClient.SetCursorRectangle(rect);
        }

        /// <summary>内核请求开一块独立表面（重量层弹层）。</summary>
        /// <param name="request">弹层请求。</param>
        private void OnPopupRequested(PopupRequest request)
        {
            OpenPopupHost(request);
        }

        /// <summary>内核把弹层收掉了。</summary>
        private void OnPopupClosedRequested()
        {
            ClosePopupHost();
        }

        // ---------------------------------------------------------------- 弹层

        /// <summary>开一块 Avalonia Popup。</summary>
        /// <param name="request">弹层请求。</param>
        private void OpenPopupHost(PopupRequest request)
        {
            IReadOnlyList<string> items = _host.Events.Popups.DisplayItems;
            if (items.Count == 0) return;

            float width = request.LogicalRect.Width;
            float height = request.LogicalRect.Height;
            if (width <= 0f || height <= 0f) return;

            if (_popup == null)
            {
                _popupSurface = new AvaloniaPopupSurface(_host.Root.Engine);
                _popupSurface.ItemChosen += OnPopupItemChosen;

                _popup = new Popup
                {
                    Child = _popupSurface,
                    PlacementTarget = this,
                    PlacementAnchor = PopupAnchor.TopLeft,
                    PlacementGravity = PopupGravity.BottomRight,
                    IsLightDismissEnabled = true,
                    WindowManagerAddShadowHint = false,
                };
                _popup.PropertyChanged += OnPopupPropertyChanged;
                // 抢焦点的 Popup 吃掉滚轮，到不了主表面；交给内核按弹层语义处置。
                // 用 AddHandler 而非直接订阅事件：弹层里的 TextBlock 等子件会把滚轮标为已处理。
                _popup.AddHandler(InputElement.PointerWheelChangedEvent, OnPopupPointerWheeled,
                    global::Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
            }
            else
            {
                _popupSurface!.Update(items, _host.Events.Popups.DisplayedIndex - _host.Events.Popups.DisplayFirstIndex,
                    height / items.Count, width, height, _host.Root.Theme);
            }

            _popupSurface!.Width = width;
            _popupSurface.Height = height;
            _popupSurface.Update(items, _host.Events.Popups.DisplayedIndex - _host.Events.Popups.DisplayFirstIndex,
                height / items.Count, width, height, _host.Root.Theme);

            // 用 LogicalRect（逻辑单位 = DIP）而不是 DeviceRect：Avalonia 的 Popup 偏移量按 DIP 解释，
            // 而 DeviceRect 已经是设备像素，直接摆会二次放大。
            _popup.HorizontalOffset = request.LogicalRect.Left;
            _popup.VerticalOffset = request.LogicalRect.Top;

            if (!_popup.IsOpen)
            {
                _popupClosingFromHost = false;
                _popupOpening = true;
                try
                {
                    _popup.IsOpen = true;
                }
                finally
                {
                    _popupOpening = false;
                }
            }
        }

        /// <summary>收起 Avalonia Popup。</summary>
        private void ClosePopupHost()
        {
            // 绝不许在 IsOpen=true 的 setter 里反向写 false：那是重入关闭，
            // Avalonia 真机上表现为"一点下拉就崩"。
            if (_popupOpening) return;

            Popup? popup = _popup;
            if (popup == null) return;
            if (!popup.IsOpen) return;

            _popupClosingFromHost = true;
            popup.IsOpen = false;
            _popupClosingFromHost = false;
        }

        /// <summary>弹层被外部关闭（light dismiss 或窗口移动导致的自动关）：把状态回灌给内核。</summary>
        /// <param name="sender">发送者。</param>
        /// <param name="e">事件参数。</param>
        private void OnPopupPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property != Popup.IsOpenProperty) return;

            Popup? popup = _popup;
            if (popup == null || popup.IsOpen) return;
            if (_popupClosingFromHost || _popupOpening) return;

            // 外部关闭：内核以为下拉还开着，停表断言就废了。
            _host.ClosePopup();
        }

        /// <summary>抢焦点弹层上的滚轮：转回内核，让它按弹层语义滚窗口或关层。</summary>
        /// <param name="sender">发送者。</param>
        /// <param name="e">滚轮事件。</param>
        private void OnPopupPointerWheeled(object? sender, PointerWheelEventArgs e)
        {
            // 弹层抢焦点时滚轮到不了主表面，这里补转发；内核按弹层当前内容决定滚窗口还是关层。
            _host.Wheel(0f, 0f, (float)e.Delta.Y * 120f);
            e.Handled = true;
        }

        /// <summary>用户点中了弹层里的第几行。</summary>
        /// <param name="sender">发送者。</param>
        /// <param name="index">行下标。</param>
        private void OnPopupItemChosen(object? sender, int index)
        {
            // 不在宿主里复制一套"选中即写回"的提交逻辑，而是把行索引换算成内核自己登记的
            // 弹层行命中点，走内核既有的那条路（PopupLayerManager.SelectAt）。
            PopupRequest? pending = _host.Events.Popups.LastRequest;
            if (pending == null) return;

            PopupRequest request = pending.Value;
            int count = _host.Events.Popups.DisplayItemCount;
            if (index < 0 || count == 0) return;

            float rowHeight = _host.Events.Popups.DisplayItemHeight;
            float x = request.LogicalRect.Left + request.LogicalRect.Width * 0.5f;
            float y = request.LogicalRect.Top + (index + 0.5f) * rowHeight;

            _host.PointerDown(x, y, KernelButton.Primary);

            // 收层由内核决定：普通下拉选完即收（内核那一侧已经收过了），
            // flags 勾一位之后弹层留着，用户接着勾下一位。
            // 这里不再自己关一次——自己关一次就绕过了内核的判断。
            RequestFrame();
        }

        /// <summary>内核说弹层内容变了（flags 勾选态）：让弹层表面重画一次。</summary>
        private void OnPopupContentChanged()
        {
            AvaloniaPopupSurface? surface = _popupSurface;
            if (surface == null) return;

            PopupRequest? pending = _host.Events.Popups.LastRequest;
            if (!pending.HasValue) return;
            PopupRequest request = pending.Value;

            // 先落到局部量再做空判：编译器要凭这一点才能证明传进 Update 的不是 null
            // （拿局部的 count 去推断属性/字段的非空性，会留一条 CS8604）。
            IReadOnlyList<string>? items = _host.Events.Popups.DisplayItems;
            int count = _host.Events.Popups.DisplayItemCount;
            if (items == null || count == 0) return;

            float width = request.LogicalRect.Width;
            float height = request.LogicalRect.Height;
            if (width <= 0f || height <= 0f) return;

            surface.Update(items, _host.Events.Popups.DisplayedIndex - _host.Events.Popups.DisplayFirstIndex,
                height / count, width, height, _host.Root.Theme);
        }

        // ---------------------------------------------------------------- 输入法同步

        /// <summary>把内核当前的编辑状态同步到输入法客户端上。</summary>
        private void SyncTextInputClient()
        {
            PropertyGridWidget grid = _host.Grid;
            UiWidget? editor = grid.GetEditor(grid.ActiveRowIndex);

            var text = editor as TextEditor;
            string surrounding = text != null ? text.Text : string.Empty;
            _imeClient.SetSurroundingText(surrounding);
        }

        // ---------------------------------------------------------------- 生命周期

        /// <summary>释放控件持有的原生资源。</summary>
        public override void DisposeResources()
        {
            _systemTheme?.Dispose();
            ClosePopupHost();

            if (_popup != null)
            {
                _popup.PropertyChanged -= OnPopupPropertyChanged;
                _popup.Child = null;
                _popup = null;
            }

            if (_popupSurface != null)
            {
                _popupSurface.ItemChosen -= OnPopupItemChosen;
                _popupSurface.DisposeResources();
                _popupSurface = null;
            }

            TextInputMethodClientRequested -= OnTextInputMethodClientRequested;
            KeyDown -= OnKeyDown;
            TextInput -= OnTextInput;

            _host.InvalidateRequested -= OnInvalidateRequested;
            _host.CursorRequested -= OnCursorRequested;
            _host.PopupRequested -= OnPopupRequested;
            _host.PopupClosedRequested -= OnPopupClosedRequested;
            _host.CaretRectRequested -= OnCaretRectRequested;
            _host.CompositionStateChanged -= OnCompositionStateChanged;

            base.DisposeResources();

            if (_ownsGrid)
            {
                _host.Grid.Dispose();
            }

            _host.Dispose();
        }

        /// <summary>内核光标 → Avalonia 光标。</summary>
        /// <param name="cursor">内核光标。</param>
        /// <returns>Avalonia 光标。</returns>
        private static Cursor ToAvaloniaCursor(UiCursor cursor)
        {
            switch (cursor)
            {
                case UiCursor.Text: return new Cursor(StandardCursorType.Ibeam);
                case UiCursor.ResizeHorizontal: return new Cursor(StandardCursorType.SizeWestEast);
                case UiCursor.ResizeVertical: return new Cursor(StandardCursorType.SizeNorthSouth);
                case UiCursor.Hand: return new Cursor(StandardCursorType.Hand);
                case UiCursor.Wait: return new Cursor(StandardCursorType.Wait);
                default: return Cursor.Default;
            }
        }
    }
}
