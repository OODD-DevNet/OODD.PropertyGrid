// Eto 宿主适配 · 框架壳层（Eto 控件）。
//
// 这一层是**薄**的：它只做"框架事件 → 内核归一化事件"的翻译，
// 以及"内核画布 → 宿主表面"的搬运。判断逻辑一行也不许有——
// 那是内核（OODD.Ui）与属性网格（OODD.PropertyGrid）的事。
//
// 三件事，恰好是宿主契约（OODD.Ui.Core.IUiHost）要求的全部：
//
//   一、表面。Eto 给的是 Drawable + PaintEventArgs.Graphics，那是 GDI+ 的绘制上下文，
//       不是 Skia 的画布。所以本控件自建一块**设备像素**的 SKSurface 画上去，
//       再把那块位图贴回去（贴法钉死在 (source, destination) 重载，见 EtoSurfaceBlitter）。
//
//   二、DPI。Eto 在 WinForms 后端上不给可用的缩放源，唯一可信的是 Screen.RealScale
//       （见 EtoHostDpi）。Eto 单位 == 设备像素（PerMonitorV2 清单 + 后端无 AutoScale），
//       所以：绘制前 canvas.Scale(scale) 一次，指针进来时 ÷scale 一次。
//       **每处只做一次**，换两次就会命中偏下的格子。
//
//   三、输入。指针、键盘、文本都翻译成内核的归一化事件。
//       输入法这一路在 Eto 上是**降级**的：Eto 抽象层没有组合区（pre-edit）通道，
//       英文直输与 IME 提交的汉字挤在同一条 TextInput 通道上（FINDINGS 第 1 条），
//       所以本控件只提供"提交通路"（ImeText），不假装能显示拼音组合区，
//       也不自己接 Win32 IMM32/TSF——那是绕过 Eto 抽象层。
//
// 焦点接管：控件拿到键盘焦点 → 网格拿到焦点；控件失去焦点 / 窗口卸载 →
// 网格失焦 + 结掉指针捕获（否则拖到一半的列分割条会一直抓着）。

using System;
using System.Diagnostics;
using Eto.Drawing;
using Eto.Forms;
using SkiaSharp;
using OODD.PropertyGrid;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Editors;

namespace OODD.Ui.Hosts.Eto
{
    /// <summary>
    /// 属性网格的 Eto 宿主控件。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 用法：
    /// </para>
    /// <code>
    /// var control = new EtoPropertyGridControl(new DeviceModel());
    /// form.Content = control;
    /// </code>
    /// <para>
    /// 控件必须在 <c>Eto.Forms.Application</c> 建好之后构造
    /// （Eto 的控件构造要平台实例）。
    /// </para>
    /// </remarks>
    public sealed class EtoPropertyGridControl : Drawable
    {
        /// <summary>UITimer.Interval 的单位是**秒**（WinForms 后端 ×1000 喂给 swf Timer），不是毫秒。</summary>
        private const double TickIntervalSeconds = 0.1d;

        private readonly EtoPropertyGridHost _host;
        private readonly EtoBitmapSurface _surface = new EtoBitmapSurface();
        private readonly UITimer _timer = new UITimer();
        private readonly Stopwatch _clock = new Stopwatch();

        private EtoPopupWindow? _popup;
        private PopupRequest? _pendingPopup;
        private double _scale = 1.0d;
        private bool _pointerDown;
        private bool _disposed;

        /// <summary>用已有的属性网格控件构造。</summary>
        /// <param name="grid">被承载的属性网格。</param>
        public EtoPropertyGridControl(PropertyGridWidget grid)
        {
            CanFocus = true;
            _host = new EtoPropertyGridHost(grid ?? throw new ArgumentNullException(nameof(grid)));

            _host.InvalidateRequested += OnInvalidateRequested;
            _host.RepaintRequested += () => OnInvalidateRequested(SKRectI.Empty);
            _host.CursorRequested += OnCursorRequested;
            _host.PopupRequested += OnPopupRequested;
            _host.PopupClosedRequested += OnPopupClosedRequested;
            _host.ClipboardGet = OnClipboardGet;
            _host.ClipboardSet = OnClipboardSet;

            // 原生路径选择器：A 层只挂委托，Eto 的对话框在这一层 new（A 层编在 netstandard2.0，写不出 Eto 类型）。
            _host.PathPickerHandler = PickPath;

            // 勾选态变了要重画弹层：flags 勾一位之后弹层还开着，
            // 候选项是内核那份活列表，重画一遍就会读到新的勾选标记。
            _host.Events.Popups.ContentChanged += OnPopupContentChanged;

            Paint += OnPaint;
            MouseDown += OnMouseDown;
            MouseMove += OnMouseMove;
            MouseUp += OnMouseUp;
            MouseLeave += OnMouseLeave;
            MouseWheel += OnMouseWheel;
            KeyDown += OnKeyDown;
            KeyUp += OnKeyUp;
            TextInput += OnTextInput;
            GotFocus += OnGotFocus;
            LostFocus += OnLostFocus;
            LoadComplete += OnLoadComplete;
            UnLoad += OnUnLoad;

            _timer.Interval = TickIntervalSeconds;
            _timer.Elapsed += OnTick;
        }

        /// <summary>用根对象构造（内部自建属性网格）。</summary>
        /// <param name="root">要编辑的对象。</param>
        public EtoPropertyGridControl(object root)
            : this(new PropertyGridWidget(root))
        {
        }

        /// <summary>被承载的宿主（纯逻辑层）。测试与高级用法可以直接用它。</summary>
        public EtoPropertyGridHost Host
        {
            get { return _host; }
        }

        /// <summary>被承载的属性网格控件。可调用 <see cref="PropertyGridWidget.SetRoot"/> 切换根对象。</summary>
        public PropertyGridWidget Grid
        {
            get { return _host.Grid; }
        }

        private EtoSystemThemeBridge? _systemTheme;

        /// <summary>
        /// 跟随系统深浅色（默认不启用；按样例写死的 WinForms 后端读注册表 + SystemEvents）。
        /// 与 <c>UseModernTheme</c>（宿主基类）互斥、后调者生效。
        /// 平台事件是否真的触发、开着弹层中途变色是否跟着换，归真机清单（U11）。
        /// </summary>
        public void UseSystemTheme()
        {
            if (_systemTheme == null)
            {
                _systemTheme = new EtoSystemThemeBridge(_host);
            }
            _systemTheme.Start();
        }

        /// <summary>本控件当前的真实缩放（设备像素 / 逻辑单位）。</summary>
        public double RealScale
        {
            get { return _scale; }
        }

        // ---------- 生命周期 ----------

        private void OnLoadComplete(object? sender, EventArgs e)
        {
            RefreshScale();
            _clock.Restart();
            _timer.Start();
            Invalidate();
        }

        private void OnUnLoad(object? sender, EventArgs e)
        {
            // 窗口隐藏/关闭：焦点要还回去，捕获也要结掉。
            _timer.Stop();
            _host.BlurGrid();
            _host.CaptureLost();
            // UnLoad 之后控件还能再 Load 一次；Eto 的弹层窗口没有 Closed 回灌通道，
            // 不在这里收内核层的话，状态会一直残留到下次挂载。
            _host.ClosePopup();
        }

        /// <summary>
        /// 重新读取缩放。窗口被拖到另一块显示器（PerMonitorV2 下缩放会变）时由宿主调用。
        /// </summary>
        public void RefreshScale()
        {
            double next = EtoHostDpi.ReadRealScale(ParentWindow);
            if (Math.Abs(next - _scale) < 0.0001d) return;
            _scale = next;
            Invalidate();
        }

        // ---------- 绘制 ----------

        private void OnInvalidateRequested(SKRectI dirtyPixelRect)
        {
            // 脏矩形是设备像素。Eto 的 Invalidate(Rectangle) 也是控件坐标（此处即设备像素），
            // 但整幅重绘最省事，也最不容易算错——内核每帧本来就全画。
            Invalidate();
        }

        private void OnPaint(object? sender, PaintEventArgs e)
        {
            int deviceWidth = Math.Max(1, Size.Width);
            int deviceHeight = Math.Max(1, Size.Height);
            _surface.EnsureSize(deviceWidth, deviceHeight);

            // 内核按逻辑单位绘制，画布的缩放由基座代劳（CanvasPreScaled => false），
            // 这里传进去的 scale 只用一次。
            _host.RenderTo(_surface.Canvas, deviceWidth, deviceHeight, (float)_scale);

            _surface.Blit(e.Graphics);
            e.Graphics.Flush();
        }

        private void OnTick(object? sender, EventArgs e)
        {
            double ms = _clock.Elapsed.TotalMilliseconds;
            _clock.Restart();
            if (_host.Tick(ms)) Invalidate();
        }

        // ---------- 指针 ----------

        private void OnMouseDown(object? sender, MouseEventArgs e)
        {
            _pointerDown = true;
            _host.PointerDown(LogicalX(e.Location.X), LogicalY(e.Location.Y),
                              EtoKeyMap.ToPointerButton(e.Buttons));
            e.Handled = true;
        }

        private void OnMouseMove(object? sender, MouseEventArgs e)
        {
            if (!_pointerDown) return;
            _host.PointerMove(LogicalX(e.Location.X), LogicalY(e.Location.Y), PointerButton.None);
            e.Handled = true;
        }

        private void OnMouseUp(object? sender, MouseEventArgs e)
        {
            _pointerDown = false;
            _host.PointerUp(LogicalX(e.Location.X), LogicalY(e.Location.Y),
                            EtoKeyMap.ToPointerButton(e.Buttons));
            e.Handled = true;
        }

        private void OnMouseLeave(object? sender, MouseEventArgs e)
        {
            _pointerDown = false;
            _host.CaptureLost();
            e.Handled = true;
        }

        private void OnMouseWheel(object? sender, MouseEventArgs e)
        {
            // Eto 的 WinForms 后端把滚轮增量提前除以 120 塞进 Delta.Height
            // （WinConversions.ToEto 实证），而内核的口径是"±120 一档原样传"，
            // 所以这里乘回 120——这是还原宿主的归一化，不是第二次缩放。
            float notch = e.Delta.Height * 120f;
            _host.Wheel(LogicalX(e.Location.X), LogicalY(e.Location.Y), notch);
            e.Handled = true;
        }

        // ---------- 键盘与文本 ----------

        private void OnKeyDown(object? sender, KeyEventArgs e)
        {
            // 控制键组合：内核的归一化输入里没有字母键，所以剪贴板三件套在这里就转交给 A 层，
            // 由它打到网格的 CopySelection / CutSelection / PasteFromClipboard 上。
            // 判据与 WPF / WinForms 两条同步腿一致（ctrl 且不带 alt）；Alt 组合留给框架菜单。
            if (e.Control && !e.Alt)
            {
                EtoClipboardKey clipboardKey = EtoKeyMap.ToClipboardKey(e.Key);
                if (clipboardKey != EtoClipboardKey.None)
                {
                    _host.TryHandleClipboardKey(clipboardKey);
                    e.Handled = true;
                    return;
                }
            }

            KeyAction action = EtoKeyMap.ToKeyAction(e.Key);
            if (action == KeyAction.None) return;
            _host.KeyDown(new KeyInfo(action, e.Shift, e.Control, e.Alt));
            e.Handled = true;
        }

        private void OnKeyUp(object? sender, KeyEventArgs e)
        {
            KeyAction action = EtoKeyMap.ToKeyAction(e.Key);
            if (action == KeyAction.None) return;
            _host.KeyUp(new KeyInfo(action, e.Shift, e.Control, e.Alt));
            e.Handled = true;
        }

        private void OnTextInput(object? sender, TextInputEventArgs e)
        {
            // Eto 只有这一条字符通道：英文直输与 IME 提交的汉字都从这里进来。
            // 本控件把它当作"提交通道"交给内核——Eto 上没有组合区可显示（FINDINGS 第 1 条）。
            _host.ImeText(e.Text);
            e.Cancel = true;
        }

        // ---------- 焦点 ----------

        private void OnGotFocus(object? sender, EventArgs e)
        {
            _host.FocusGrid();
        }

        private void OnLostFocus(object? sender, EventArgs e)
        {
            _host.BlurGrid();
            _host.CaptureLost();
        }

        // ---------- 剪贴板 ----------

        private string OnClipboardGet()
        {
            // Eto 的剪贴板读写是同步的（Clipboard.Instance.Text），
            // 内核的同步 Func<string> 直接接得上，不需要缓存快照。
            string? text = Clipboard.Instance.Text;
            return text ?? string.Empty;
        }

        private void OnClipboardSet(string text)
        {
            Clipboard.Instance.Text = text ?? string.Empty;
        }

        // ---------- 原生路径选择器 ----------

        /// <summary>
        /// 打开 Eto 抽象层的对话框（后端各自落成 WinForms / GTK / macOS 的原生选择器）。
        /// 本机只实证 WinForms 后端；其余后端只写不验，边界记在交接文档 7.7.4。
        /// </summary>
        /// <param name="request">编辑器发来的请求。</param>
        /// <returns>选中的路径；取消或没有可依附的窗口时 null。</returns>
        private string? PickPath(UiPathPickerRequest request)
        {
            if (request == null) return null;
            Window? owner = ParentWindow;
            if (owner == null) return null;             // 控件还没进窗口：等同取消

            string current = request.CurrentPath ?? string.Empty;

            if (request.Kind == UiPathPickerKind.Directory)
            {
                var dialog = new SelectFolderDialog
                {
                    Title = request.Title.Length > 0 ? request.Title : "选择文件夹",
                };
                if (current.Length > 0 && System.IO.Directory.Exists(current)) dialog.Directory = current;
                return dialog.ShowDialog(owner) == DialogResult.Ok ? dialog.Directory : null;
            }

            var file = new OpenFileDialog
            {
                Title = request.Title.Length > 0 ? request.Title : "打开",
            };

            // 契约的"名称|模式"在这里翻成 Eto 的 FileFilter；目录选择器不吃过滤器。
            foreach (UiPathFilter entry in request.ParseFilters())
            {
                file.Filters.Add(new FileFilter(entry.Name, entry.Pattern.Split(';')));
            }

            if (current.Length > 0)
            {
                try
                {
                    string? dir = System.IO.Path.GetDirectoryName(current);
                    // Eto 的 OpenFileDialog.Directory 是 Uri，SelectFolderDialog 的才是 string（实测）。
                    if (!string.IsNullOrEmpty(dir) && System.IO.Directory.Exists(dir)) file.Directory = new Uri(dir);
                    if (System.IO.File.Exists(current)) file.FileName = System.IO.Path.GetFileName(current);
                }
                catch (Exception ex) when (ex is ArgumentException || ex is UriFormatException
                                           || ex is System.IO.PathTooLongException || ex is NotSupportedException)
                {
                    // 起始位置给不了就算了，不值得把一次点击炸掉。
                }
            }

            return file.ShowDialog(owner) == DialogResult.Ok ? file.FileName : null;
        }

        // ---------- 光标 ----------

        private void OnCursorRequested(UiCursor cursor)
        {
            switch (cursor)
            {
                case UiCursor.Text:
                    Cursor = Cursors.IBeam;
                    break;
                case UiCursor.ResizeHorizontal:
                    Cursor = Cursors.SizeLeft;
                    break;
                case UiCursor.ResizeVertical:
                    Cursor = Cursors.SizeTop;
                    break;
                case UiCursor.Hand:
                    Cursor = Cursors.Pointer;
                    break;
                case UiCursor.Wait:
                    // Eto 的 CursorType 里没有"等待"这一档（ilspycmd -t Eto.Forms.CursorType 实证，
                    // 一共 17 档：Default/Arrow/Crosshair/Pointer/Move/IBeam/VerticalSplit/
                    // HorizontalSplit/SizeAll/SizeLeft/SizeTop/SizeRight/SizeBottom/四个角）。
                    // 这里退回默认箭头，而不是自己造一个跨平台行为不明的光标。
                    Cursor = Cursors.Default;
                    break;
                default:
                    Cursor = Cursors.Default;
                    break;
            }
        }

        // ---------- 弹层 ----------

        private void OnPopupRequested(PopupRequest request)
        {
            _pendingPopup = request;

            EtoPopupWindow popup = EnsurePopup();

            // DeviceRect 已经是设备像素且相对自绘表面，这里只做一次"表面 → 屏幕"的平移，
            // 绝不再乘 scale。
            RectangleF local = new RectangleF(request.DeviceRect.Left, request.DeviceRect.Top,
                                              request.DeviceRect.Width, request.DeviceRect.Height);
            RectangleF onScreen = RectangleToScreen(local);

            Point screenTopLeft = new Point((int)Math.Round(onScreen.Left), (int)Math.Round(onScreen.Top));
            Size deviceSize = new Size((int)Math.Round(request.DeviceRect.Width),
                                       (int)Math.Round(request.DeviceRect.Height));
            float itemHeight = ItemHeightOf();

            popup.Show(ParentWindow, screenTopLeft, deviceSize, _host.Events.Popups.DisplayItems,
                       _host.Events.Popups.DisplayedIndex - _host.Events.Popups.DisplayFirstIndex,
                       itemHeight, _scale);
        }

        private void OnPopupClosedRequested()
        {
            _pendingPopup = null;
            Application? app = Application.Instance;
            if (app == null)
            {
                ClosePopupWindow();
                return;
            }

            // 正在弹层自己的鼠标事件里，不能当场把它 Dispose 掉，扔回消息循环再说。
            app.AsyncInvoke(new Action(ClosePopupWindow));
        }

        private EtoPopupWindow EnsurePopup()
        {
            EtoPopupWindow? popup = _popup;
            if (popup != null) return popup;

            popup = new EtoPopupWindow(_host.Root.Engine, _host.Root.Theme);
            popup.ItemChosen += OnPopupItemChosen;
            _popup = popup;
            return popup;
        }

        /// <summary>
        /// 弹层里选了第几项 → 把它当作一次内核指针事件喂回去。
        /// </summary>
        /// <remarks>
        /// 为什么不直接改模型：写回要走内核那条路（DropdownEditor.ApplySelection → 网格 → 会话），
        /// 宿主自己复制一套写回逻辑就等于有两条真相。这里把点击翻译成内核的坐标，
        /// 让内核自己的弹层管理器做命中与选择。
        /// </remarks>
        private void OnPopupItemChosen(int index)
        {
            PopupRequest? pending = _pendingPopup;
            if (pending == null) return;
            PopupRequest request = pending.Value;
            int count = _host.Events.Popups.DisplayItemCount;
            if (count == 0) return;
            if (index < 0 || index >= count) return;

            float itemHeight = ItemHeightOf();
            float x = request.LogicalRect.Left + request.LogicalRect.Width * 0.5f;
            float y = request.LogicalRect.Top + (index + 0.5f) * itemHeight;
            _host.PointerDown(x, y, PointerButton.Primary);
        }

        /// <summary>
        /// 行高只问内核：它来自编辑器自己的 ItemHeight，窗口化弹层不能用"总高 ÷ 全量项数"反推。
        /// </summary>
        private float ItemHeightOf()
        {
            return _host.Events.Popups.DisplayItemHeight;
        }

        private void ClosePopupWindow()
        {
            EtoPopupWindow? popup = _popup;
            if (popup == null) return;
            _popup = null;
            popup.ItemChosen -= OnPopupItemChosen;
            popup.Dispose();
        }

        /// <summary>内核说弹层内容变了（flags 勾选态）：让弹层重画一次。</summary>
        private void OnPopupContentChanged()
        {
            EtoPopupWindow? popup = _popup;
            if (popup == null) return;
            popup.Refresh(_host.Events.Popups.DisplayedIndex - _host.Events.Popups.DisplayFirstIndex);
        }

        // ---------- 坐标 ----------

        private float LogicalX(float deviceX)
        {
            return EtoHostGeometry.ToLogicalX(deviceX, _scale);
        }

        private float LogicalY(float deviceY)
        {
            return EtoHostGeometry.ToLogicalY(deviceY, _scale);
        }

        // ---------- 释放 ----------

        /// <summary>
        /// 释放控件持有的原生资源。
        /// </summary>
        /// <remarks>
        /// 覆写的是 <c>Eto.Widget.Dispose(bool)</c> 而不是 <c>Dispose()</c>：
        /// Eto 的 <c>Widget.Dispose()</c> 是**非虚**的公开方法，重新声明一份会触发 CS0108，
        /// 而本工程要求 0 警告。走虚方法那条路还有个好处：框架自己调 <c>Widget.Dispose()</c>
        /// 时也会走到这里，资源不会漏。
        /// </remarks>
        /// <param name="disposing">是否由调用方显式释放。</param>
        protected override void Dispose(bool disposing)
        {
            if (!_disposed && disposing)
            {
                _disposed = true;
                _timer.Stop();
                _timer.Elapsed -= OnTick;
                ClosePopupWindow();
                _surface.Dispose();
                _systemTheme?.Dispose();
                _host.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
