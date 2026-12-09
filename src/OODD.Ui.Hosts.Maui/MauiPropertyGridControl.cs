// MAUI 宿主适配的**框架壳层**（B 层）。薄薄一层：只把 MAUI 的事件翻译成 A 层的调用。
//
// 这一层不含任何业务逻辑，也不再持有状态机——状态机全在 A 层（MauiPropertyGridHost）。
// 壳层只干五件事：
//   1. 表面：SkiaSharp.Views.Maui.Controls 的 SKCanvasView。
//      MAUI 在 Windows 上的 GraphicsView 后端是 Win2D（Direct2D），取不出 SKCanvas，
//      所以表面只能走 SKCanvasView（处理器 SKCanvasViewHandler : ViewHandler<ISKCanvasView, SKXamlCanvas>）。
//   2. 坐标换算：设备像素 ↔ 逻辑单位。放在静态类 MauiHostGeometry（纯函数，无头可测）。
//   3. 输入法代理：一颗隐藏的 MAUI Entry（平台视图是 WinUI TextBox），只挂平台层。
//   4. 重量层弹层：一个二级 MAUI Window（MAUI 没有跨窗口浮层原语）。
//   5. 原生路径选择器：文件走 MAUI 的 FilePicker；目录走平台层的 WinUI FolderPicker
//      ——MAUI 8.0.82 压根没有 Microsoft.Maui.Storage.FolderPicker（实测 CS0103），
//      而这条腿锁死在 net8.0-windows10.0.19041.0，WinUI 那一侧的目录选择器拿得到。
//      映射与"丢了什么"在 A 层的 MauiPathPickerLogic 里，这里只负责 new。
//
// DPI 纪律（这一层最容易写错的地方，逐条钉死）：
//   · 缩放由"Skia 表面设备像素 ÷ MAUI 布局 DIP 宽"量出来，不查任何 DPI API；
//   · 画布**没有**预乘缩放，所以 A 层的基座替它乘一次 canvas.Scale（CanvasPreScaled 保持 false）；
//   · 触摸坐标是设备像素，除一次 scale 回到逻辑，**不再除第二遍**；
//   · 内核产出的设备像素矩形（脏区、插入符、弹层）在摆放处换算，绝不在内容绘制里换算。
//
// 焦点接管：输入法代理拿到键盘焦点 → A.FocusGrid()；代理失去焦点 / 窗口隐藏 → A.BlurGrid() + A.CaptureLost()。

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Storage;
using Microsoft.UI.Xaml;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;
using OODD.PropertyGrid;
using OODD.PropertyModel;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Editors;
using OODD.Ui.Input;
using MauiGrid = Microsoft.Maui.Controls.Grid;
using MauiWindow = Microsoft.Maui.Controls.Window;
using WinPoint = Windows.Foundation.Point;
using WinWindow = Microsoft.UI.Xaml.Window;

namespace OODD.Ui.Hosts.Maui
{
    /// <summary>
    /// MAUI 上的属性网格控件。薄壳：绘制回调里调 <see cref="MauiPropertyGridHost.RenderTo"/>，
    /// 输入回调里调 <see cref="MauiPropertyGridHost.PointerDown"/> 等，其余全在 A 层。
    /// </summary>
    public sealed class MauiPropertyGridControl : ContentView, IDisposable
    {
        private readonly MauiPropertyGridHost _host;
        private readonly SKCanvasView _canvas;
        private readonly Entry _imeEntry;
        private readonly MauiImeProxy _imeProxy;
        private readonly MauiImeRelay _relay;
        private readonly MauiGrid _layout;

        private MauiWindow? _window;
        private MauiPopupLayer? _popup;
        private PopupRequest _pendingPopup;
        private bool _popupPending;

        private float _scale = 1f;
        private bool _scaleKnown;
        private bool _pointerDown;
        private bool _disposed;

        private string _clipboardCache = string.Empty;
        private UiCursor _currentCursor = UiCursor.Default;

        /// <summary>用被描述的对象构造。</summary>
        /// <param name="model">被描述的对象。</param>
        public MauiPropertyGridControl(object model)
            : this(new PropertyModelSession(model))
        {
        }

        /// <summary>用已有的模型会话构造。</summary>
        /// <param name="session">属性模型会话。</param>
        public MauiPropertyGridControl(PropertyModelSession session)
        {
            _host = new MauiPropertyGridHost(session);

            _canvas = new SKCanvasView
            {
                // 设备像素表面：缩放由本层自己做一次（与主表面同一口径）。
                IgnorePixelScaling = false,
                EnableTouchEvents = true,
            };
            _canvas.PaintSurface += OnPaintSurface;
            _canvas.Touch += OnTouch;

            // 隐藏的输入法代理：2×2 DIP，贴在插入符位置。
            // 近似不可见但仍在布局里——它必须能抢焦点、能被输入法挂上。
            _imeEntry = new Entry
            {
                WidthRequest = 2,
                HeightRequest = 2,
                Opacity = 0.02,
                HorizontalOptions = LayoutOptions.Start,
                VerticalOptions = LayoutOptions.Start,
                IsSpellCheckEnabled = false,
                IsTextPredictionEnabled = false,
            };

            _imeProxy = new MauiImeProxy(_imeEntry);
            _relay = new MauiImeRelay(_imeProxy, _host);

            // 只订阅平台层那一路（纪律一），并把点击穿透也压到平台层（纪律二）。
            _relay.Attach();

            _imeProxy.CompositionStarted += OnCompositionStarted;
            _imeProxy.CompositionChanged += OnCompositionChanged;
            _imeProxy.CompositionEnded += OnCompositionEnded;
            _imeProxy.KeyDownRequested += OnKeyDown;
            _imeProxy.KeyUpRequested += OnKeyUp;
            _imeProxy.GotFocusRequested += OnImeGotFocus;
            _imeProxy.LostFocusRequested += OnImeLostFocus;
            _imeProxy.ClipboardKeyRequested += OnClipboardKey;

            _layout = new MauiGrid();
            _layout.Children.Add(_canvas);
            _layout.Children.Add(_imeEntry);
            Content = _layout;

            // ---- 宿主出口 ----
            _host.InvalidateRequested += OnInvalidateRequested;
            _host.RepaintRequested += () => OnInvalidateRequested(SKRectI.Empty);
            _host.CursorRequested += OnCursorRequested;
            _host.PopupRequested += OnPopupRequested;
            _host.CaretRectRequested += OnCaretRectRequested;
            _host.CompositionStateChanged += OnCompositionStateChanged;
            _host.PopupClosed += OnPopupClosed;
            _host.FocusRestoreRequested += OnFocusRestoreRequested;
            _host.ClipboardGet = () => _clipboardCache;
            _host.ClipboardSet += OnClipboardSet;

            // 原生路径选择器：A 层编在 netstandard2.0，`Microsoft.Maui.Storage` 那些类型在那一侧
            // 根本写不出来，所以那里只挂委托，真正的选择器在这里 new。
            //
            // 这里为什么可以**无条件**注入（CanPick 因此恒为 true）：本腿锁死在
            // net8.0-windows10.0.19041.0，两种请求都真开得起来——
            //   · 文件 → MAUI 自己的 FilePicker（背后就是 WinUI 的 FileOpenPicker）；
            //   · 目录 → MAUI 8.0.82 没有 Microsoft.Maui.Storage.FolderPicker（实测 CS0103），
            //     所以走平台层的 Windows.Storage.Pickers.FolderPicker，与 MAUI 文件选择器同一条 WinUI 通道。
            // 换到开不出目录选择器的后端，这两行必须一起摘掉：委托为 null 时 CanPick 立刻变 false，
            // 路径格就不画按钮——"画一个点了没反应的按钮"是本仓明令禁止的假功能。
            _host.PathPickerHandler = BeginPathPick;
            _host.PathPickerThreadPost = PostToMainThread;

            // 勾选态变了要重画弹层：flags 勾一位之后弹层还开着，
            // 候选项是内核那份活列表，重画一遍就会读到新的勾选标记。
            _host.Events.Popups.ContentChanged += OnPopupContentChanged;
        }

        /// <summary>内核说弹层内容变了（flags 勾选态）：让弹层重画一次。</summary>
        private void OnPopupContentChanged()
        {
            MauiPopupLayer? popup = _popup;
            if (popup == null) return;
            popup.Refresh(_host.Events.Popups.DisplayedIndex - _host.Events.Popups.DisplayFirstIndex);
        }

        /// <summary>纯逻辑层宿主。想直接驱动内核（无头自检、单元测试）就拿它。</summary>
        public MauiPropertyGridHost Host
        {
            get { return _host; }
        }

        /// <summary>属性网格内核。七条宿主腿的样例都用这一条线读行数、活动行、投影开关。</summary>
        public PropertyGridWidget Grid
        {
            get { return _host.Grid; }
        }

        private MauiSystemThemeBridge? _systemTheme;

        /// <summary>
        /// 跟随系统深浅色（默认不启用；启用后内核主题随 Application.RequestedTheme 切换）。
        /// 与 <c>UseModernTheme</c>（宿主基类）互斥、后调者生效。
        /// MAUI 腿本身启动即崩（D13），本接线先保证编译完备，真机行为随 D13 一并验收。
        /// </summary>
        public void UseSystemTheme()
        {
            if (_systemTheme == null)
            {
                _systemTheme = new MauiSystemThemeBridge(_host);
            }
            _systemTheme.Start();
        }

        /// <summary>
        /// 内核请求的光标。WinUI 的 UIElement.SetCursor 是 protected，没有公开的跨平台光标 API，
        /// 所以这一层只把内核的请求**记下来**（宿主可读），不去强改平台光标。
        /// </summary>
        public UiCursor CurrentCursor
        {
            get { return _currentCursor; }
        }

        /// <summary>设备像素 / 逻辑单位。没量到之前是 1。</summary>
        public float DeviceScale
        {
            get { return _scale; }
        }

        /// <summary>
        /// 把控件所在的 MAUI 窗口交给它：弹层要按主窗客户区原点定位，
        /// 窗口隐藏时还要收焦点与捕获。
        /// </summary>
        /// <param name="window">MAUI 窗口。</param>
        public void AttachWindow(MauiWindow window)
        {
            if (window == null) throw new ArgumentNullException(nameof(window));
            _window = window;
            window.Stopped += OnWindowStopped;
            window.Destroying += OnWindowDestroying;

            // MAUI 的剪贴板读是异步的，而内核要的是同步读法——用预取缓存弥合。
            Microsoft.Maui.ApplicationModel.DataTransfer.Clipboard.ClipboardContentChanged += OnClipboardContentChanged;
            _ = RefreshClipboardCacheAsync();
        }

        /// <summary>释放内核与平台资源。</summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            _canvas.PaintSurface -= OnPaintSurface;
            _canvas.Touch -= OnTouch;
            _imeProxy.CompositionStarted -= OnCompositionStarted;
            _imeProxy.CompositionChanged -= OnCompositionChanged;
            _imeProxy.CompositionEnded -= OnCompositionEnded;
            _imeProxy.KeyDownRequested -= OnKeyDown;
            _imeProxy.KeyUpRequested -= OnKeyUp;
            _imeProxy.GotFocusRequested -= OnImeGotFocus;
            _imeProxy.LostFocusRequested -= OnImeLostFocus;
            _imeProxy.ClipboardKeyRequested -= OnClipboardKey;
            _imeProxy.UnhookPlatform();

            _host.InvalidateRequested -= OnInvalidateRequested;
            _host.CursorRequested -= OnCursorRequested;
            _host.PopupRequested -= OnPopupRequested;
            _host.CaretRectRequested -= OnCaretRectRequested;
            _host.CompositionStateChanged -= OnCompositionStateChanged;
            _host.PopupClosed -= OnPopupClosed;
            _host.FocusRestoreRequested -= OnFocusRestoreRequested;
            _host.ClipboardSet -= OnClipboardSet;

            // 选择器的委托要一起摘掉：摘掉之后 CanPick 立刻变 false，路径格不再画按钮，
            // 已经销毁的表面也就不会再被一次迟到的选择结果领一次重绘。
            _host.PathPickerHandler = null;
            _host.PathPickerThreadPost = null;

            if (_window != null)
            {
                _window.Stopped -= OnWindowStopped;
                _window.Destroying -= OnWindowDestroying;
            }

            Microsoft.Maui.ApplicationModel.DataTransfer.Clipboard.ClipboardContentChanged -= OnClipboardContentChanged;

            _relay.Detach();
            _popup?.Dispose();
            _popup = null;
            _systemTheme?.Dispose();
            _host.Dispose();
        }

        // ---------- 绘制 ----------

        private void OnPaintSurface(object? sender, SKPaintSurfaceEventArgs e)
        {
            if (_disposed) return;

            // 平台的隐藏代理：Entry 的平台视图要等它进了可视树才建好，所以每帧试一次，
            // 摘到钩子之后再把点击穿透压到平台层。
            if (_imeProxy.TryHookPlatform()) _relay.ApplyPlatformPassthrough();

            double logicalWidth = _canvas.Width;
            if (logicalWidth <= 0) return;      // 还没布局完，等下一帧

            // 缩放 = Skia 表面设备像素 ÷ MAUI 布局 DIP 宽。这一把比例是实测值反推的。
            float scale = e.Info.Width / (float)logicalWidth;
            if (scale <= 0) return;
            _scale = scale;
            _scaleKnown = true;

            // 画布没有预乘缩放：A 层基座替它乘一次（这是内核里唯一一次内容缩放）。
            _host.RenderTo(e.Surface.Canvas, e.Info.Width, e.Info.Height, scale);

            SyncPopup();
        }

        // ---------- 指针 ----------

        private void OnTouch(object? sender, SKTouchEventArgs e)
        {
            if (_disposed) return;
            if (!_scaleKnown) return;

            // 触摸坐标与表面同口径（设备像素），除一次回到逻辑。
            float x = MauiHostGeometry.ToLogicalX((float)e.Location.X, _scale);
            float y = MauiHostGeometry.ToLogicalY((float)e.Location.Y, _scale);

            switch (e.ActionType)
            {
                case SKTouchAction.Pressed:
                    _pointerDown = true;
                    _host.PointerDown(x, y, MapButton(e.MouseButton));
                    // 焦点可能刚落到某个格子：让输入代理跟到插入符，输入法才有落点。
                    _imeProxy.Focus();
                    break;

                case SKTouchAction.Moved:
                    if (_pointerDown) _host.PointerMove(x, y);
                    break;

                case SKTouchAction.Released:
                    _pointerDown = false;
                    _host.PointerUp(x, y);
                    break;

                case SKTouchAction.WheelChanged:
                    _host.Wheel(x, y, (float)e.WheelDelta);
                    break;
            }
        }

        private static PointerButton MapButton(SKMouseButton button)
        {
            switch (button)
            {
                case SKMouseButton.Left: return PointerButton.Primary;
                case SKMouseButton.Right: return PointerButton.Secondary;
                case SKMouseButton.Middle: return PointerButton.Middle;
                default: return PointerButton.None;
            }
        }

        // ---------- 键盘与输入法 ----------

        private void OnKeyDown(KeyInfo key)
        {
            _host.KeyDown(key);
        }

        private void OnKeyUp(KeyInfo key)
        {
            _host.KeyUp(key);
        }

        private void OnCompositionStarted(string composing)
        {
            _relay.OnCompositionStarted(composing);
        }

        private void OnCompositionChanged(string composing, int caretOffset)
        {
            _relay.OnCompositionChanged(composing, caretOffset);
        }

        private void OnCompositionEnded(string text)
        {
            _relay.OnCompositionEnded(text);
        }

        private void OnCompositionStateChanged(bool composing)
        {
            // 组合状态由内核掌握；这一层只保证代理别在组合期间重复投递正文
            //（MauiImeRelay 内部已挡），此处不做额外动作，保留出口以便宿主观察。
        }

        private void OnImeGotFocus()
        {
            // 键盘焦点到了代理上：内核焦点交给属性网格。
            _host.FocusGrid();
        }

        private void OnImeLostFocus()
        {
            // 焦点没了：内核焦点收回，未决编辑提交，指针捕获作废（弹层也随之收起）。
            _host.BlurGrid();
            _host.CaptureLost();
        }

        private void OnWindowStopped(object? sender, EventArgs e)
        {
            _host.BlurGrid();
            _host.CaptureLost();
            // 窗口失活/销毁不是"开层引发的失焦"：无条件收内核弹层。
            // MAUI 弹层窗口没有 Destroying 回灌，只靠 CaptureLost() 会被开层豁免放过。
            _host.ClosePopup();
        }

        private void OnWindowDestroying(object? sender, EventArgs e)
        {
            _host.BlurGrid();
            _host.CaptureLost();
            _host.ClosePopup();
        }

        // ---------- 宿主出口 ----------

        private void OnInvalidateRequested(SKRectI dirtyPixelRect)
        {
            _canvas.InvalidateSurface();
        }

        private void OnCursorRequested(UiCursor cursor)
        {
            _currentCursor = cursor;
        }

        private void OnCaretRectRequested(SKRect deviceRect)
        {
            // 插入符矩形是设备像素；摆到 MAUI 布局要 ÷scale 回逻辑——这是"摆放"的一次换算，
            // 与内容缩放不冲突。
            _imeEntry.TranslationX = MauiHostGeometry.ToLogicalX(deviceRect.Left, _scale);
            _imeEntry.TranslationY = MauiHostGeometry.ToLogicalY(deviceRect.Top, _scale);
        }

        private void OnClipboardSet(string text)
        {
            _clipboardCache = text ?? string.Empty;
            ClipboardSetAsync(_clipboardCache);
        }

        private void OnClipboardContentChanged(object? sender, EventArgs e)
        {
            _ = RefreshClipboardCacheAsync();
        }

        /// <summary>
        /// Ctrl+C / Ctrl+X / Ctrl+V：把键位交给 A 层，由它打到网格的
        /// <c>CopySelection</c> / <c>CutSelection</c> / <c>PasteFromClipboard</c> 上。
        /// 壳层一个字的取值与写回都不做——七条腿只有一份真相（网格）。
        /// </summary>
        /// <remarks>
        /// 粘贴之前先**当场**预取一次平台剪贴板：MAUI 的读法只有异步的
        /// <c>Clipboard.GetTextAsync()</c>，而网格要的是同步读法（读的就是这份缓存）。
        /// 不先取就会贴到上一次缓存的旧值——这条与 Avalonia 腿同一路径，不是自创。
        /// </remarks>
        /// <param name="key">归一化后的剪贴板键位。</param>
        private async void OnClipboardKey(MauiClipboardKey key)
        {
            if (key == MauiClipboardKey.Paste) await RefreshClipboardCacheAsync();
            _host.TryHandleClipboardKey(key);
        }

        /// <summary>把平台剪贴板读进缓存。读失败保留上一次的值（Windows 上剪贴板被占是常态）。</summary>
        private async Task RefreshClipboardCacheAsync()
        {
            try
            {
                string? text = await Microsoft.Maui.ApplicationModel.DataTransfer.Clipboard.GetTextAsync();
                if (text != null) _clipboardCache = text;
            }
            catch
            {
                // 读失败保留上一次缓存值。
            }
        }

        private async void ClipboardSetAsync(string text)
        {
            try
            {
                await Microsoft.Maui.ApplicationModel.DataTransfer.Clipboard.SetTextAsync(text);
            }
            catch
            {
                // 剪贴板被别的进程锁住：缓存已写，内核这一侧的语义已经满足。
            }
        }

        // ---------- 原生路径选择器 ----------

        /// <summary>
        /// A 层交下来的发起动作。这里只做三件事：映射、判"此刻开不开得起来"、把 async 续体甩出去。
        ///
        /// 返回 false 的口径（对应"发起失败"）：映射判下来这侧表达不了这次请求，或者目录选择器
        /// 连宿主窗口句柄都还没拿到。此时**一个回调都不许投**——契约写死了 false ⇒ 不调 callback。
        /// 返回 true 之后，结果一律从 callback 出去，恰好一次。
        /// </summary>
        /// <param name="request">请求。</param>
        /// <param name="callback">结果出口（已由 A 层包成"恰好一次 + 投回发起线程"）。</param>
        /// <returns>是否成功发起。</returns>
        private bool BeginPathPick(UiPathPickerRequest request, Action<string?> callback)
        {
            // 本腿的平台层开得出目录选择器（WinUI FolderPicker），这条能力声明由这里给：
            // A 层的映射类据此决定目录请求服不服务，映射与能力声明分开放，测试才能各打各的。
            MauiPathPickerPlan plan = MauiPathPickerLogic.Build(request, platformFolderPickerAvailable: true);
            if (!plan.CanServe) return false;

            if (plan.IsDirectory)
            {
                // WinUI 的选择器必须先绑到一颗真实窗口上（InitializeWithWindow），没句柄就是此刻挑不了。
                IntPtr hwnd = MainWindowHandle();
                if (hwnd == IntPtr.Zero) return false;

                try
                {
                    _ = PickFolderAsync(hwnd, callback);
                }
                catch
                {
                    // 连任务都没起来 ⇒ 发起失败（契约：不回调）。
                    return false;
                }

                return true;
            }

            // 文件那条不前置判句柄：MAUI 的 Windows 实现自己取活动窗口
            // （WindowStateManager.Default.GetActiveWindowHandle(throwOnNull: true)），
            // 与壳层记的那份 _window 不是同一个来源，前置判它反而会误拒。
            try
            {
                _ = PickFileAsync(plan, callback);
            }
            catch
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// 发起一次文件选择。
        ///
        /// 定死的口径：**续体里冒出来的异常一律按「取消」处理（投 null），不按「发起失败」**。
        /// 理由是此刻"发起失败"那条出口已经关掉了——BeginPick 已经返回 true，契约要求 callback
        /// 恰好一次，而投 null 是唯一既满足"恰好一次"、又不往模型里写任何东西的出口：
        /// 对用户表现为"这次没挑成"，模型原值不动、不留撤销记录。
        /// 反过来若把异常放任冒出续体，它就成了 UnobservedTaskException（或直接崩在 UI 线程上），
        /// 而"点一下浏览按钮把程序搞崩"比"没挑成"糟得多。
        /// 也不在这里补造嵌套模态泵：那会把整条指针派发链拖进等待，是本仓明令禁的东西。
        /// </summary>
        /// <param name="plan">映射好的计划。</param>
        /// <param name="callback">结果出口。</param>
        private static async Task PickFileAsync(MauiPathPickerPlan plan, Action<string?> callback)
        {
            string? picked = null;
            try
            {
                var options = new PickOptions();
                if (plan.PickerTitle != null) options.PickerTitle = plan.PickerTitle;

                if (plan.Extensions.Count > 0)
                {
                    // 实测：8.0.82 的 FilePickerFileType 只有一张「平台 → 模式表」，
                    // Windows 读的是 DevicePlatform.WinUI 那一格、取值形如 ".txt"（点号开头、不带星号），
                    // 而且**没有每组过滤器的显示名**（这些落差都记在 plan.Omissions 里）。
                    // 模式表为空时干脆不给 FileTypes：MAUI 的 Windows 实现会自己补一个 "*"，
                    // 那才是"所有文件"；把 "*.*" 原样交出去会被它清洗成 ".*"，变成"只能挑带点的文件名"。
                    var table = new Dictionary<DevicePlatform, IEnumerable<string>>
                    {
                        { DevicePlatform.WinUI, plan.Extensions },
                    };
                    options.FileTypes = new FilePickerFileType(table);
                }

                FileResult? result = await FilePicker.PickAsync(options);

                // FullPath 是普通字符串，能直接写回模型——编辑器不认识平台路径对象。
                picked = result?.FullPath;
            }
            catch
            {
                picked = null;
            }

            callback(picked);
        }

        /// <summary>
        /// 发起一次目录选择（平台层 WinUI FolderPicker）。
        /// 取消的判据是 <c>PickSingleFolderAsync()</c> 返回 null，返回值取 <c>StorageFolder.Path</c>，
        /// 同样是能直接写回模型的普通字符串。异常口径与文件那条一致：按取消投 null。
        /// </summary>
        /// <param name="hwnd">宿主窗口句柄。</param>
        /// <param name="callback">结果出口。</param>
        private static async Task PickFolderAsync(IntPtr hwnd, Action<string?> callback)
        {
            string? picked = null;
            try
            {
                var picker = new Windows.Storage.Pickers.FolderPicker();
                WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);

                Windows.Storage.StorageFolder? folder = await picker.PickSingleFolderAsync();
                picked = folder?.Path;
            }
            catch
            {
                picked = null;
            }

            callback(picked);
        }

        /// <summary>
        /// 把回调投回 UI 线程。
        /// 名字实测过：8.0.82 上这个静态入口是 <c>Microsoft.Maui.ApplicationModel.MainThread.BeginInvokeOnMainThread</c>
        /// （写成 <c>Microsoft.Maui.Dispatching.MainThread</c> 会报 CS0103「当前上下文中不存在名称 MainThread」；
        /// 同名的 <c>InvokeOnMainThreadAsync</c> 也在，但那是 await 用的，这里不要）。
        /// 用 BeginInvoke 而不是同步 Invoke：<c>BeginPick</c> 是在指针派发里被调的，
        /// 同步等待等于让 UI 线程等自己，那与"造嵌套模态泵"是同一类禁品。
        /// 投不进去（没有分发器）时返回 false 交给 A 层决定，不把异常顶回发起路径。
        /// </summary>
        /// <param name="action">要落到 UI 线程的动作。</param>
        /// <returns>是否投进去了。</returns>
        private static bool PostToMainThread(Action action)
        {
            try
            {
                Microsoft.Maui.ApplicationModel.MainThread.BeginInvokeOnMainThread(action);
                return true;
            }
            catch
            {
                // 拿不到主线程分发器：这里只报"投不进去"，A 层据此就地兑现，
                // 于是"返回 true ⇒ 回调恰好一次"这条不会被破。
                return false;
            }
        }

        // ---------- 重量层弹层 ----------

        private void OnPopupRequested(PopupRequest request)
        {
            if (_disposed) return;
            _pendingPopup = request;
            _popupPending = true;

            if (_popup == null)
            {
                _popup = new MauiPopupLayer();
                _popup.ItemPicked += OnPopupItemPicked;
            }

            // 条目行高必须与内核那个编辑器一致：内核 PopupLayerManager.SelectAt
            // 是用 content.ItemHeight 把点击位置换算成行号的，两边不一致会选中错行。
            _popup.ItemHeight = PopupItemHeight(request);
            _popup.Update(request, _host.Root.Theme,
                _host.Events.Popups.DisplayedIndex - _host.Events.Popups.DisplayFirstIndex,
                _host.Events.Popups.DisplayItems);
            PlacePopup(request);
        }

        private void OnPopupClosed()
        {
            _popupPending = false;
            _popup?.Dispose();
            _popup = null;
        }

        private void OnFocusRestoreRequested()
        {
            // 二级窗口激活过，主窗口的输入法代理被夺走了焦点：
            // 弹层一关就把焦点还回去，否则接着打的字进不来。
            _imeProxy.Focus();
        }

        private void SyncPopup()
        {
            if (!_popupPending) return;
            if (_popup == null) return;
            PlacePopup(_pendingPopup);
        }

        private void PlacePopup(PopupRequest request)
        {
            if (_popup == null) return;
            if (!TryComputePopupClientOrigin(request, out int x, out int y)) return;

            int w = (int)Math.Round(request.LogicalRect.Width * _scale);
            int h = (int)Math.Round(request.LogicalRect.Height * _scale);
            _popup.Place(x, y, w, h);
        }

        private bool TryComputePopupClientOrigin(PopupRequest request, out int x, out int y)
        {
            x = 0;
            y = 0;
            IntPtr hwnd = MainWindowHandle();
            if (hwnd == IntPtr.Zero) return false;
            if (!Win32.TryClientOrigin(hwnd, out int cx, out int cy)) return false;

            CanvasOriginInClient(out float ox, out float oy);

            // 主窗客户区原点 + 画布在客户区里的偏移 + 弹层在画布里的逻辑位置。
            x = cx + (int)Math.Round(ox + request.LogicalRect.Left * _scale);
            y = cy + (int)Math.Round(oy + request.LogicalRect.Top * _scale);
            return true;
        }

        /// <summary>画布左上角在窗口客户区里的偏移（设备像素）。量的是实测值，不假设"画布贴着客户区"。</summary>
        private void CanvasOriginInClient(out float x, out float y)
        {
            x = 0;
            y = 0;
            if (_canvas.Handler?.PlatformView is not FrameworkElement fe) return;
            try
            {
                UIElement? root = fe.XamlRoot?.Content;
                if (root == null) return;
                WinPoint p = fe.TransformToVisual(root).TransformPoint(new WinPoint(0, 0));
                x = (float)p.X * _scale;
                y = (float)p.Y * _scale;
            }
            catch
            {
                // 树还没就位：这一帧按"画布贴着客户区原点"处理，下一帧会量到真值。
            }
        }

        private IntPtr MainWindowHandle()
        {
            try
            {
                if (_window?.Handler?.PlatformView is WinWindow w) return w.GetWindowHandle();
            }
            catch
            {
                // 窗口句柄还没建好。
            }
            return IntPtr.Zero;
        }

        private void OnPopupItemPicked(int index)
        {
            // 不复制提交逻辑：把这一次选择还原成一个落在弹层行上的指针事件，交回内核的内部路径
            // （PopupLayerManager.SelectAt），保证与轻量层走同一套提交。
            if (!_popupPending) return;
            PopupRequest request = _pendingPopup;

            float itemHeight = PopupItemHeight(request);
            SKRect logical = request.LogicalRect;
            float x = (logical.Left + logical.Right) * 0.5f;
            float y = logical.Top + (index + 0.5f) * itemHeight;
            _host.PointerDown(x, y, PointerButton.Primary);
        }

        private float PopupItemHeight(PopupRequest request)
        {
            var editor = _host.Grid.GetEditor(request.OwnerCellIndex) as IPopupHostingEditor;
            if (editor == null) return 20f;
            return editor.ItemHeight;
        }
    }
}
