// WPF 宿主适配的**框架壳层**：一个 WPF 控件，薄薄一层。
//
// 这一层只做四件事，其余全在纯逻辑层（WpfPropertyGridHost）里：
//   1. 给一块设备像素的表面（Image + WriteableBitmap），绘制回调里调 Host.RenderTo；
//   2. 把 WPF 的鼠标/键盘/输入法事件翻成归一化输入；
//   3. 把内核的弹层请求开成 WPF 的 Popup（重量层）；
//   4. 焦点接管与剪贴板。
//
// 坐标口径（与纯逻辑层、探针实测一致）：
//   · 指针坐标用 e.GetPosition(_surface)，**本来就是 DIP**，经 WpfHostGeometry 原样透传，
//     一次都不除；
//   · 位图像素尺寸 = DIP × scale（唯一一次逻辑→设备乘法）；
//   · 绘制时由基座 canvas.Scale(scale)（唯一一次）；
//   · 设备像素矩形（插入符、弹层）摆回 WPF 时 ÷ scale，且只在摆放处除
//     （弹层在 WpfHostGeometry.DeviceToDip*，输入法代理在 WpfImePlacement）；
//   · 插入符位置一律取内核推下来的矩形，本层不反推几何（与 WinForms 腿同口径）。
//
// 为什么不用 SkiaSharp.Views.WPF 的 SKElement：那条路把"表面从哪来"藏进了第三方控件，
// 探针已经量过并否掉了它——任何宿主只要给得出**一块可写像素区**就能接。

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OODD.PropertyGrid;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Editors;
using OODD.Ui.Input;
using SkiaSharp;

namespace OODD.Ui.Hosts.Wpf
{
    /// <summary>
    /// 属性网格的 WPF 宿主控件。内部是一块自绘表面 + 一个隐藏的输入法代理，
    /// 控件本身不画任何属性内容——画面全部来自内核。
    /// </summary>
    public sealed class WpfPropertyGridControl : UserControl, IDisposable
    {
        private const double TickMs = 16.0;

        private readonly WpfPropertyGridHost _host;

        private readonly Image _surface;
        private readonly Canvas _overlay;
        private readonly TextBox _imeProxy;
        private readonly Popup _popup;
        private readonly Border _popupBorder;
        private readonly StackPanel _popupRows;
        private readonly DispatcherTimer _timer;

        private WriteableBitmap? _bitmap;
        private int _pixelWidth;
        private int _pixelHeight;
        private double _scale = 1.0;
        private bool _renderQueued;
        private bool _timerRunning;
        private bool _popupSyncing;
        private bool _disposed;
        private IReadOnlyList<string> _popupItems = Array.Empty<string>();
        private int _popupCell = -1;
        private PopupRequest? _popupRequest;

        /// <summary>构造控件，被描述的根对象由它派生属性行。</summary>
        /// <param name="modelRoot">被描述的对象。</param>
        public WpfPropertyGridControl(object modelRoot)
            : this(new WpfPropertyGridHost(modelRoot))
        {
        }

        /// <summary>构造控件，使用已有的纯逻辑宿主。</summary>
        /// <param name="host">纯逻辑宿主。</param>
        public WpfPropertyGridControl(WpfPropertyGridHost host)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));

            _surface = new Image
            {
                Stretch = Stretch.Fill,   // 位图像素=设备、显示=DIP，1:1 对齐
            };

            // 隐藏的输入法代理：透明但布局仍然参与，TSF 按它的窗口矩形摆候选窗。
            _imeProxy = new TextBox
            {
                Width = 2.0,
                Height = 20.0,
                Opacity = 0.0,
                IsTabStop = false,
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                Foreground = Brushes.Transparent,
                CaretBrush = Brushes.Transparent,
                Focusable = true,
                Text = string.Empty,
            };

            _overlay = new Canvas
            {
                Background = null,
                IsHitTestVisible = false,   // 点击穿透到表面
            };
            _overlay.Children.Add(_imeProxy);

            Grid root = new Grid();
            root.Children.Add(_surface);
            root.Children.Add(_overlay);
            Content = root;

            _popupBorder = new Border
            {
                BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(Color.FromRgb(221, 221, 221)),
            };
            _popupRows = new StackPanel();
            _popupBorder.Child = _popupRows;
            _popup = new Popup
            {
                PlacementTarget = _surface,
                Placement = PlacementMode.Relative,
                StaysOpen = false,           // 点外面时 WPF 自己关；Closed 回调再通知内核
                AllowsTransparency = true,
                Child = _popupBorder,
            };
            _popup.Closed += OnPopupClosedByHost;
            // 抢焦点的 Popup 会把滚轮吃掉，到不了主表面；在这里直接转回内核。
            // 内核在弹层打开时只按 IsOpen + WheelScroll 处置，不看坐标，传 0,0 即可。
            _popupBorder.MouseWheel += OnPopupMouseWheel;

            _timer = new DispatcherTimer(DispatcherPriority.Render)
            {
                Interval = TimeSpan.FromMilliseconds(TickMs),
            };
            _timer.Tick += OnTimerTick;

            WireHost();
            WireInput();

            // 勾选态变了要重画弹层：flags 勾一位之后弹层还开着，
            // WPF 这边每一行是一个 TextBlock（建好就固化了文字），
            // 不重建的话勾选标记停在旧状态。
            _host.Events.Popups.ContentChanged += OnPopupContentChanged;

            Loaded += OnControlLoaded;
            Unloaded += OnControlUnloaded;
            SizeChanged += delegate { RebuildBitmap(); QueueRender(); };
        }

        /// <summary>纯逻辑宿主。宿主腿要跟内核说话时找它。</summary>
        public WpfPropertyGridHost Host
        {
            get { return _host; }
        }

        /// <summary>被承载的属性网格。</summary>
        public PropertyGridWidget Grid
        {
            get { return _host.Grid; }
        }

        private WpfSystemThemeBridge? _systemTheme;

        /// <summary>
        /// 跟随系统深浅色（默认不启用；启用后内核主题随注册表 AppsUseLightTheme 切换）。
        /// 与 <c>UseModernTheme</c>（宿主基类）互斥、后调者生效。
        /// 平台事件是否真的触发、开着弹层中途变色是否跟着换，归真机清单（U11）。
        /// </summary>
        public void UseSystemTheme()
        {
            if (_systemTheme == null)
            {
                _systemTheme = new WpfSystemThemeBridge(_host);
            }
            _systemTheme.Start();
        }

        // ---------- 宿主事件接线 ----------

        private void WireHost()
        {
            _host.InvalidateRequested += OnInvalidateRequested;
            _host.RepaintRequested += () => OnInvalidateRequested(SKRectI.Empty);
            _host.CursorRequested += OnCursorRequested;
            _host.PopupRequested += OnPopupRequested;
            _host.PopupClosed += OnPopupClosed;
            _host.CaretRectRequested += OnCaretRectRequested;
            _host.CompositionStateChanged += OnCompositionStateChanged;
            _host.ClipboardGet = ClipboardGet;
            _host.ClipboardSet = ClipboardSet;
            _host.PathPickerHandler = PickPath;
        }

        /// <summary>
        /// 原生路径选择器：只有这一层（net8.0-windows）能 new Microsoft.Win32 的对话框。
        /// 纯逻辑宿主只挂一个委托，所以无头测试拿到的 `Host.CanPick` 为 false，
        /// 路径编辑器不会画一个点了没反应的假按钮。
        /// </summary>
        /// <param name="request">编辑器发来的请求。</param>
        /// <returns>选中的路径；取消时 null。</returns>
        private string? PickPath(UiPathPickerRequest request)
        {
            if (request == null) return null;
            Window? owner = Window.GetWindow(this);

            if (request.Kind == UiPathPickerKind.Directory)
            {
                var folder = new Microsoft.Win32.OpenFolderDialog
                {
                    Title = request.Title.Length > 0 ? request.Title : "选择文件夹",
                    Multiselect = false,
                };
                string current = request.CurrentPath ?? string.Empty;
                if (current.Length > 0 && System.IO.Directory.Exists(current)) folder.InitialDirectory = current;
                return folder.ShowDialog(owner) == true ? folder.FolderName : null;
            }

            var file = new Microsoft.Win32.OpenFileDialog
            {
                Title = request.Title.Length > 0 ? request.Title : "打开",
                Multiselect = false,
                CheckFileExists = true,
                // WPF 的 Filter 语法与契约同源（名称|模式），所以过滤器原样交给平台。
                Filter = request.Filter.Length > 0 ? request.Filter : "所有文件 (*.*)|*.*",
            };

            string path = request.CurrentPath ?? string.Empty;
            if (path.Length > 0)
            {
                // 非法路径字符会让 GetDirectoryName 抛；这里只是给对话框一个起始位置，
                // 挑不了就用默认目录，不值得把整个点击炸掉。
                try
                {
                    string? dir = System.IO.Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(dir) && System.IO.Directory.Exists(dir)) file.InitialDirectory = dir;
                    if (System.IO.File.Exists(path)) file.FileName = path;
                }
                catch (Exception ex) when (ex is ArgumentException || ex is System.IO.PathTooLongException
                                           || ex is NotSupportedException)
                {
                    // 起始目录留空即可。
                }
            }

            return file.ShowDialog(owner) == true ? file.FileName : null;
        }

        private void OnInvalidateRequested(SKRectI dirtyPixelRect)
        {
            QueueRender();
        }

        private void OnCursorRequested(UiCursor cursor)
        {
            Cursor = ToWpfCursor(cursor);
        }

        private void OnCaretRectRequested(SKRect deviceRect)
        {
            SyncImeProxyRect(deviceRect);
        }

        private void OnCompositionStateChanged(bool composing)
        {
            // 组合态期间不吞 Enter：输入法要先确认候选。
            // 这里只留一个钩子，具体行为由 IME 代理那条路决定。
        }

        // ---------- 输入接线 ----------

        private void WireInput()
        {
            _surface.MouseLeftButtonDown += OnSurfaceMouseDown;
            _surface.MouseRightButtonDown += OnSurfaceRightMouseDown;
            _surface.MouseLeftButtonUp += OnSurfaceMouseUp;
            _surface.MouseMove += OnSurfaceMouseMove;
            _surface.MouseWheel += OnSurfaceMouseWheel;

            PreviewKeyDown += OnPreviewKeyDown;
            PreviewKeyUp += OnPreviewKeyUp;

            // 组合区三路：Start/Update 走 TextCompositionManager 的附加式路由处理器，
            // 提交走 UIElement.TextInput（冒泡自代理 TextBox）。
            TextCompositionManager.AddTextInputStartHandler(this, OnTextInputStart);
            TextCompositionManager.AddTextInputUpdateHandler(this, OnTextInputUpdate);
            TextInput += OnTextInputCommit;

            _imeProxy.GotKeyboardFocus += OnImeProxyGotFocus;
            _imeProxy.LostKeyboardFocus += OnImeProxyLostFocus;
        }

        private void OnSurfaceMouseDown(object sender, MouseButtonEventArgs e)
        {
            _surface.CaptureMouse();
            Keyboard.Focus(_imeProxy);   // 键盘与输入法目标始终回到隐藏代理
            Point p = e.GetPosition(_surface);
            _host.PointerDown(
                (float)WpfHostGeometry.ToLogicalX(p.X, (float)_scale),
                (float)WpfHostGeometry.ToLogicalY(p.Y, (float)_scale),
                PointerButton.Primary);
            e.Handled = true;
        }

        private void OnSurfaceRightMouseDown(object sender, MouseButtonEventArgs e)
        {
            _surface.CaptureMouse();
            Keyboard.Focus(_imeProxy);
            Point p = e.GetPosition(_surface);
            _host.PointerDown(
                (float)WpfHostGeometry.ToLogicalX(p.X, (float)_scale),
                (float)WpfHostGeometry.ToLogicalY(p.Y, (float)_scale),
                PointerButton.Secondary);
            e.Handled = true;
        }

        private void OnSurfaceMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (_surface.IsMouseCaptured) _surface.ReleaseMouseCapture();
            Point p = e.GetPosition(_surface);
            _host.PointerUp(
                (float)WpfHostGeometry.ToLogicalX(p.X, (float)_scale),
                (float)WpfHostGeometry.ToLogicalY(p.Y, (float)_scale));
        }

        private void OnSurfaceMouseMove(object sender, MouseEventArgs e)
        {
            Point p = e.GetPosition(_surface);
            _host.PointerMove(
                (float)WpfHostGeometry.ToLogicalX(p.X, (float)_scale),
                (float)WpfHostGeometry.ToLogicalY(p.Y, (float)_scale));
        }

        private void OnSurfaceMouseWheel(object sender, MouseWheelEventArgs e)
        {
            // 滚轮增量原样传（WPF 与 Win32 同为 ±120 一档）。
            Point p = e.GetPosition(_surface);
            _host.Wheel(
                (float)WpfHostGeometry.ToLogicalX(p.X, (float)_scale),
                (float)WpfHostGeometry.ToLogicalY(p.Y, (float)_scale),
                e.Delta);
        }

        private void OnPopupMouseWheel(object sender, MouseWheelEventArgs e)
        {
            // 弹层抢焦点时滚轮到不了主表面，这里补转发；内核按弹层当前内容决定滚窗口还是关层。
            _host.Wheel(0f, 0f, e.Delta);
            e.Handled = true;
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            ModifierKeys mods = Keyboard.Modifiers;
            bool shift = (mods & ModifierKeys.Shift) != 0;
            bool ctrl = (mods & ModifierKeys.Control) != 0;
            bool alt = (mods & ModifierKeys.Alt) != 0;

            if (ctrl && !alt)
            {
                // 控制键组合由宿主自己处理：内核的归一化输入里没有字母键。
                if (e.Key == Key.C) { CopyActiveCell(); e.Handled = true; return; }
                if (e.Key == Key.X) { CutActiveCell(); e.Handled = true; return; }
                if (e.Key == Key.V) { PasteIntoActiveCell(); e.Handled = true; return; }
                if (e.Key == Key.A) { SelectAllInActiveCell(); e.Handled = true; return; }
                if (e.Key == Key.Z) { _host.KeyDown(new KeyInfo(KeyAction.None, shift, true, false)); e.Handled = true; return; }
                if (e.Key == Key.Y) { _host.KeyDown(new KeyInfo(KeyAction.None, true, true, false)); e.Handled = true; return; }
            }

            // 组合进行中的 Enter 留给输入法：它要先确认候选。
            if (e.Key == Key.Return && _host.IsComposing) return;

            KeyAction action;
            if (!TryMapKey(e.Key, out action)) return;

            // 归一化按键交给内核。内核不回报"吃没吃下"，所以这里一律标记为已处理——
            // 这些键（方向/Home/End/Enter/Esc/Tab/Backspace/Delete/PageUp/PageDown）
            // 在网格里都有明确含义，放行只会让 WPF 再做一次它自己的默认处理。
            _host.KeyDown(new KeyInfo(action, shift, ctrl, alt));
            e.Handled = true;
        }

        private void OnPreviewKeyUp(object sender, KeyEventArgs e)
        {
            ModifierKeys mods = Keyboard.Modifiers;
            bool shift = (mods & ModifierKeys.Shift) != 0;
            bool ctrl = (mods & ModifierKeys.Control) != 0;
            bool alt = (mods & ModifierKeys.Alt) != 0;

            KeyAction action;
            if (!TryMapKey(e.Key, out action)) return;
            _host.KeyUp(new KeyInfo(action, shift, ctrl, alt));
        }

        private static bool TryMapKey(Key key, out KeyAction action)
        {
            switch (key)
            {
                case Key.Left: action = KeyAction.Left; return true;
                case Key.Right: action = KeyAction.Right; return true;
                case Key.Up: action = KeyAction.Up; return true;
                case Key.Down: action = KeyAction.Down; return true;
                case Key.Home: action = KeyAction.Home; return true;
                case Key.End: action = KeyAction.End; return true;
                case Key.Return: action = KeyAction.Enter; return true;
                case Key.Escape: action = KeyAction.Escape; return true;
                case Key.Tab: action = KeyAction.Tab; return true;
                case Key.Back: action = KeyAction.Backspace; return true;
                case Key.Delete: action = KeyAction.Delete; return true;
                case Key.PageUp: action = KeyAction.PageUp; return true;
                case Key.PageDown: action = KeyAction.PageDown; return true;
                default: action = KeyAction.None; return false;
            }
        }

        // ---------- 输入法 ----------

        private void OnTextInputStart(object sender, TextCompositionEventArgs e)
        {
            PushComposition(e);
        }

        private void OnTextInputUpdate(object sender, TextCompositionEventArgs e)
        {
            PushComposition(e);
        }

        private void PushComposition(TextCompositionEventArgs e)
        {
            string? pre = e.TextComposition != null ? e.TextComposition.CompositionText : null;
            if (string.IsNullOrEmpty(pre))
            {
                // 组合区被清空（输入法内部取消等）：按空提交收尾，不留残影。
                if (_host.IsComposing) _host.ImeCommit(string.Empty);
                return;
            }

            _host.ImeComposition(pre!, pre!.Length);
        }

        private void OnTextInputCommit(object sender, TextCompositionEventArgs e)
        {
            string text = e.Text ?? string.Empty;
            if (_host.IsComposing) _host.ImeCommit(text);
            else _host.ImeText(text);   // 无输入法参与的直输

            _imeProxy.Text = string.Empty;   // 代理常驻空文本
            e.Handled = true;
        }

        private void SyncImeProxyRect(SKRect deviceRect)
        {
            // 设备像素 → DIP 的那一次除法在 WpfImePlacement 里（纯函数、无头可测），
            // 这里只把结果贴到 Canvas 上。没有可锚定的插入符时把代理收回表面原点。
            if (!WpfImePlacement.TryGetProxyPosition(deviceRect, (float)_scale, out double x, out double y))
            {
                x = 0.0;
                y = 0.0;
            }

            Canvas.SetLeft(_imeProxy, x);
            Canvas.SetTop(_imeProxy, y);
            Canvas.SetRight(_imeProxy, double.NaN);
            Canvas.SetBottom(_imeProxy, double.NaN);
        }

        // ---------- 焦点 ----------

        private void OnImeProxyGotFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            _host.FocusGrid();
        }

        private void OnImeProxyLostFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            _host.BlurGrid();
            _host.CaptureLost();
        }

        private void OnControlLoaded(object sender, RoutedEventArgs e)
        {
            UpdateScale();
            RebuildBitmap();
            QueueRender();
        }

        private void OnControlUnloaded(object sender, RoutedEventArgs e)
        {
            _host.BlurGrid();
            _host.CaptureLost();
            // Unloaded 之后控件还可能 Loaded 回来；ClosePopupVisual() 的 _popupSyncing 守卫
            // 会挡住回灌，所以必须显式收内核弹层，否则内核一直以为下拉还开着。
            _host.ClosePopup();
            ClosePopupVisual();
        }

        // ---------- 弹层 ----------

        private void OnPopupRequested(PopupRequest request)
        {
            _popupItems = request.Items ?? Array.Empty<string>();
            _popupCell = request.OwnerCellIndex;
            _popupRequest = request;
            BuildPopupContent(request, _host.Events.Popups.DisplayedIndex);

            if (!_popup.IsOpen)
            {
                _popupSyncing = true;
                _popup.IsOpen = true;
                _popupSyncing = false;
            }

            // DeviceRect 是设备像素，Popup 的偏移与尺寸走 DIP：各除一次 scale。
            SKRect dev = request.DeviceRect;
            _popup.HorizontalOffset = WpfHostGeometry.DeviceToDipX(dev.Left, (float)_scale);
            _popup.VerticalOffset = WpfHostGeometry.DeviceToDipY(dev.Top, (float)_scale);
            _popupBorder.Width = Math.Max(1.0, WpfHostGeometry.DeviceToDipWidth(dev.Width, (float)_scale));
            _popupBorder.Height = Math.Max(1.0, WpfHostGeometry.DeviceToDipHeight(dev.Height, (float)_scale));
        }

        private void OnPopupClosed()
        {
            ClosePopupVisual();
        }

        private void ClosePopupVisual()
        {
            if (_popupSyncing) return;
            if (_popup.IsOpen)
            {
                _popupSyncing = true;
                _popup.IsOpen = false;
                _popupSyncing = false;
            }

            _popupCell = -1;
            _popupRequest = null;
        }

        private void OnPopupClosedByHost(object? sender, EventArgs e)
        {
            // StaysOpen=false：用户点了外面，Popup 自己关——内核得跟着关，
            // 否则内核以为弹层还开着，下一次点击会被它吃掉。
            if (_popupSyncing) return;
            _host.ClosePopup();
        }

        private void BuildPopupContent(PopupRequest request, int displayedIndex)
        {
            UiTheme theme = _host.Root.Theme;
            _popupBorder.Background = new SolidColorBrush(ToWpf(theme.PopupBgColor));

            _popupRows.Children.Clear();
            // 窗口化内容（字体族）只画可见窗口那 12 行；Tag 仍写全量下标，点击路径不改。
            IReadOnlyList<string> shown = _host.Events.Popups.DisplayItems;
            int first = _host.Events.Popups.DisplayFirstIndex;
            double rowHeight = _host.Events.Popups.DisplayItemHeight;
            for (int i = 0; i < shown.Count; i++)
            {
                Border row = new Border
                {
                    Height = rowHeight,
                    Background = first + i == displayedIndex
                        ? new SolidColorBrush(ToWpf(theme.ModernChrome ? theme.AccentColor : theme.SelectionColor))
                        : Brushes.Transparent,
                    Tag = first + i,
                    Child = new TextBlock
                    {
                        Text = shown[i],
                        FontSize = theme.ValueFontSize,
                        FontFamily = new FontFamily("Segoe UI"),
                        Foreground = new SolidColorBrush(ToWpf(
                            first + i == displayedIndex && theme.ModernChrome ? SKColors.White : theme.ValueColor)),
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(6, 0, 4, 0),
                    },
                };
                row.MouseLeftButtonUp += OnPopupRowClick;
                _popupRows.Children.Add(row);
            }
        }

        private void OnPopupRowClick(object sender, MouseButtonEventArgs e)
        {
            int index = (int)((Border)sender).Tag;
            if (index >= 0)
            {
                // 写回仍由内核完成：宿主只负责把"选了第几项"告诉它。
                _host.SelectPopupItem(index);
            }

            // 收不收层由内核决定：flags 勾一位之后还要接着勾下一位，弹层留着不关。
            _host.ClosePopupAfterSelect();
            e.Handled = true;
        }

        /// <summary>内核说弹层内容变了（flags 勾选态）：重建行，让新的勾选标记上屏。</summary>
        private void OnPopupContentChanged()
        {
            PopupRequest? pending = _popupRequest;
            if (!pending.HasValue) return;
            if (!_popup.IsOpen) return;
            BuildPopupContent(pending.Value, _host.Events.Popups.DisplayedIndex);
        }

        // ---------- 剪贴板 ----------

        private string ClipboardGet()
        {
            try
            {
                return Clipboard.ContainsText() ? Clipboard.GetText() : string.Empty;
            }
            catch (System.Runtime.InteropServices.COMException)
            {
                // 剪贴板被别的进程锁住时 WPF 会抛 COMException，重试一次是文档口径。
                try { return Clipboard.GetText(); } catch { return string.Empty; }
            }
        }

        private void ClipboardSet(string text)
        {
            try
            {
                Clipboard.SetText(text ?? string.Empty);
                Clipboard.Flush();
            }
            catch (System.Runtime.InteropServices.COMException)
            {
                try { Clipboard.SetText(text ?? string.Empty); } catch { /* 放弃本次复制 */ }
            }
        }

        private void CopyActiveCell()
        {
            // 与其余宿主同一条路径：网格自己消费剪贴板，宿主不再各写一份取值逻辑。
            _host.Grid.CopySelection();
        }

        private void CutActiveCell()
        {
            // 与 WinForms 腿同一条路径：网格自己复制并复位，宿主只转快捷键。
            _host.Grid.CutSelection();
        }

        private void PasteIntoActiveCell()
        {
            _host.Grid.PasteFromClipboard();
        }

        private void SelectAllInActiveCell()
        {
            TextEditor? editor = ActiveEditor() as TextEditor;
            if (editor == null) return;
            editor.Cell.SelectAll();
            _host.RequestFrame();
        }

        private UiWidget? ActiveEditor()
        {
            return _host.Grid.GetEditor(_host.Grid.ActiveRowIndex);
        }

        // ---------- 表面与帧 ----------

        private void UpdateScale()
        {
            double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            if (scale <= 0.0) scale = 1.0;
            if (Math.Abs(scale - _scale) < 0.0001) return;
            _scale = scale;
            RebuildBitmap();
            QueueRender();
        }

        private void RebuildBitmap()
        {
            double dipW = _surface.ActualWidth;
            double dipH = _surface.ActualHeight;
            // 部分宿主布局时序下（UserControl 挂进 Border/网格卡片），内部的 Image 在
            // Loaded/SizeChanged 时可能长期保持 0×0（Stretch=Fill 但没有 Source 时不参与分配），
            // 而控件本身已有确定尺寸。回落到控件尺寸，避免位图永远建不起来→整片自绘区空白。
            if (dipW < 1.0) dipW = ActualWidth;
            if (dipH < 1.0) dipH = ActualHeight;
            if (dipW < 1.0 || dipH < 1.0) return;

            // 唯一的一次逻辑→设备乘法：位图像素尺寸 = DIP × scale。
            _pixelWidth = Math.Max(1, (int)Math.Round(dipW * _scale));
            _pixelHeight = Math.Max(1, (int)Math.Round(dipH * _scale));

            var bitmap = new WriteableBitmap(
                _pixelWidth, _pixelHeight, 96.0, 96.0, PixelFormats.Bgra32, null);
            _bitmap = bitmap;
            _surface.Source = bitmap;
        }

        private void QueueRender()
        {
            if (_disposed) return;
            if (_renderQueued) return;
            _renderQueued = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(RenderFrame));
            EnsureTimer();
        }

        private void EnsureTimer()
        {
            if (_timerRunning) return;
            _timer.Start();
            _timerRunning = true;
        }

        private void OnTimerTick(object? sender, EventArgs e)
        {
            bool changed = _host.Tick(TickMs);
            if (changed) QueueRender();

            // 空闲停表：没有待办动画就不占着计时器。
            if (!_host.Root.Frames.FramePending)
            {
                _timer.Stop();
                _timerRunning = false;
            }
        }

        private void RenderFrame()
        {
            _renderQueued = false;
            if (_disposed) return;

            WriteableBitmap? bitmap = _bitmap;
            if (bitmap == null) return;
            if (_pixelWidth <= 0 || _pixelHeight <= 0) return;

            SKImageInfo info = new SKImageInfo(_pixelWidth, _pixelHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
            bitmap.Lock();
            try
            {
                using (SKSurface? surface = SKSurface.Create(info, bitmap.BackBuffer, bitmap.BackBufferStride))
                {
                    if (surface == null) return;
                    _host.RenderTo(surface.Canvas, _pixelWidth, _pixelHeight, (float)_scale);
                }   // Dispose 即 flush 进后备缓冲
            }
            finally
            {
                bitmap.AddDirtyRect(new Int32Rect(0, 0, _pixelWidth, _pixelHeight));
                bitmap.Unlock();
            }

            // 插入符的位置**不**在这里重算：值来自内核推下来的那一个矩形
            // （WpfPropertyGridHost.OnCaretDeviceRect → CaretRectRequested → OnCaretRectRequested）。
            // 这里只是拿"内核最后一次给的矩形 + 本帧的 scale"再贴一次代理，
            // 覆盖的是 DPI 变了但用户还没按下下一个键这一段窗口期——
            // 摆位是消费，不是第二处真相。
            SyncImeProxyRect(_host.CaretDeviceRect);
        }

        // ---------- 杂项 ----------

        /// <summary>
        /// 释放控件占用的东西：计时器、弹层，以及纯逻辑宿主持有的内核资源。
        /// 控件被从视觉树里摘掉并不会自动走到这里，所以宿主在窗口关闭时应显式调它。
        /// </summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            _timer.Stop();
            _timerRunning = false;

            _popupSyncing = true;
            _popup.IsOpen = false;
            _popupSyncing = false;

            _systemTheme?.Dispose();
            _host.Dispose();
        }

        private static Color ToWpf(SKColor color)
        {
            return Color.FromArgb(color.Alpha, color.Red, color.Green, color.Blue);
        }

        private static Cursor ToWpfCursor(UiCursor cursor)
        {
            switch (cursor)
            {
                case UiCursor.Text: return System.Windows.Input.Cursors.IBeam;
                case UiCursor.ResizeHorizontal: return System.Windows.Input.Cursors.SizeWE;
                case UiCursor.ResizeVertical: return System.Windows.Input.Cursors.SizeNS;
                case UiCursor.Hand: return System.Windows.Input.Cursors.Hand;
                case UiCursor.Wait: return System.Windows.Input.Cursors.Wait;
                default: return System.Windows.Input.Cursors.Arrow;
            }
        }
    }
}
