// WinUI 3 宿主适配 · 框架壳层（B 层）：WinUI 控件。
//
// 这一层很薄，只做翻译：
//   · 表面：SkiaSharp.Views.WinUI 的 SKXamlCanvas（CPU 位图路径）。
//     PaintSurface 直接给到**设备像素**的 SKCanvas，所以宿主没有预乘缩放，
//     缩放由 A 层基座在 RenderFrame 里乘一次（CanvasPreScaled 恒为 false）。
//   · 输入：XAML 的指针坐标本来就是 DIP，**不再除 scale**（见 A 层的口径）。
//   · 输入法：隐藏 TextBox 代理（代理的位置由 A 层的 WinUiImePlacement 给）。
//   · 弹层：独立顶层窗口（WinUiPopupLayer），摆位与记账全在 A 层的 WinUiPopupLayerLogic。
//   · 剪贴板：Windows.ApplicationModel.DataTransfer.Clipboard。
//   · 原生路径选择器：Windows.Storage.Pickers 的 FileOpenPicker / FolderPicker
//     （异步契约；"请求 → 平台参数"的翻译全在 A 层的 WinUiPathPickerLogic，这里只 new 与 await）。
//
// 业务逻辑一律不在这一层：它把 A 层（WinUiPropertyGridHost）的事件翻译成 WinUI 的调用，
// 再把 WinUI 的回调翻译回 A 层的入口。两层之间没有第三套语义。
// 具体说：**这一层不自己算插入符、不自己算弹层位置、不自己关弹层窗口以外的任何状态**。
// 内核才是这些量的生产者（src/OODD.Ui/Input/UiEventHandler.cs 的 PushCaretToDevice
// 与 PopupLayerManager），本层只做"框架要的那种口径"的最后一次换算（除一次 scale）。

using System;
using System.Threading.Tasks;
using Colors = Microsoft.UI.Colors;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Graphics;
using Windows.Storage.Pickers;
using Windows.System;
using SkiaSharp;
using SkiaSharp.Views.Windows;
using OODD.PropertyGrid;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Editors;
using WinUIDispatcher = Microsoft.UI.Dispatching.DispatcherQueue;
using WinUITimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;

namespace OODD.Ui.Hosts.WinUi
{
    /// <summary>
    /// WinUI 3 上的属性网格控件：一个自绘的 <see cref="SKXamlCanvas"/> + 一颗隐藏的输入法代理。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 控件自己不做任何业务判断：绘制走 A 层的 <c>RenderTo</c>，
    /// 指针/键盘/输入法走 A 层对应的入口，重量层弹层整个交给 <see cref="WinUiPopupLayerLogic"/>。
    /// </para>
    /// <para>
    /// 焦点：控件拿到键盘焦点时把焦点**接管**给内核网格（A 层的 <c>FocusGrid</c>），
    /// 失去焦点时归还（A 层的 <c>BlurGrid</c> + <c>CaptureLost</c>）。
    /// </para>
    /// <para>
    /// 派生自 <see cref="ContentControl"/> 而不是 <see cref="Control"/>：
    /// 可视树要在代码里搭（无 XAML 纪律），而 <c>Control</c> 根本没有 Content 属性，
    /// 挂不上子树。ContentControl 的默认模板就是一层 ContentPresenter，不引入任何样式判断。
    /// </para>
    /// </remarks>
    public sealed class WinUiPropertyGridControl : ContentControl, IWinUiSurfaceOrigin
    {
        private const double TimerIntervalMs = 33.0;

        private readonly WinUiPropertyGridHost _host;
        private readonly CursorSurface _canvas;
        private readonly Canvas _overlay;
        private readonly TextBox _imeProxy;
        private readonly WinUITimer _timer;
        private readonly WinUiClipboardCache _clipboardCache = new WinUiClipboardCache();

        private readonly WinUiPopupLayer _popupWindow;
        private readonly WinUiPopupLayerLogic _popupLogic;
        private readonly WinUIDispatcher _uiDispatcher = WinUIDispatcher.GetForCurrentThread();

        private bool _resettingImeText;
        private bool _imeComposing;
        private bool _proxyReadOnly;
        private bool _shiftDown;
        private bool _ctrlDown;
        private bool _altDown;
        private bool _disposed;

        /// <summary>用被描述的对象构造控件。</summary>
        /// <param name="source">数据源对象（会被属性模型反射出属性行）。</param>
        public WinUiPropertyGridControl(object source)
        {
            _host = new WinUiPropertyGridHost(new PropertyGridWidget(source));

            _canvas = new CursorSurface
            {
                // 设备像素表面：自己按 scale 缩放一次，别信 IgnorePixelScaling 的二次缩放。
                IgnorePixelScaling = false,
                Background = new SolidColorBrush(Colors.White),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
            };

            _imeProxy = new TextBox
            {
                Opacity = ImeProxyOpacity,
                Width = 2,
                Height = 2,
                IsSpellCheckEnabled = false,
                IsTextPredictionEnabled = false,
                AcceptsReturn = false,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
            };

            _overlay = new Canvas
            {
                Background = new SolidColorBrush(Colors.Transparent),
                IsHitTestVisible = false,   // 覆盖层不吃指针事件，全部漏给下面的画布
            };
            _overlay.Children.Add(_imeProxy);

            Grid root = new Grid();
            root.Children.Add(_canvas);
            root.Children.Add(_overlay);
            Content = root;

            IsTabStop = true;
            UseSystemFocusVisuals = true;

            // ---- 重量层弹层：窗口在这一层，逻辑与记账在 A 层 ----
            // 构造函数把 host.HeavyPopupProvider / host.PopupClosedRequested 都接好了，
            // 所以这里**不再**订阅 PopupRequested/PopupClosedRequested——
            // 再订一次就是两个开窗发起方，ShowCount 与真实窗口数立刻对不上。
            _popupWindow = new WinUiPopupLayer(_host.Root.Theme);
            _popupLogic = new WinUiPopupLayerLogic(_host, _popupWindow, this);

            // ---- 宿主出口 ----
            _host.InvalidateRequested = _ => _canvas.Invalidate();
            _host.RepaintRequested += () => _canvas.Invalidate();
            _host.CursorRequested = OnCursorRequested;
            _host.ClipboardGet = () => _clipboardCache.Text;
            _host.ClipboardSet = ClipboardSetSync;
            _host.CompositionStateChanged = OnCompositionStateChanged;
            _host.CaretRectRequested = OnCaretRectRequested;

            // ---- 原生路径选择器（异步契约）----
            // 接上委托的那一刻起 CanPick 就是 true：网格给路径格子挂的是延迟解析器，
            // 所以已物化的格子下一帧就长出按钮，不需要重建行控件。
            _host.PathPickerHandler = BeginPathPick;
            _host.PathPickerThreadPost = EnqueueOnUiThread;

            // ---- 指针 ----
            _canvas.PointerPressed += OnCanvasPointerPressed;
            _canvas.PointerMoved += OnCanvasPointerMoved;
            _canvas.PointerReleased += OnCanvasPointerReleased;
            _canvas.PointerWheelChanged += OnCanvasPointerWheelChanged;

            // ---- 表面 ----
            _canvas.PaintSurface += OnPaintSurface;
            _canvas.SizeChanged += OnCanvasSizeChanged;

            // ---- 键盘与输入法桥（焦点落在隐藏代理上）----
            _imeProxy.PreviewKeyDown += OnImePreviewKeyDown;
            _imeProxy.PreviewKeyUp += OnImePreviewKeyUp;
            _imeProxy.TextChanged += OnImeTextChanged;
            _imeProxy.TextCompositionStarted += OnImeCompositionStarted;
            _imeProxy.TextCompositionChanged += OnImeCompositionChanged;
            _imeProxy.TextCompositionEnded += OnImeCompositionEnded;

            // ---- 焦点接管 ----
            GotFocus += OnControlGotFocus;
            LostFocus += OnControlLostFocus;
            Unloaded += OnControlUnloaded;

            // ---- 帧泵 ----
            _timer = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().CreateTimer();
            _timer.Interval = TimeSpan.FromMilliseconds(TimerIntervalMs);
            _timer.IsRepeating = true;
            _timer.Tick += OnTimerTick;

            // ---- 剪贴板：异步读的预取 ----
            Clipboard.ContentChanged += OnClipboardContentChanged;
            PrefetchClipboardAsync();
        }

        /// <summary>被承载的属性网格（宿主可以直接调它的公开 API）。</summary>
        public PropertyGridWidget Grid
        {
            get { return _host.Grid; }
        }

        /// <summary>纯逻辑层宿主。调试与自动化用得到。</summary>
        public WinUiPropertyGridHost Host
        {
            get { return _host; }
        }

        /// <summary>重量层弹层的纯逻辑侧（无头测试测的就是它）。</summary>
        public WinUiPopupLayerLogic PopupLogic
        {
            get { return _popupLogic; }
        }

        private WinUiSystemThemeBridge? _systemTheme;

        /// <summary>
        /// 跟随系统深浅色（默认不启用；启用后内核主题随 UISettings 的背景亮度切换）。
        /// 与 <c>UseModernTheme</c>（宿主基类）互斥、后调者生效。
        /// 平台事件是否真的触发、开着弹层中途变色是否跟着换，归真机清单（U11）。
        /// </summary>
        public void UseSystemTheme()
        {
            if (_systemTheme == null)
            {
                _systemTheme = new WinUiSystemThemeBridge(_host);
            }
            _systemTheme.Start();
        }

        /// <summary>
        /// 输入法桥是否开启。关掉它就是"输入法桥负对照"：中文必须打不出来，英文仍然能打。
        /// </summary>
        /// <remarks>
        /// 关掉时隐藏代理会被置为只读——**必须**这样，否则代理与键盘两条路会同时投递
        /// 同一个字符（"aa" 而不是 "a"），负对照就是假的。
        /// </remarks>
        public bool ImeBridgeEnabled
        {
            get { return _host.ImePolicy.BridgeEnabled; }
            set
            {
                if (_host.ImePolicy.BridgeEnabled == value) return;
                _host.ImePolicy.BridgeEnabled = value;
                SyncBridgeState();
            }
        }

        /// <summary>
        /// 隐藏输入法代理的不透明度。
        /// </summary>
        /// <remarks>
        /// 默认 0（完全不可见）。注意：隐藏（Opacity=0）的 TextBox 能不能拿到 IME 会话
        /// 在 Phase-0 探针里是**未确认**的一条（FINDINGS 第 5 条），探针当时用的是 0.02
        /// （"近似不可见，但仍在布局里、能抢焦点"）。若真机上输入法不落候选窗，
        /// 把这个值调回 0.02 即可，其它代码不用动。
        /// </remarks>
        public double ImeProxyOpacity { get; set; } = 0.0;

        /// <summary>当前缩放系数（设备像素 / 逻辑单位）。未绘制过时是 1。</summary>
        public double CurrentScale { get; private set; } = 1.0;

        // ---------------------------------------------------------------- 帧泵

        private void OnTimerTick(WinUITimer sender, object args)
        {
            _host.Tick(TimerIntervalMs);
            if (_host.Root.Frames.FramePending) _canvas.Invalidate();
        }

        private void OnCanvasSizeChanged(object sender, SizeChangedEventArgs e)
        {
            _canvas.Invalidate();
        }

        private void OnPaintSurface(object? sender, SKPaintSurfaceEventArgs e)
        {
            // SKXamlCanvas.Dpi 内部就是 XamlRoot.RasterizationScale。
            double scale = _canvas.Dpi > 0 ? _canvas.Dpi : 1.0;
            CurrentScale = scale;

            // 画布是设备像素、没有预乘缩放：A 层基座会在 RenderFrame 里乘一次 scale。
            _host.RenderTo(e.Surface.Canvas, e.Info.Width, e.Info.Height, (float)scale);

            PositionImeProxy(_host.CaretDeviceRect, scale);
            SyncBridgeState();
        }

        // ---------------------------------------------------------------- 指针

        private void OnCanvasPointerPressed(object sender, PointerRoutedEventArgs e)
        {
            // XAML 给的坐标已经是 DIP（逻辑单位），这里**不再换算**。
            Windows.Foundation.Point p = e.GetCurrentPoint(_canvas).Position;
            _host.PointerDown((float)p.X, (float)p.Y, PointerButton.Primary);

            // 焦点可能刚落到某个格子：让输入代理跟到插入符，输入法才有落点。
            _imeProxy.Focus(FocusState.Programmatic);
            _canvas.Invalidate();
        }

        private void OnCanvasPointerMoved(object sender, PointerRoutedEventArgs e)
        {
            Windows.Foundation.Point p = e.GetCurrentPoint(_canvas).Position;
            _host.PointerMove((float)p.X, (float)p.Y);
        }

        private void OnCanvasPointerReleased(object sender, PointerRoutedEventArgs e)
        {
            Windows.Foundation.Point p = e.GetCurrentPoint(_canvas).Position;
            _host.PointerUp((float)p.X, (float)p.Y);
            _canvas.Invalidate();
        }

        private void OnCanvasPointerWheelChanged(object sender, PointerRoutedEventArgs e)
        {
            // WinUI 3 的滚轮事件参数就是 PointerRoutedEventArgs，增量从
            // PointerPoint.Properties.MouseWheelDelta 取（±120 一档）。
            int delta = e.GetCurrentPoint(_canvas).Properties.MouseWheelDelta;
            Windows.Foundation.Point p = e.GetCurrentPoint(_canvas).Position;
            _host.Wheel((float)p.X, (float)p.Y, delta);
            _canvas.Invalidate();
        }

        // ---------------------------------------------------------------- 键盘

        private void OnImePreviewKeyDown(object sender, KeyRoutedEventArgs e)
        {
            int raw = (int)e.Key;

            if (raw == WinUiKeyMap.VkShift) _shiftDown = true;
            else if (raw == WinUiKeyMap.VkControl) _ctrlDown = true;
            else if (raw == WinUiKeyMap.VkMenu) _altDown = true;

            bool shift = _shiftDown;
            bool ctrl = _ctrlDown;
            bool alt = _altDown;

            // 纯修饰键本身不投递，交给系统改状态即可。
            if (WinUiKeyMap.IsModifier(raw)) return;

            // 剪贴板三件套：内核的剪贴板契约只有"读/写"两个口子，具体语义由宿主定。
            if (ctrl && !shift && !alt)
            {
                if (raw == (int)VirtualKey.C && TryCopyActiveCell())
                {
                    e.Handled = true;
                    return;
                }

                if (raw == (int)VirtualKey.X && TryCutActiveCell())
                {
                    e.Handled = true;
                    return;
                }

                if (raw == (int)VirtualKey.V && TryPasteIntoActiveCell())
                {
                    e.Handled = true;
                    return;
                }
            }

            KeyAction action = WinUiKeyMap.MapKey(raw);
            if (action != KeyAction.None)
            {
                // 功能键一律转内核并吞掉，绝不让它改动代理文本框（否则方向键会把代理里的字挪走）。
                _host.KeyDown(new KeyInfo(action, shift, ctrl, alt));
                e.Handled = true;
                return;
            }

            // 负对照那一路：桥关断时代理只读，直输的 ASCII 只能从键盘事件还原。
            // 桥开着时这条被 A 层的投递策略拒掉——否则同一个字符会被投两遍。
            if (!ctrl && !alt)
            {
                string? ch = WinUiKeyMap.PrintableFromKey(raw, shift);
                if (ch != null)
                {
                    _host.ImeKeyText(ch);
                    e.Handled = true;
                }
            }
        }

        private void OnImePreviewKeyUp(object sender, KeyRoutedEventArgs e)
        {
            int raw = (int)e.Key;
            if (raw == WinUiKeyMap.VkShift) _shiftDown = false;
            else if (raw == WinUiKeyMap.VkControl) _ctrlDown = false;
            else if (raw == WinUiKeyMap.VkMenu) _altDown = false;
        }

        private bool TryCopyActiveCell()
        {
            // 网格统一取值并消费宿主剪贴板出口；宿主只把 Ctrl+C 转成这一个调用。
            return _host.Grid.CopySelection();
        }

        private bool TryCutActiveCell()
        {
            // 返回值决定要不要吞掉这次按键：没有选中行 / 类型不支持剪切时不吞，
            // 与 Ctrl+C / Ctrl+V 两条分支同口径。
            return _host.Grid.CutSelection();
        }

        private bool TryPasteIntoActiveCell()
        {
            // 旧路径把文本塞进组合/正文通道，非编辑态会被网格丢掉；
            // 网格自己会判断"喂给正在编辑的格"还是"直接写回模型"。
            return _host.Grid.PasteFromClipboard();
        }

        // ---------------------------------------------------------------- 输入法代理

        private void OnImeTextChanged(object sender, TextChangedEventArgs e)
        {
            if (_resettingImeText) return;      // 是我们自己清空触发的，忽略
            if (_imeComposing) return;          // 组合中的改动走 TextCompositionChanged，别重复
            string text = _imeProxy.Text;
            if (text.Length == 0) return;

            // 无组合的纯文本变更 = 直接落盘的字符（英文直输）。
            // 投递与否由 A 层的策略裁决（代理只读时这条被拒——那时字符走键盘那一路）。
            _host.ImeText(text);
            ClearImeProxy();                     // 代理只是输入汇聚点、不驻留内容
            _canvas.Invalidate();
        }

        private void OnImeCompositionStarted(TextBox sender, TextCompositionStartedEventArgs e)
        {
            _imeComposing = true;
            _host.ImeComposition(SafeSubstring(sender.Text, e.StartIndex, e.Length), e.StartIndex);
        }

        private void OnImeCompositionChanged(TextBox sender, TextCompositionChangedEventArgs e)
        {
            _imeComposing = true;
            _host.ImeComposition(SafeSubstring(sender.Text, e.StartIndex, e.Length), e.StartIndex);
            _canvas.Invalidate();
        }

        private void OnImeCompositionEnded(TextBox sender, TextCompositionEndedEventArgs e)
        {
            _imeComposing = false;
            _host.ImeCommit(SafeSubstring(sender.Text, e.StartIndex, e.Length));
            ClearImeProxy();
            _canvas.Invalidate();
        }

        private void ClearImeProxy()
        {
            if (_imeProxy.Text.Length == 0) return;
            _resettingImeText = true;
            _imeProxy.Text = string.Empty;
            _resettingImeText = false;
        }

        /// <summary>
        /// 代理只读状态与桥状态同步。
        /// </summary>
        /// <remarks>
        /// 这是探针 FINDINGS 第 6 条那条坑的正式修法：桥关断时必须把代理置为只读，
        /// 只读之后代理不再产生 TextChanged，直输的 ASCII 只剩键盘事件这一条路，
        /// 同一个字符不会被投两遍。
        /// </remarks>
        private void SyncBridgeState()
        {
            _host.ImePolicy.SyncProxyReadOnly();
            bool readOnly = _host.ImePolicy.ProxyReadOnly;
            if (readOnly == _proxyReadOnly) return;
            _proxyReadOnly = readOnly;
            _imeProxy.IsReadOnly = readOnly;
        }

        private void OnCompositionStateChanged(bool composing)
        {
            // 组合开始/结束都会影响画面的可见内容，请一帧。
            // 组合串还在的时候才需要挪候选窗：内核在没有插入符时根本不发矩形，
            // 那份缓存可能是上一格的，所以"没在组合"时不去动它。
            if (composing) PositionImeProxy(_host.CaretDeviceRect, CurrentScale);
            _canvas.Invalidate();
        }

        private void OnCaretRectRequested(SKRect deviceRect)
        {
            // 插入符矩形的唯一生产者就是内核（A 层 OnCaretDeviceRect 转下来的）。
            // 这里直接用交下来的这一份，不读缓存、不重算几何、也不再乘除。
            PositionImeProxy(deviceRect, CurrentScale);
            _canvas.Invalidate();
        }

        /// <summary>
        /// 把隐藏输入法代理摆到内核给的插入符之下。
        /// </summary>
        /// <param name="caretDeviceRect">内核给的插入符矩形（设备像素）。</param>
        /// <param name="scale">设备像素 / 逻辑单位。</param>
        /// <remarks>
        /// 换算（设备像素 → DIP）只发生在 <see cref="WinUiImePlacement.TryGetProxyPointInDip"/>
        /// 这一处，除一次；拿不到可锚的插入符时**不动**代理——
        /// 把它丢回 (0,0) 的表现是候选窗钉在控件左上角，看起来像输入法坏了。
        /// </remarks>
        private void PositionImeProxy(SKRect caretDeviceRect, double scale)
        {
            if (!WinUiImePlacement.TryGetProxyPointInDip(caretDeviceRect, scale, out double x, out double y))
            {
                return;
            }

            if (x < 0) x = 0;
            if (y < 0) y = 0;

            Canvas.SetLeft(_imeProxy, x);
            Canvas.SetTop(_imeProxy, y);
        }

        private static string SafeSubstring(string s, int start, int length)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            if (start < 0) start = 0;
            if (start > s.Length) start = s.Length;
            if (length < 0) length = 0;
            if (start + length > s.Length) length = s.Length - start;
            return s.Substring(start, length);
        }

        // ---------------------------------------------------------------- 光标

        /// <summary>内核请求光标。映射不认识的类型时保持原样，不改画面。</summary>
        /// <param name="cursor">内核给的光标。</param>
        private void OnCursorRequested(UiCursor cursor)
        {
            InputCursor? mapped = MapCursor(cursor);
            if (mapped == null) return;

            // WinUI 3 上没有 UWP 那个 UIElement.Cursor，能落地的只有 ProtectedCursor
            // （Microsoft.UI.Xaml.UIElement.ProtectedCursor，类型是 Microsoft.UI.Input.InputCursor），
            // 而 ProtectedCursor 是**受保护**的：只能通过派生类自己访问。
            // 所以表面用 CursorSurface 这一层薄壳，光标由命中它的那个元素自己设——
            // 设在控件自己身上会被子元素覆盖，表现是"内核请求了手型，屏幕上还是箭头"。
            _canvas.ApplyCursor(mapped);
        }

        /// <summary>
        /// 内核光标 → WinUI 光标。
        /// </summary>
        /// <param name="cursor">内核给的光标。</param>
        /// <returns>映射出来的 WinUI 光标；映射不出来时 null（调用方保持原样）。</returns>
        /// <remarks>
        /// 口径取自 InputSystemCursorShape 的成员清单（WindowsAppSDK 1.7 实测）：
        /// 里面有 IBeam / SizeWestEast / SizeNorthSouth / Hand / Wait，
        /// 所以文本光标不需要像 UWP 那样退化成 Cross。
        /// </remarks>
        private static InputCursor? MapCursor(UiCursor cursor)
        {
            InputSystemCursorShape? shape = CursorShapeOf(cursor);
            if (shape == null) return null;
            return InputSystemCursor.Create(shape.Value);
        }

        /// <summary>内核光标 → WinUI 的系统光标形状。不认识的形状返回 null。</summary>
        /// <param name="cursor">内核给的光标。</param>
        /// <returns>系统光标形状；映射不出来时 null。</returns>
        private static InputSystemCursorShape? CursorShapeOf(UiCursor cursor)
        {
            switch (cursor)
            {
                case UiCursor.Default: return InputSystemCursorShape.Arrow;
                case UiCursor.Text: return InputSystemCursorShape.IBeam;
                case UiCursor.ResizeHorizontal: return InputSystemCursorShape.SizeWestEast;
                case UiCursor.ResizeVertical: return InputSystemCursorShape.SizeNorthSouth;
                case UiCursor.Hand: return InputSystemCursorShape.Hand;
                case UiCursor.Wait: return InputSystemCursorShape.Wait;
                default: return null;
            }
        }

        // ---------------------------------------------------------------- 弹层落点

        /// <inheritdoc />
        /// <remarks>
        /// <para>口径（一次都不许多）：</para>
        /// <list type="bullet">
        /// <item><description>主窗 <c>AppWindow.Position</c> 本来就是**设备像素**，直接用；</description></item>
        /// <item><description>控件在窗口里的位置（<c>TransformToVisual</c>）是 DIP，**乘一次** scale 变设备像素；</description></item>
        /// <item><description>内核的 DeviceRect 已是设备像素，A 层只把它**加**在这个原点上，不再乘。</description></item>
        /// </list>
        /// </remarks>
        public void GetSurfaceOrigin(out int screenX, out int screenY)
        {
            double scale = CurrentScale > 0 ? CurrentScale : 1.0;
            Windows.Foundation.Point originDip = ControlOriginInWindowDip();
            PointInt32 windowPosition = WindowPositionDevice();

            screenX = windowPosition.X + (int)Math.Round(originDip.X * scale, MidpointRounding.AwayFromZero);
            screenY = windowPosition.Y + (int)Math.Round(originDip.Y * scale, MidpointRounding.AwayFromZero);
        }

        /// <summary>控件所在主窗的左上角（设备像素）。拿不到时按 (0,0) 处理。</summary>
        private PointInt32 WindowPositionDevice()
        {
            AppWindow? window = TryGetAppWindow();
            if (window == null) return new PointInt32(0, 0);

            try
            {
                return window.Position;
            }
            catch (InvalidOperationException)
            {
                // 窗口还没就绪：弹层摆位是尽力而为，不该拖垮宿主。
                return new PointInt32(0, 0);
            }
        }

        /// <summary>
        /// 控件所在的顶层窗口句柄包装。
        /// </summary>
        /// <remarks>
        /// 控件不是 <see cref="Window"/>，没有现成的 AppWindow——
        /// 从 XamlRoot 的 ContentIslandEnvironment 拿 AppWindowId 再换，
        /// 这是 WindowsAppSDK 给"控件侧"留的那一条路（1.4 起）。
        /// </remarks>
        private AppWindow? TryGetAppWindow()
        {
            try
            {
                XamlRoot? root = XamlRoot;
                if (root == null) return null;

                // ContentIslandEnvironment 是 WinRT 的值类型（结构体），没有"为 null"这回事；
                // 它带出来的 AppWindowId 才是这台桌面窗口在 Win32 侧的身份。
                var environment = root.ContentIslandEnvironment;
                return AppWindow.GetFromWindowId(environment.AppWindowId);
            }
            catch (Exception)
            {
                // 非桌面宿主（打包/隔离环境）里这条随时可能不成立：拿不到就按 (0,0) 摆。
                return null;
            }
        }

        /// <summary>控件在窗口里的左上角（DIP，相对 XAML 根）。</summary>
        private Windows.Foundation.Point ControlOriginInWindowDip()
        {
            try
            {
                GeneralTransform? transform = TransformToVisual(null);
                if (transform == null) return new Windows.Foundation.Point(0, 0);
                return transform.TransformPoint(new Windows.Foundation.Point(0, 0));
            }
            catch (InvalidOperationException)
            {
                // 控件还没接上可视树：按 (0,0) 处理。
                return new Windows.Foundation.Point(0, 0);
            }
        }

        // ---------------------------------------------------------------- 焦点

        private void OnControlGotFocus(object sender, RoutedEventArgs e)
        {
            _host.FocusGrid();
            _imeProxy.Focus(FocusState.Programmatic);
            _canvas.Invalidate();
        }

        private void OnControlLostFocus(object sender, RoutedEventArgs e)
        {
            _host.BlurGrid();
            _host.CaptureLost();
            _canvas.Invalidate();
        }

        private void OnControlUnloaded(object sender, RoutedEventArgs e)
        {
            // 窗口隐藏/控件卸载：焦点与指针捕获都不能留着。
            _host.BlurGrid();
            _host.CaptureLost();
            // 本腿弹层窗口没有 Closed 回灌，且 Unloaded 不调 DisposeHost()；
            // 显式收内核层，顺带经 HidePopup() 把宿主弹层窗口关掉。
            _host.ClosePopup();
        }

        // ---------------------------------------------------------------- 剪贴板

        private void ClipboardSetSync(string text)
        {
            // 写是同步的（SetContent）。写完顺手把快照也更新，
            // 这样"自己复制的东西自己粘回来"一定对得上。
            _clipboardCache.Update(text);
            try
            {
                DataPackage package = new DataPackage();
                package.SetText(text ?? string.Empty);
                Clipboard.SetContent(package);
                Clipboard.Flush();     // 非打包进程把内容交还系统剪贴板，供别的应用粘走
            }
            catch (Exception)
            {
                // 剪贴板被别的进程锁住时不影响宿主：快照已写，
                // "模型收到值"这个语义已经满足。
            }
        }

        private void OnClipboardContentChanged(object? sender, object args)
        {
            PrefetchClipboardAsync();
        }

        /// <summary>
        /// 预取剪贴板内容到同步快照。
        /// </summary>
        /// <remarks>
        /// <para>
        /// WinUI 的剪贴板**读**是异步的（GetTextAsync），而内核契约里的剪贴板读是**同步**的。
        /// 阻抗失配的处置就是"订阅 ContentChanged 预取一份快照，同步读走快照"。
        /// </para>
        /// <para>
        /// **这条弥合有一个真实的窗口期**：外部程序改了剪贴板之后，
        /// 要到 ContentChanged 事件触发、预取完成，这中间的**一段时间**里快照还是旧内容，
        /// 此刻按 Ctrl+V 粘到的是**上一份**内容。这不是实现偷懒，
        /// 是同步契约 + 异步 API 的固有结果（探针 FINDINGS 第 1 条）。
        /// </para>
        /// </remarks>
        private async void PrefetchClipboardAsync()
        {
            try
            {
                DataPackageView view = Clipboard.GetContent();
                if (view != null && view.Contains(StandardDataFormats.Text))
                {
                    string? text = await view.GetTextAsync();
                    if (text != null) _clipboardCache.Update(text);
                }
            }
            catch (Exception)
            {
                // 读失败保留上一次快照值。
            }
        }

        // ---------------------------------------------------------------- 原生路径选择器

        /// <summary>
        /// 发起一次原生路径选择（<see cref="WinUiPropertyGridHost.PathPickerHandler"/> 的实现）。
        /// </summary>
        /// <param name="request">内核给出的请求。</param>
        /// <param name="callback">结果出口（已经是 A 层包好"回发起线程"的那一份）。</param>
        /// <returns>是否成功发起。</returns>
        /// <remarks>
        /// <para>
        /// <b>发起失败与取消的分界（本腿定死的口径）</b>：
        /// 拿不到窗口句柄、或者 new / 配置选择器这一段就抛 ⇒ 返回 false 且**不**投回调，
        /// 因为对话框一次都没有弹出来，此刻"用户取消"这个事实还没有发生过，
        /// 投一个 null 会让记账变成"点了一次、取消了一次"，而真相是"这次点击没走成"。
        /// 一旦走到 <see cref="CompleteFilePick"/> / <see cref="CompleteFolderPick"/>，就是已经弹过框了，
        /// 此后一切失败（含续体抛异常）一律按取消投一次 null——契约要的恰好一次在这种时候只能这么兑现。
        /// </para>
        /// <para>
        /// 活判据落在这一层而不是 A 层：A 层编在 netstandard2.0，看不见窗口，
        /// 只能判"委托在不在"；"此刻拿不拿得到句柄"只有壳层判得了。
        /// 代价是句柄临时拿不到时按钮已经画出去了、点下去是安全的 no-op，
        /// 换回的是"每帧一次窗口探测"不必发生。
        /// </para>
        /// <para>
        /// 这里**不等结果**：WinUI 3 的 DispatcherQueue 没有公开的嵌套泵原语，
        /// 造阻塞等待只有一种结局——续体排在被我们挡住的 UI 线程上，一起死锁。
        /// 所以发起即返回，结果由 <see cref="CompleteFilePick"/> / <see cref="CompleteFolderPick"/> 送回。
        /// </para>
        /// </remarks>
        private bool BeginPathPick(UiPathPickerRequest request, Action<string?> callback)
        {
            if (request == null) return false;
            if (callback == null) return false;
            if (!TryGetWindowHandle(out IntPtr hwnd)) return false;

            WinUiPathPickerOptions options;
            try
            {
                options = WinUiPathPickerLogic.Map(request);
            }
            catch (Exception)
            {
                return false;
            }

            try
            {
                if (options.IsDirectory)
                {
                    FolderPicker picker = new FolderPicker();
                    WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
                    foreach (string type in options.FileTypes) picker.FileTypeFilter.Add(type);
                    _ = CompleteFolderPick(picker, callback);
                    return true;
                }

                FileOpenPicker filePicker = new FileOpenPicker();
                WinRT.Interop.InitializeWithWindow.Initialize(filePicker, hwnd);
                foreach (string type in options.FileTypes) filePicker.FileTypeFilter.Add(type);
                _ = CompleteFilePick(filePicker, callback);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>等文件选择器回来，把路径交回回调。</summary>
        private async Task CompleteFilePick(FileOpenPicker picker, Action<string?> callback)
        {
            string? picked;
            try
            {
                var file = await picker.PickSingleFileAsync();

                // IStorageItem.Path 给的已经是本地绝对路径（反斜杠、可直接写回模型），
                // 不是 ms-appx:/// 那种 URI——这里不需要反解，也不该再加工。
                picked = file == null ? null : file.Path;
            }
            catch (Exception)
            {
                picked = null;
            }

            DeliverPickedPath(picked, callback);
        }

        /// <summary>等目录选择器回来，把路径交回回调。</summary>
        private async Task CompleteFolderPick(FolderPicker picker, Action<string?> callback)
        {
            string? picked;
            try
            {
                // PickSingleFolderAsync 返回的是**单个** IStorageFolder（实测：不是列表），
                // 取消时整个结果为 null。
                var folder = await picker.PickSingleFolderAsync();
                picked = folder == null ? null : folder.Path;
            }
            catch (Exception)
            {
                picked = null;
            }

            DeliverPickedPath(picked, callback);
        }

        /// <summary>把结果交给回调（回调由 A 层负责投回发起线程，这里不再自己 Enqueue 一次）。</summary>
        private void DeliverPickedPath(string? picked, Action<string?> callback)
        {
            // 宿主已经释放：编辑器和它的画笔一起没了，投回去就是往已释放对象上写。
            // 这是契约"恰好一次"在本腿唯一的例外，且只在消费者已经不存在时发生。
            if (_disposed) return;
            callback(picked);
        }

        /// <summary>
        /// 把一段工作投回 UI 线程（<see cref="WinUiPropertyGridHost.PathPickerThreadPost"/> 的实现）。
        /// </summary>
        /// <param name="work">要投的工作。</param>
        /// <returns>是否投进去了；false 时 A 层会就地执行，保证回调恰好一次。</returns>
        private bool EnqueueOnUiThread(Action work)
        {
            return _uiDispatcher.TryEnqueue(() => work());
        }

        /// <summary>
        /// 控件所在顶层窗口的 Win32 句柄。
        /// </summary>
        /// <param name="hwnd">句柄；拿不到时是 <see cref="IntPtr.Zero"/>。</param>
        /// <returns>是否拿到了句柄。</returns>
        /// <remarks>
        /// 取法与本腿弹层摆位那一条**同一个来源**（<see cref="TryGetAppWindow"/> 用的
        /// <c>XamlRoot.ContentIslandEnvironment.AppWindowId</c>）：控件不是 <see cref="Window"/>，
        /// 没有现成的句柄，只有这个"桌面窗口在 Win32 侧的身份"。
        /// 原生选择器必须先认这个句柄才弹得出来——实测本版本
        /// <c>FileOpenPicker</c> / <c>FolderPicker</c> 上都没有 <c>InitializeWithWindow</c> 方法
        /// （CS1061），窗口身份只能经 <c>WinRT.Interop.InitializeWithWindow.Initialize(object, IntPtr)</c>
        /// 这个静态入口打进去。
        /// </remarks>
        private bool TryGetWindowHandle(out IntPtr hwnd)
        {
            hwnd = IntPtr.Zero;
            try
            {
                XamlRoot? root = XamlRoot;
                if (root == null) return false;

                Microsoft.UI.WindowId id = root.ContentIslandEnvironment.AppWindowId;
                hwnd = Microsoft.UI.Win32Interop.GetWindowFromWindowId(id);
                return hwnd != IntPtr.Zero;
            }
            catch (Exception)
            {
                // 未加载 / 非桌面宿主：按"发起失败"处理，不抛出去打断指针派发链。
                hwnd = IntPtr.Zero;
                return false;
            }
        }

        // ---------------------------------------------------------------- 生命周期

        /// <summary>释放本控件持有的资源（弹层窗口、剪贴板订阅、帧泵、内核与网格）。</summary>
        public void DisposeHost()
        {
            if (_disposed) return;
            _disposed = true;

            _timer.Stop();
            _timer.Tick -= OnTimerTick;

            Clipboard.ContentChanged -= OnClipboardContentChanged;

            // 逻辑侧订阅的是窗口自己的 ItemPicked 事件；窗口一 Dispose，
            // 画布上的事件处理就一起摘了（见 WinUiPopupLayer.Dispose），这里不重复摘。
            _popupWindow.Dispose();

            _systemTheme?.Dispose();
            _host.DisposeGrid();
            _host.Dispose();
        }

        /// <summary>
        /// 自绘表面的薄壳：唯一的用途是把**受保护**的 <c>UIElement.ProtectedCursor</c>
        /// 暴露成一个小方法给宿主调用。
        /// </summary>
        /// <remarks>
        /// WinUI 3 没有 UWP 的 <c>UIElement.Cursor</c>，能落地的只有 <c>ProtectedCursor</c>，
        /// 而它是 protected —— 只能通过派生类自己访问（CS1540），所以这里派生一层。
        /// 除此之外它不加任何行为：不改绘制、不改命中、不改尺寸。
        /// </remarks>
        private sealed class CursorSurface : SKXamlCanvas
        {
            /// <summary>设置本表面自己的光标。</summary>
            /// <param name="cursor">WinUI 光标；null 时清空覆盖，回到继承来的光标。</param>
            public void ApplyCursor(InputCursor? cursor)
            {
                ProtectedCursor = cursor;
            }
        }
    }
}
