// Uno 宿主适配 · **框架壳层**（B 层）。
//
// 这一层薄到只剩"翻译"：Uno 的事件 → 内核的归一化输入；内核的出口 → Uno 的表面、弹层、剪贴板。
// 业务逻辑一行也没有——它全在 A 层（OODD.Ui.Hosts.Uno.Core）里，
// 于是七条宿主腿看到的行为是同一份内核算出来的。
//
// 分层纪律：
//   1. 本文件**不出现任何内核几何计算**：坐标换算一律走 UnoHostGeometry（纯函数，可被无头测试直接调用）。
//   2. 本控件**不实现 IDisposable**：Uno 5.6.99 的 Microsoft.UI.Xaml.FrameworkElement
//      已经自带一个 public void Dispose() { throw new NotImplementedException(); }
//      （反编译 Uno.UI.dll 核实），我们再声明同名方法会撞 CS0108 隐藏告警；
//      而一旦框架内部通过 IDisposable 走到基类那个方法上就是运行时炸。
//      释放入口因此改名 DisposeHost()，由 Unloaded 调用。
//
// 坐标口径（全工程只在这一层与 UnoHostGeometry 里出现一次换算）：
//   · SKXamlCanvas 在 IgnorePixelScaling=false 时交给我们的是**设备像素**的表面，
//     且它**没有**把缩放预乘进 CTM（反编译 SkiaSharp.Views.Windows.dll 的 Skia 运行时核实：
//     只有 IgnorePixelScaling=true 时才 canvas.Scale(dpi)），
//     所以基座替它乘一次 scale（A 层 CanvasPreScaled 恒为 false）；
//   · Uno 给的指针坐标本来就是 DIP（逻辑坐标），进来之后**不再除 scale**
//     ——再除一次就是换算两遍，"200% 下点击命中偏下的一格"正是这么来的；
//   · 设备像素矩形（脏区、插入符、弹层）由内核产出，宿主摆放时各除一次 scale，
//     而且**只在摆放那一处**除（UnoHostGeometry.ToLogicalX/ToLogicalY）。
//
// 输入法这条腿的**实测**限制（全部经 ilspycmd 反编译核实，报告里也写了）：
//   · Uno 5.6.99 的 Microsoft.UI.Xaml flavor **没有** Microsoft.UI.Xaml.Input.TextCompositionManager
//     （探针 README/FINDINGS 里写的那条是错的）；
//   · UIElement 上**没有** TextInput 事件（CharacterReceived 在 __SKIA__ 上是 [NotImplemented]）；
//   · TextBox.TextCompositionStarted/Changed/Ended 在 __SKIA__ 上挂着
//     [NotImplemented("__SKIA__")]，在这个头上根本不会触发；
//   · 结论：本头能用的唯一文字通道是**隐藏原生代理**——Skia.Wpf 头的 TextBox 原生视图
//     就是真的 WPF TextBox（反编译 Uno.UI.Runtime.Skia.Wpf.dll：WpfTextViewTextBox : System.Windows.Controls.TextBox），
//     系统的输入法会直接组合进它，我们从它的 TextChanged 里做差分取回正文。

using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using OODD.PropertyGrid;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Editors;
using OODD.Ui.Input;
using SkiaSharp;
using SkiaSharp.Views.Windows;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;

namespace OODD.Ui.Hosts.Uno
{
    /// <summary>
    /// 属性网格的 Uno 宿主控件。内部是一块自绘表面 + 一个隐藏的输入法代理 + 一块独立弹层，
    /// 控件本身不画任何属性内容——画面全部来自内核。
    /// </summary>
    public sealed class UnoPropertyGridControl : Grid
    {
        /// <summary>时钟节拍。100ms 足够盖住内核插入符的闪烁周期。</summary>
        private const double TickMs = 100.0;

        private readonly UnoPropertyGridHost _host;
        private readonly SKXamlCanvas _canvas = new SKXamlCanvas();
        private readonly Canvas _overlay = new Canvas();
        private readonly TextBox _imeProxy = new TextBox();
        private readonly Popup _popup = new Popup();
        private readonly Canvas _popupContent = new Canvas();
        private readonly DispatcherTimer _timer = new DispatcherTimer();

        private double _scale = 1.0;
        private bool _invalidated = true;
        private bool _rendering;
        private bool _firstPaint = true;
        private bool _proxySelfWrite;
        private string _proxyText = string.Empty;
        private bool _bridgeEnabled = true;
        private bool _shift;
        private bool _ctrl;
        private bool _alt;
        private bool _disposed;
        private bool _popupSyncing;
        private IReadOnlyList<string>? _popupItems;
        private SKRect _popupLogical = SKRect.Empty;
        private PopupRequest? _popupRequest;

        // 构造时（UI 线程）捕获的调度队列：路径选择器的续体靠它把结果投回发起线程。
        // 取不到时（极少数无头/非 UI 线程构造）PostToUiThread 退化为同线程直投。
        private readonly Microsoft.UI.Dispatching.DispatcherQueue? _dispatcherQueue;

        /// <summary>构造控件，并用它自建一个属性网格。</summary>
        /// <param name="root">被描述的根对象。</param>
        public UnoPropertyGridControl(object root)
            : this(new UnoPropertyGridHost(root))
        {
        }

        /// <summary>构造控件，承载已有的属性网格。</summary>
        /// <param name="grid">被承载的属性网格。</param>
        public UnoPropertyGridControl(PropertyGridWidget grid)
            : this(new UnoPropertyGridHost(grid ?? throw new ArgumentNullException(nameof(grid))))
        {
        }

        /// <summary>构造控件，承载已有的纯逻辑宿主。</summary>
        /// <param name="host">纯逻辑宿主。</param>
        private UnoPropertyGridControl(UnoPropertyGridHost host)
        {
            _host = host;

            // ---------- 宿主出口接到 Uno 上 ----------
            _host.InvalidateRequested = OnInvalidateRequested;
            _host.RepaintRequested += () => OnInvalidateRequested(SKRectI.Empty);
            _host.CursorRequested = OnCursorRequested;
            _host.PopupRequested = OnPopupRequested;
            _host.PopupClosedRequested = OnPopupClosedRequested;
            _host.CaretRectRequested = OnCaretRectRequested;
            _host.ClipboardGet = UnoClipboard.GetText;
            _host.ClipboardSet = UnoClipboard.SetText;
            _host.CompositionStateChanged = OnCompositionStateChanged;

            // ---------- 路径选择器（异步委托 + 回投钩子） ----------
            // 取证结论：本腿 head（Uno.WinUI 5.6.99 的 Skia.Wpf 桌面头）上
            // FileOpenPicker.PickSingleFileAsync / FolderPicker.PickSingleFolderAsync 是实现的
            // （无 [NotImplemented]，由 uno.winui.runtime.skia.wpf 的 FileOpenPickerExtension /
            // FolderPickerExtension 走 win32 原生对话框）。是真功能，所以这里**注入**委托；
            // 换到取证为"挑不了"的 head 上，正确做法是不注入（委托留 null ⇒ CanPick false ⇒ 不画按钮）。
            _dispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
            _host.PathPickerHandler = BeginPickPath;
            _host.UiThreadPost = PostToUiThread;

            // 勾选态变了要重画弹层：flags 勾一位之后弹层还开着，
            // 这一腿每一行是一个 TextBlock（建好就固化了文字），不重建就停在旧标记。
            _host.Events.Popups.ContentChanged += OnPopupContentChanged;

            // ---------- 表面 ----------
            // IgnorePixelScaling=false：SKXamlCanvas 交给我们的是设备像素的 SKSurface，
            // 缩放由基座在 RenderFrame 里乘一次（契约第 2 条），不让它自己先乘一遍。
            _canvas.IgnorePixelScaling = false;
            _canvas.HorizontalAlignment = HorizontalAlignment.Stretch;
            _canvas.VerticalAlignment = VerticalAlignment.Stretch;
            _canvas.PaintSurface += OnPaintSurface;
            Children.Add(_canvas);

            // ---------- 输入法代理（隐藏原生代理） ----------
            _overlay.HorizontalAlignment = HorizontalAlignment.Stretch;
            _overlay.VerticalAlignment = VerticalAlignment.Stretch;
            _overlay.IsHitTestVisible = false;      // 代理不吃鼠标，指针事件全部落到表面
            _imeProxy.Width = 18.0;
            _imeProxy.Height = 18.0;
            _imeProxy.Opacity = 0.01;
            _imeProxy.IsTabStop = true;
            _imeProxy.Text = string.Empty;
            _imeProxy.TextChanged += OnImeProxyTextChanged;
            _overlay.Children.Add(_imeProxy);
            Children.Add(_overlay);

            // ---------- 独立弹层 ----------
            // Popup 落在 XamlRoot.VisualTree.PopupRoot 这一独立视觉层上，
            // 画在窗口合成层里，不会被我们的表面裁——正是重量层要的差别。
            // Popup.ShouldConstrainToRootBounds 在 Uno 5.6.99 的 Skia 头上是
            // [NotImplemented("__SKIA__")]，所以本控件不写它（写了只会得到一条 Uno0001）。
            _popup.Child = _popupContent;
            _popup.PlacementTarget = this;
            _popup.IsLightDismissEnabled = true;
            _popup.Closed += OnPopupClosed;
            // 0.33：弹层表面跟随内核当前主题——深色下不再必白。
            _popupContent.Background = new SolidColorBrush(ToPlatform(_host.Root.Theme.SurfaceColor));
            _popupContent.PointerPressed += OnPopupPointerPressed;
            // 抢焦点的 Popup 吃掉滚轮，到不了主表面；交给内核按弹层语义处置。
            _popupContent.PointerWheelChanged += OnPopupPointerWheelChanged;

            // ---------- 输入 ----------
            PointerPressed += OnPointerPressed;
            PointerMoved += OnPointerMoved;
            PointerReleased += OnPointerReleased;
            PointerWheelChanged += OnPointerWheelChanged;
            // handledEventsToo=true：代理 TextBox 会把功能键标成已处理，
            // 但插入符移动/Tab 移焦这些必须照样进内核，否则键盘导航在这条腿上直接残废。
            AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(OnKeyDown), true);
            AddHandler(UIElement.KeyUpEvent, new KeyEventHandler(OnKeyUp), true);

            _timer.Interval = TimeSpan.FromMilliseconds(TickMs);
            _timer.Tick += OnTimerTick;

            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        /// <summary>纯逻辑宿主。宿主想直接跟内核说话时从这儿拿。</summary>
        public UnoPropertyGridHost Host
        {
            get { return _host; }
        }

        private UnoSystemThemeBridge? _systemTheme;

        /// <summary>
        /// 跟随系统深浅色（默认不启用；启用后内核主题随 UISettings 的背景亮度切换）。
        /// 与 <c>UseModernTheme</c>（宿主基类）互斥、后调者生效。
        /// 平台事件是否真的触发、开着弹层中途变色是否跟着换，归真机清单（U11）。
        /// </summary>
        public void UseSystemTheme()
        {
            if (_systemTheme == null)
            {
                _systemTheme = new UnoSystemThemeBridge(_host);
            }
            _systemTheme.Start();
        }

        /// <summary>内核语义色（SKColor）→ 平台色。0.33 批：原生弹层/下拉不再硬编码白色。</summary>
        private static Windows.UI.Color ToPlatform(SKColor color)
        {
            return Windows.UI.Color.FromArgb(color.Alpha, color.Red, color.Green, color.Blue);
        }

        /// <summary>
        /// 输入法代理桥是否接通。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 关掉它就是**负对照**：代理被置为只读（收不到任何文字），
        /// 字符改由按键合成这条路进来。
        /// </para>
        /// <para>
        /// 两条路必须**互斥**，否则同一个英文字母会被投递两次
        /// （一次来自代理的 TextChanged，一次来自按键合成）——
        /// 这正是 WinUI 那条腿踩过的坑：桥关掉后代理还留着可写状态。
        /// 所以这里的 setter 一定会把代理的可写状态与代理里的残留文字一起收掉。
        /// </para>
        /// </remarks>
        public bool ImeBridgeEnabled
        {
            get { return _bridgeEnabled; }
            set
            {
                if (_bridgeEnabled == value) return;
                _bridgeEnabled = value;
                SyncImeProxyState();
            }
        }

        /// <summary>
        /// 释放宿主持有的原生资源。
        /// </summary>
        /// <remarks>
        /// 入口改名叫 <c>DisposeHost()</c> 而不是 <c>Dispose()</c>：
        /// Uno 5.6.99 的 <c>Microsoft.UI.Xaml.FrameworkElement</c> 已经自带一个
        /// <c>public void Dispose() { throw new NotImplementedException(); }</c>，
        /// 我们再声明同名方法会撞 CS0108，而框架内部一旦通过 IDisposable 走到基类那个方法上
        /// 就是运行时炸。详见文件头注释。
        /// </remarks>
        public void DisposeHost()
        {
            if (_disposed) return;
            _disposed = true;

            _timer.Stop();
            _timer.Tick -= OnTimerTick;
            _canvas.PaintSurface -= OnPaintSurface;
            _imeProxy.TextChanged -= OnImeProxyTextChanged;
            _popup.Closed -= OnPopupClosed;
            _popupContent.PointerPressed -= OnPopupPointerPressed;

            _popup.IsOpen = false;
            _systemTheme?.Dispose();
            _host.DisposeGrid();
            _host.Dispose();
        }

        // ---------- 生命周期 ----------

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            // 焦点必须落在代理上：这是这个运行时唯一的键盘入口，也是输入法候选窗的锚点。
            _imeProxy.Focus(FocusState.Programmatic);
            _firstPaint = true;
            _invalidated = true;
            _canvas.Invalidate();
            _timer.Start();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            DisposeHost();
        }

        // ---------- 绘制 ----------

        private void OnPaintSurface(object? sender, SKPaintSurfaceEventArgs e)
        {
            bool force = _firstPaint;
            _firstPaint = false;

            // 空闲停表：内核不要帧、也没有脏区，就不出帧。
            if (!force && !_invalidated) return;

            ApplyScale(e.Info.Width);

            // 唯一的绘制入口：基座在这里替我们乘一次 scale（CanvasPreScaled 恒为 false）。
            // _rendering 守卫：绘制过程中若有控件再次请求 Invalidate，SKXamlCanvas 会同步
            // 重入本回调导致栈溢出；这里先把标志记下，离开绘制栈后再申请下一帧。
            _rendering = true;
            try
            {
                _host.RenderTo(e.Surface.Canvas, e.Info.Width, e.Info.Height, (float)_scale);
            }
            finally
            {
                _rendering = false;
            }

            bool requestedDuringRender = _invalidated;
            _invalidated = false;
            if (requestedDuringRender) _canvas.Invalidate();
        }

        /// <summary>
        /// 取当前缩放：表面设备像素 / 控件逻辑宽度。
        /// </summary>
        /// <remarks>
        /// 之所以用"量出来的"而不是"查出来的"：SKXamlCanvas 的表面尺寸是
        /// <c>(int)(ActualWidth * _canvas.Dpi)</c>，它用的 dpi 是它自己的那份
        /// （DisplayInformation.LogicalDpi/96）；XamlRoot.RasterizationScale 未必与它一致。
        /// 用设备像素除以逻辑宽度量出来的那个比例，才是这块表面真正的比例。
        /// 排版没完成（ActualWidth 还是 0）时退回到 XamlRoot → 画布 Dpi → DisplayInformation。
        /// </remarks>
        private void ApplyScale(int deviceWidth)
        {
            double s = 0.0;
            double actual = ActualWidth;
            if (actual > 0.0 && deviceWidth > 0) s = deviceWidth / actual;
            if (s <= 0.0)
            {
                XamlRoot? root = XamlRoot;
                if (root != null) s = root.RasterizationScale;
            }
            if (s <= 0.0) s = _canvas.Dpi;
            if (s <= 0.0) s = 1.0;
            _scale = s;
        }

        private void OnTimerTick(object? sender, object e)
        {
            if (_host.Tick(TickMs)) _canvas.Invalidate();
        }

        private void OnInvalidateRequested(SKRectI dirtyPixelRect)
        {
            // 脏区是设备像素。这里置一个"要重画"的标志，真正重画由表面的合成循环驱动。
            // 若此刻正在上一帧的绘制回调里（SKXamlCanvas.Invalidate 会同步重入 OnPaintSurface），
            // 就不再就地再调一次 Invalidate，否则会递归到栈溢出；下一帧由 _rendering 守卫补上。
            _invalidated = true;
            if (_rendering) return;
            _canvas.Invalidate();
        }

        private void OnCursorRequested(UiCursor cursor)
        {
            // Uno 的光标是受保护属性，只能从控件内部设。
            ProtectedCursor = CursorOf(cursor);
        }

        // 光标类型在 Uno 5.6.99 里住在 Microsoft.UI.Input（实测：反射扫 Uno.UI.dll，
        // InputSystemCursor / InputSystemCursorShape 都不在 WinUI 3 的
        // Microsoft.UI.Xaml.Input 下），所以这里写全名，不加 using 以免与
        // Microsoft.UI.Xaml.Input 里的 PointerPoint 撞名。
        private static Microsoft.UI.Input.InputSystemCursor CursorOf(UiCursor cursor)
        {
            switch (cursor)
            {
                case UiCursor.Text:
                    return Microsoft.UI.Input.InputSystemCursor.Create(Microsoft.UI.Input.InputSystemCursorShape.IBeam);
                case UiCursor.ResizeHorizontal:
                    return Microsoft.UI.Input.InputSystemCursor.Create(Microsoft.UI.Input.InputSystemCursorShape.SizeWestEast);
                case UiCursor.ResizeVertical:
                    return Microsoft.UI.Input.InputSystemCursor.Create(Microsoft.UI.Input.InputSystemCursorShape.SizeNorthSouth);
                case UiCursor.Hand:
                    return Microsoft.UI.Input.InputSystemCursor.Create(Microsoft.UI.Input.InputSystemCursorShape.Hand);
                case UiCursor.Wait:
                    return Microsoft.UI.Input.InputSystemCursor.Create(Microsoft.UI.Input.InputSystemCursorShape.Wait);
                default:
                    return Microsoft.UI.Input.InputSystemCursor.Create(Microsoft.UI.Input.InputSystemCursorShape.Arrow);
            }
        }

        // ---------- 指针 ----------

        // 按钮位的优先级翻译在 UnoKeyMap.ToPointerButton（纯函数，无头可测）。

        private void OnPointerPressed(object? sender, PointerRoutedEventArgs e)
        {
            Microsoft.UI.Input.PointerPoint p = e.GetCurrentPoint(this);
            Microsoft.UI.Input.PointerPointProperties pr = p.Properties;
            PointerButton b = UnoKeyMap.ToPointerButton(
                pr.IsLeftButtonPressed, pr.IsRightButtonPressed, pr.IsMiddleButtonPressed);

            // Uno 给的坐标本来就是 DIP（逻辑坐标）：这里只做一次类型收窄，不做第二次 DPI 换算。
            _host.PointerDown((float)p.Position.X, (float)p.Position.Y, b);

            // 焦点永远交给代理：它是这个运行时唯一的键盘入口。
            _imeProxy.Focus(FocusState.Programmatic);
        }

        private void OnPointerMoved(object? sender, PointerRoutedEventArgs e)
        {
            Microsoft.UI.Input.PointerPoint p = e.GetCurrentPoint(this);
            _host.PointerMove((float)p.Position.X, (float)p.Position.Y);
        }

        private void OnPointerReleased(object? sender, PointerRoutedEventArgs e)
        {
            Microsoft.UI.Input.PointerPoint p = e.GetCurrentPoint(this);
            _host.PointerUp((float)p.Position.X, (float)p.Position.Y);
        }

        private void OnPointerWheelChanged(object? sender, PointerRoutedEventArgs e)
        {
            Microsoft.UI.Input.PointerPoint p = e.GetCurrentPoint(this);
            _host.Wheel((float)p.Position.X, (float)p.Position.Y, p.Properties.MouseWheelDelta);
        }

        private void OnPopupPointerWheelChanged(object sender, PointerRoutedEventArgs e)
        {
            // 弹层抢焦点时滚轮到不了主表面；内核按弹层当前内容决定滚窗口还是关层。
            Microsoft.UI.Input.PointerPoint p = e.GetCurrentPoint(_popupContent);
            _host.Wheel((float)p.Position.X, (float)p.Position.Y, p.Properties.MouseWheelDelta);
            e.Handled = true;
        }

        // ---------- 键盘 ----------

        // 键码 → 归一化按键 / 正文 的两张表在 UnoKeyMap（纯函数，无头可测）。
        // 这里只保留"哪个修饰键按下/松开"这份状态，它是控件自己的瞬时状态，不是翻译表。

        private void OnKeyUp(object sender, KeyRoutedEventArgs e)
        {
            TrackModifiers(e.Key, false);
        }

        private void OnKeyDown(object sender, KeyRoutedEventArgs e)
        {
            VirtualKey key = e.Key;
            TrackModifiers(key, true);

            if (UnoKeyMap.TryMap(key, out KeyAction action))
            {
                _host.KeyDown(new KeyInfo(action, _shift, _ctrl, _alt));
                e.Handled = true;
                return;
            }

            if (_ctrl)
            {
                switch (key)
                {
                    case VirtualKey.Z:
                        // 内核约定：Ctrl 是撤销，Ctrl+Shift 是重做（归一化输入里没有字母键）。
                        _host.KeyDown(new KeyInfo(KeyAction.None, _shift, true, _alt));
                        e.Handled = true;
                        return;
                    case VirtualKey.C:
                        CopyToClipboard();
                        e.Handled = true;
                        return;
                    case VirtualKey.X:
                        CutToClipboard();
                        e.Handled = true;
                        return;
                    case VirtualKey.V:
                        PasteFromClipboard();
                        e.Handled = true;
                        return;
                    default:
                        return;
                }
            }

            // 桥开着时字符来自原生代理控件（KeyDown 再合成一份就是双写）；
            // 桥关掉时（负对照）代理是只读的，字符只能走这条合成路。
            if (!_bridgeEnabled && UnoKeyMap.TryChar(key, _shift, out string text))
            {
                _host.ImeText(text);
                e.Handled = true;
            }
        }

        private void TrackModifiers(VirtualKey key, bool down)
        {
            if (UnoKeyMap.IsShiftKey(key)) _shift = down;
            else if (UnoKeyMap.IsControlKey(key)) _ctrl = down;
            else if (UnoKeyMap.IsAltKey(key)) _alt = down;
        }

        // ---------- 剪贴板 ----------

        private void CopyToClipboard()
        {
            // 与其余宿主同一条路径：网格按 IUiValueChannel 取文本、走宿主剪贴板出口。
            _host.Grid.CopySelection();
        }

        private void CutToClipboard()
        {
            // 剪切走网格的统一语义，壳层不自己复制文本、也不自己复位模型。
            _host.Grid.CutSelection();
        }

        private void PasteFromClipboard()
        {
            _host.Grid.PasteFromClipboard();
        }

        // ---------- 路径选择器 ----------

        /// <summary>
        /// A 层委托的真实现：new 原生选择器、发起、await，把结果转成普通字符串交回回调。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 与 WinUI 腿的关键差别（取证得出）：Uno 的 Skia.Wpf 头里 FileOpenPickerExtension /
        /// FolderPickerExtension 直接用 <c>Microsoft.Win32.OpenFileDialog</c> /
        /// 原生文件夹浏览对话框，**不需要** InitializeWithWindow(picker, hwnd) 那一步，
        /// 所以本方法不碰窗口句柄。
        /// </para>
        /// <para>
        /// 起始目录与标题在本头喂不进去（WinRT 选择器只有 SuggestedStartLocation 已知文件夹枚举，
        /// 无任意路径 / 标题入口，见 UnoPathPickerOptions 的反编译备注），故刻意不喂。
        /// </para>
        /// <para>
        /// 语义定死：<c>operation = picker.PickSingleFileAsync()</c> 会同步跑 ValidateConfiguration，
        /// 拿不到 operation 就是发起失败 ⇒ 返回 false 且绝不回调（契约"返回 false ⇒ 不得调用 callback"）；
        /// 一旦拿到 operation（发起成功），BeginPick 已承诺回调恰好一次，此后即便续体抛异常也只能
        /// 按"取消"投一次 null，不能回头改成返回 false。
        /// </para>
        /// </remarks>
        /// <param name="request">内核请求。</param>
        /// <param name="callback">A 层包过"投回 UI 线程"的结果出口。</param>
        /// <returns>是否成功发起。</returns>
        private bool BeginPickPath(UiPathPickerRequest request, Action<string?> callback)
        {
            UnoPathPickerOptions options = UnoPathPickerLogic.Map(request);

            if (options.IsFile)
            {
                FileOpenPicker picker = new FileOpenPicker();
                for (int i = 0; i < options.FileTypeFilter.Count; i++)
                {
                    picker.FileTypeFilter.Add(options.FileTypeFilter[i]);
                }

                Windows.Foundation.IAsyncOperation<StorageFile?> operation;
                try
                {
                    operation = picker.PickSingleFileAsync();
                }
                catch
                {
                    return false;
                }

                DeliverFile(operation, callback);
                return true;
            }

            FolderPicker folderPicker = new FolderPicker();
            Windows.Foundation.IAsyncOperation<StorageFolder?> folderOperation;
            try
            {
                folderOperation = folderPicker.PickSingleFolderAsync();
            }
            catch
            {
                return false;
            }

            DeliverFolder(folderOperation, callback);
            return true;
        }

        private async void DeliverFile(Windows.Foundation.IAsyncOperation<StorageFile?> operation, Action<string?> callback)
        {
            string? path;
            try
            {
                StorageFile? file = await operation;
                path = file == null ? null : file.Path;
            }
            catch
            {
                path = null;   // 发起已成 ⇒ 投一次 null 当取消（见 BeginPickPath 的语义备注）
            }
            callback(path);
        }

        private async void DeliverFolder(Windows.Foundation.IAsyncOperation<StorageFolder?> operation, Action<string?> callback)
        {
            string? path;
            try
            {
                StorageFolder? folder = await operation;
                path = folder == null ? null : folder.Path;
            }
            catch
            {
                path = null;
            }
            callback(path);
        }

        /// <summary>把一段工作投回发起线程（Uno 的 DispatcherQueue）；取不到队列时同线程直投。</summary>
        private void PostToUiThread(Action action)
        {
            Microsoft.UI.Dispatching.DispatcherQueue? queue = _dispatcherQueue;
            if (queue != null && queue.TryEnqueue(() => action())) return;
            action();
        }

        // ---------- 输入法代理 ----------

        /// <summary>
        /// 代理的可写状态与桥状态同步。
        /// </summary>
        /// <remarks>
        /// 桥关掉时代理必须是**只读**的：只读代理收不到输入法的组合，
        /// 也收不到用户敲的字符，于是字符只剩按键合成这一条路——
        /// 两条路互斥，同一个字符不会被投递两次。
        /// </remarks>
        private void SyncImeProxyState()
        {
            bool wantReadOnly = !_bridgeEnabled;
            if (_imeProxy.IsReadOnly != wantReadOnly) _imeProxy.IsReadOnly = wantReadOnly;
            if (wantReadOnly) ClearProxy();
        }

        private void OnImeProxyTextChanged(object sender, TextChangedEventArgs e)
        {
            if (_proxySelfWrite) return;

            string now = _imeProxy.Text ?? string.Empty;
            string inserted = InsertedRegion(_proxyText, now);
            _proxyText = now;

            if (!_bridgeEnabled)
            {
                // 负对照：代理里落的东西一律不进内核（它同时是只读的，输入法根本组合不进来）。
                ClearProxy();
                return;
            }

            if (inserted.Length == 0) return;

            // 这个运行时没有组合区回调（见文件头注释）：原生文本视图里冒出来的
            // 非 ASCII 就是输入法提交的结果，ASCII 则是直接键入。
            string committed = FilterNonAscii(inserted);
            if (committed.Length > 0)
            {
                _host.ImeCommit(committed);
            }
            else
            {
                _host.ImeText(inserted);
            }

            ClearProxy();
        }

        private void ClearProxy()
        {
            _proxySelfWrite = true;
            _imeProxy.Text = string.Empty;
            _proxyText = string.Empty;
            _proxySelfWrite = false;
        }

        /// <summary>
        /// 前后缀相同的差分：拿到本次真正插入的区段
        /// （输入法把拼音换成汉字时，被替换掉的拼音段会被正确跳过）。
        /// </summary>
        private static string InsertedRegion(string before, string after)
        {
            int p = 0;
            int max = Math.Min(before.Length, after.Length);
            while (p < max && before[p] == after[p]) p++;

            int s = 0;
            while (s < after.Length - p && s < before.Length - p
                   && before[before.Length - 1 - s] == after[after.Length - 1 - s]) s++;

            int len = after.Length - p - s;
            return len <= 0 ? string.Empty : after.Substring(p, len);
        }

        private static string FilterNonAscii(string s)
        {
            System.Text.StringBuilder? sb = null;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c < (char)0x80) continue;
                if (sb == null) sb = new System.Text.StringBuilder();
                sb.Append(c);
                if (char.IsHighSurrogate(c) && i + 1 < s.Length) sb.Append(s[++i]);
            }
            return sb == null ? string.Empty : sb.ToString();
        }

        private void OnCompositionStateChanged(bool composing)
        {
            // 这个头上没有组合区回调，所以组合态的变化只能由内核这一侧报过来。
            // 组合中的时候把代理摆到插入符处——它是候选窗的锚。
            if (composing) _imeProxy.Focus(FocusState.Programmatic);
        }

        private void OnCaretRectRequested(SKRect deviceRect)
        {
            // 内核给的是设备像素；Canvas 的附加属性是 DIP：除法只发生在 UnoImePlacement 那一处。
            // 代理就摆在这块表面里，所以表面原点是 (0,0)——原点参数留着，
            // 是因为它是这条换算链的一部分，去掉它就得在别处补一次加法。
            double x, y;
            if (!UnoImePlacement.TryGetProxyAnchor(deviceRect, _scale, 0.0, 0.0, out x, out y)) return;

            Canvas.SetLeft(_imeProxy, x);
            Canvas.SetTop(_imeProxy, y);
        }

        // ---------- 弹层 ----------

        private void OnPopupRequested(PopupRequest request)
        {
            // DeviceRect 是设备像素，Popup 的偏移是逻辑像素：除一次 scale 得到摆放矩形。
            // 除法只发生在这里——摆放这一处。
            double s = _scale > 0.0 ? _scale : 1.0;
            _popupLogical = new SKRect(
                (float)UnoHostGeometry.ToLogicalX(request.DeviceRect.Left, s),
                (float)UnoHostGeometry.ToLogicalY(request.DeviceRect.Top, s),
                (float)UnoHostGeometry.ToLogicalX(request.DeviceRect.Right, s),
                (float)UnoHostGeometry.ToLogicalY(request.DeviceRect.Bottom, s));

            _popupItems = request.Items;
            _popupRequest = request;
            BuildPopupRows(request, _host.Events.Popups.DisplayedIndex);

            _popup.Width = _popupLogical.Width;
            _popup.Height = _popupLogical.Height;
            _popup.HorizontalOffset = _popupLogical.Left;
            _popup.VerticalOffset = _popupLogical.Top;
            if (!_popup.IsOpen) _popup.IsOpen = true;
        }

        private void OnPopupClosedRequested()
        {
            if (_popupSyncing) return;
            _popupSyncing = true;
            try
            {
                if (_popup.IsOpen) _popup.IsOpen = false;
                _popupItems = null;
                _popupRequest = null;
            }
            finally
            {
                _popupSyncing = false;
            }
        }

        private void OnPopupClosed(object? sender, object e)
        {
            if (_popupSyncing) return;
            _popupSyncing = true;
            try
            {
                _popupItems = null;
                _popupRequest = null;
                // 弹层被用户关掉了：内核那一份状态也要一起收掉。
                _host.ClosePopup();
            }
            finally
            {
                _popupSyncing = false;
            }
        }

        /// <summary>内核说弹层内容变了（flags 勾选态）：重建行，让新的勾选标记上屏。</summary>
        private void OnPopupContentChanged()
        {
            PopupRequest? pending = _popupRequest;
            if (!pending.HasValue) return;
            if (!_popup.IsOpen) return;
            BuildPopupRows(pending.Value, _host.Events.Popups.DisplayedIndex);
        }

        private void BuildPopupRows(PopupRequest request, int displayedIndex)
        {
            _popupContent.Children.Clear();
            IReadOnlyList<string> shown = _host.Events.Popups.DisplayItems;
            int first = _host.Events.Popups.DisplayFirstIndex;
            if (shown.Count == 0) return;

            double pitch = _host.Events.Popups.DisplayItemHeight;
            if (pitch <= 0.0) return;

            for (int i = 0; i < shown.Count; i++)
            {
                Border row = new Border();
                row.Height = pitch;
                // 选中态：Modern 下主题蓝实心+白字（HandyControl），Light 下仍用 active token 深色字。
                var theme = _host.Root.Theme;
                bool selected = first + i == displayedIndex;
                row.Background = new SolidColorBrush(ToPlatform(selected
                    ? (theme.ModernChrome ? theme.AccentColor : theme.StateActiveColor)
                    : theme.SurfaceColor));

                TextBlock label = new TextBlock();
                label.Text = shown[i];
                label.FontSize = 14.0;
                label.Foreground = new SolidColorBrush(ToPlatform(selected && theme.ModernChrome
                    ? SKColors.White
                    : theme.LabelColor));
                label.Margin = new Thickness(6.0, 0.0, 6.0, 0.0);
                label.VerticalAlignment = VerticalAlignment.Center;
                label.TextWrapping = TextWrapping.NoWrap;
                row.Child = label;

                Canvas.SetTop(row, i * pitch);
                row.Tag = first + i;
                _popupContent.Children.Add(row);
            }
        }

        /// <summary>
        /// 弹层里的点击不落在表面上，坐标是弹层本地的。
        /// 把它平移回表面逻辑坐标再交给内核，由内核自己的弹层命中登记完成写回与关闭——
        /// 宿主这边不复制任何提交逻辑。
        /// </summary>
        private void OnPopupPointerPressed(object sender, PointerRoutedEventArgs e)
        {
            int count = _host.Events.Popups.DisplayItemCount;
            if (count == 0) return;

            Microsoft.UI.Input.PointerPoint p = e.GetCurrentPoint(_popupContent);
            double pitch = _host.Events.Popups.DisplayItemHeight;
            if (pitch <= 0.0) return;

            int index = (int)(p.Position.Y / pitch);
            if (index < 0 || index >= count) return;

            _host.PointerDown(
                (float)(_popupLogical.Left + p.Position.X),
                (float)(_popupLogical.Top + p.Position.Y),
                PointerButton.Primary);
        }
    }
}
