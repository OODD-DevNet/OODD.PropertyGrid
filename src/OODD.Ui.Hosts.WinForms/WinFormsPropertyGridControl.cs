// WinForms 宿主适配的**框架壳层**：一个自绘控件，薄薄一层。
//
// 这一层只做四件事，其余全在纯逻辑层（WinFormsPropertyGridHost）里：
//   1. 给一块设备像素的表面（自建 SKSurface → GDI 贴图），绘制回调里调 Host.RenderTo；
//   2. 把 WinForms 的鼠标/键盘/输入法消息翻成归一化输入；
//   3. 把内核的弹层请求开成一块不抢焦点的顶层窗；
//   4. 焦点接管、剪贴板与动画定时器。
//
// 坐标口径（与纯逻辑层、WinFormsHostGeometry 一致）：
//   · 本控件的客户端面积就是**设备像素**（AutoScaleMode.None，不让框架按 DPI 再缩放一次）；
//   · 指针坐标进来时除一次 scale（WinFormsHostGeometry.ToLogicalX/Y），之后不再换算；
//   · 绘制时由基座 canvas.Scale(scale)（唯一一次）；
//   · 设备像素矩形（脏区、候选窗、弹层）直接用，只加表面原点，绝不再乘。
//
// 两条硬约束（与工程文件里的说明一致，LayerBoundaryTests 逐条扫源码把关）：
//   1. 不用 SkiaSharp.Views.WindowsForms（中央清单里没有，缓存里只有 4.152.1，
//      而本仓库把 SkiaSharp 钉在 3.119.4）；
//   2. 不用 System.Drawing 的绘图 API：贴图只用 gdi32 的 SetDIBitsToDevice，
//      System.Drawing 在本层出现的成员只有 PaintEventArgs.Graphics 的 GetHdc/ReleaseHdc
//      ——那是拿句柄，不是绘图。真出现 DrawString/Pen/Font，画面就只有 Windows 上对得齐。
//
// 输入法这一路（PlatformNative，见 TextInputBridgeMode）：
//   · 正文一律来自 WM_CHAR → OnKeyPress → TextInputAssembler（一次一个 UTF-16 码元，代理对在这拼）；
//     输入法上屏的成品串也走这一路，**不**从 GCS_RESULTSTR 取——两处都取就写两遍；
//   · 组合区（preedit）只来自 WM_IME_COMPOSITION 的 GCS_COMPSTR；
//   · WM_IME_ENDCOMPOSITION 只负责把 preedit 收掉，收完之后成品串才从 WM_CHAR 进来。

using System;
using System.Drawing;
using System.Windows.Forms;
using OODD.PropertyGrid;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Editors;
using SkiaSharp;

namespace OODD.Ui.Hosts.WinForms
{
    /// <summary>
    /// 属性网格的 WinForms 宿主控件。控件本身不画任何属性内容——画面全部来自内核。
    /// </summary>
    public sealed class WinFormsPropertyGridControl : Control, IWinFormsSurfaceOrigin
    {
        private const double TickMs = 16.0;

        private readonly WinFormsPropertyGridHost _host;
        private readonly WinFormsSkiaSurface _surface = new WinFormsSkiaSurface();
        private readonly WinFormsPopupForm _popupForm;
        private readonly WinFormsPopupLayer _popupLayer;
        private readonly TextInputAssembler _assembler = new TextInputAssembler();
        private readonly Timer _timer;

        private WinFormsImeBridge? _ime;
        private IntPtr _imeHwnd = IntPtr.Zero;
        private bool _timerRunning;
        private bool _disposed;

        /// <summary>构造控件，被描述的对象由它派生属性行。</summary>
        /// <param name="modelRoot">被描述的对象。</param>
        public WinFormsPropertyGridControl(object modelRoot)
            : this(new WinFormsPropertyGridHost(modelRoot))
        {
        }

        /// <summary>构造控件：属性网格已由调用方建好。</summary>
        /// <param name="grid">要承载的属性网格。</param>
        public WinFormsPropertyGridControl(PropertyGridWidget grid)
            : this(new WinFormsPropertyGridHost(grid))
        {
        }

        /// <summary>构造控件：使用已有的纯逻辑宿主。</summary>
        /// <param name="host">纯逻辑宿主。</param>
        public WinFormsPropertyGridControl(WinFormsPropertyGridHost host)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));

            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                   | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw
                   | ControlStyles.Selectable, true);
            TabStop = true;
            ImeMode = ImeMode.On;

            _popupForm = new WinFormsPopupForm(_host);
            _popupLayer = new WinFormsPopupLayer(_popupForm, this);

            _timer = new Timer();
            _timer.Interval = (int)TickMs;
            _timer.Tick += OnTimerTick;

            WireHost();
        }

        /// <summary>纯逻辑宿主。要跟内核说话时找它。</summary>
        public WinFormsPropertyGridHost Host
        {
            get { return _host; }
        }

        /// <summary>被承载的属性网格。</summary>
        public PropertyGridWidget Grid
        {
            get { return _host.Grid; }
        }

        private WinFormsSystemThemeBridge? _systemTheme;

        /// <summary>
        /// 跟随系统深浅色（默认不启用；启用后内核主题随注册表 AppsUseLightTheme 切换）。
        /// 与 <c>UseModernTheme</c>（宿主基类）互斥、后调者生效。
        /// 平台事件是否真的触发、开着弹层中途变色是否跟着换，归真机清单（U11）。
        /// </summary>
        public void UseSystemTheme()
        {
            if (_systemTheme == null)
            {
                _systemTheme = new WinFormsSystemThemeBridge(_host);
            }
            _systemTheme.Start();
        }

        /// <summary>
        /// 本控件的设备像素 / 逻辑单位比。
        /// 名字不叫 Scale：<c>Control.Scale(float)</c> 是个方法，同名属性会被它挡住（实测 CS0108）。
        /// </summary>
        public float DeviceScale
        {
            get { return WinFormsHostGeometry.ScaleFromDpi(DeviceDpi); }
        }

        // ---------- 宿主事件接线 ----------

        private void WireHost()
        {
            _host.InvalidateRequested = OnInvalidateRequested;
            _host.RepaintRequested += () => OnInvalidateRequested(SKRectI.Empty);
            _host.CursorRequested = OnCursorRequested;
            _host.CaretRectRequested = OnCaretRectRequested;
            _host.PopupClosed = OnPopupClosed;
            _host.ClipboardGet = ClipboardGet;
            _host.ClipboardSet = ClipboardSet;
            _host.HeavyPopupProvider = OnHeavyPopupRequested;
            _host.PathPickerHandler = PickPath;
            // 组合态出口这里刻意不接：壳层只在"Enter 该不该让给输入法"一处需要这个信息，
            // 而那一个布尔基座已经记着（Host.IsComposing），订阅一份自己再存一份就是两个真相。
        }

        /// <summary>
        /// 原生路径选择器：只有这一层（net8.0-windows）能 new 对话框。
        /// 纯逻辑宿主只挂一个委托，因此无头测试拿到的 Host.CanPick 为 false，
        /// 路径编辑器不会画一个点了没反应的假按钮。
        /// </summary>
        /// <param name="request">编辑器发来的请求。</param>
        /// <returns>选中的路径；取消时 null。</returns>
        private string? PickPath(UiPathPickerRequest request)
        {
            if (request == null) return null;

            if (request.Kind == UiPathPickerKind.Directory)
            {
                using (var dialog = new FolderBrowserDialog())
                {
                    if (request.Title.Length > 0) dialog.Description = request.Title;
                    string current = request.CurrentPath ?? string.Empty;
                    if (current.Length > 0 && System.IO.Directory.Exists(current)) dialog.SelectedPath = current;
                    return dialog.ShowDialog(this) == DialogResult.OK ? dialog.SelectedPath : null;
                }
            }

            using (var dialog = new OpenFileDialog())
            {
                dialog.Filter = request.Filter.Length > 0 ? request.Filter : "所有文件 (*.*)|*.*";
                if (request.Title.Length > 0) dialog.Title = request.Title;
                dialog.CheckFileExists = true;
                dialog.Multiselect = false;

                string current = request.CurrentPath ?? string.Empty;
                if (current.Length > 0)
                {
                    // 非法路径字符会让 GetDirectoryName 抛；这里只是给对话框一个起始目录，
                    // 挑不了就用默认目录，不值得把整个点击炸掉。
                    try
                    {
                        string? dir = System.IO.Path.GetDirectoryName(current);
                        if (!string.IsNullOrEmpty(dir) && System.IO.Directory.Exists(dir)) dialog.InitialDirectory = dir;
                        if (System.IO.File.Exists(current)) dialog.FileName = current;
                    }
                    catch (Exception ex) when (ex is ArgumentException || ex is System.IO.PathTooLongException
                                               || ex is NotSupportedException)
                    {
                        // 起始目录留空即可。
                    }
                }

                return dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null;
            }
        }

        private void OnInvalidateRequested(SKRectI dirtyPixelRect)
        {
            // 内核给的是设备像素脏区；本控件的客户端面积同样是设备像素，直接拿来用。
            if (dirtyPixelRect.Width <= 0 || dirtyPixelRect.Height <= 0)
            {
                Invalidate();
                return;
            }

            Invalidate(new Rectangle(
                dirtyPixelRect.Left, dirtyPixelRect.Top,
                dirtyPixelRect.Width, dirtyPixelRect.Height));
        }

        private void OnCursorRequested(UiCursor cursor)
        {
            Cursor = ToWinFormsCursor(cursor);
        }

        private bool OnHeavyPopupRequested(PopupRequest request)
        {
            return _popupLayer.TryShowPopup(request);
        }

        private void OnPopupClosed()
        {
            _popupForm.Hide();
        }

        // ---------- 输入法候选窗 ----------

        private void OnCaretRectRequested(SKRect caretDeviceRect)
        {
            GetSurfaceOrigin(out int originX, out int originY);
            if (!WinFormsImePlacement.TryGetCandidateAnchor(
                    caretDeviceRect, originX, originY, out int screenX, out int screenY))
            {
                return;
            }

            SKRect caretScreen = new SKRect(
                originX + caretDeviceRect.Left, originY + caretDeviceRect.Top,
                originX + caretDeviceRect.Right, originY + caretDeviceRect.Bottom);

            WinFormsImeBridge? ime = Ime;
            if (ime != null) ime.TrySetCandidateWindow(screenX, screenY, caretScreen);
        }

        /// <summary>
        /// 输入法桥。句柄换了就重建（控件被移到另一个窗口/句柄重建时，
        /// IME 上下文挂在句柄上，拿旧句柄读会读到上一个输入的残留）。
        /// </summary>
        private WinFormsImeBridge? Ime
        {
            get
            {
                if (!IsHandleCreated) return null;
                IntPtr hwnd = Handle;
                if (_ime == null || _imeHwnd != hwnd)
                {
                    _ime = new WinFormsImeBridge(hwnd);
                    _imeHwnd = hwnd;
                }

                return _ime;
            }
        }

        /// <inheritdoc />
        public void GetSurfaceOrigin(out int screenX, out int screenY)
        {
            screenX = 0;
            screenY = 0;
            if (!IsHandleCreated) return;

            // RectangleToScreen 给的就是设备像素：这里不乘不除。
            Point clientOrigin = RectangleToScreen(new Rectangle(0, 0, 1, 1)).Location;
            screenX = clientOrigin.X;
            screenY = clientOrigin.Y;
        }

        // ---------- 指针 ----------

        /// <inheritdoc />
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!Focused) Focus();

            float scale = DeviceScale;
            _host.PointerDown(
                WinFormsHostGeometry.ToLogicalX(e.X, scale),
                WinFormsHostGeometry.ToLogicalY(e.Y, scale),
                WinFormsKeyMap.ToPointerButton(e.Button));
        }

        /// <inheritdoc />
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);

            float scale = DeviceScale;
            _host.PointerMove(
                WinFormsHostGeometry.ToLogicalX(e.X, scale),
                WinFormsHostGeometry.ToLogicalY(e.Y, scale));
        }

        /// <inheritdoc />
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);

            float scale = DeviceScale;
            _host.PointerUp(
                WinFormsHostGeometry.ToLogicalX(e.X, scale),
                WinFormsHostGeometry.ToLogicalY(e.Y, scale));
        }

        /// <inheritdoc />
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);

            // 滚轮增量原样传（Win32 与其余宿主同为 ±120 一档）。
            float scale = DeviceScale;
            _host.Wheel(
                WinFormsHostGeometry.ToLogicalX(e.X, scale),
                WinFormsHostGeometry.ToLogicalY(e.Y, scale),
                e.Delta);
        }

        // ---------- 键盘 ----------

        /// <inheritdoc />
        protected override bool IsInputKey(Keys keyData)
        {
            // Tab / Enter / Esc 这些在 WinForms 里默认被对话框导航吃掉，
            // 而内核给它们排了活（切行、提交编辑、取消编辑）。这里声明"我要"。
            if (WinFormsKeyMap.IsInputKey(keyData & Keys.KeyCode)) return true;
            return base.IsInputKey(keyData);
        }

        /// <inheritdoc />
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);

            bool shift = e.Shift;
            bool ctrl = e.Control;
            bool alt = e.Alt;
            Keys key = e.KeyCode & Keys.KeyCode;

            if (ctrl && !alt)
            {
                // 控制键组合由壳层处理：内核的归一化输入里没有字母键。
                if (key == Keys.C) { CopyActiveCell(); e.Handled = true; return; }
                if (key == Keys.X) { CutActiveCell(); e.Handled = true; return; }
                if (key == Keys.V) { PasteIntoActiveCell(); e.Handled = true; return; }
                if (key == Keys.A) { SelectAllInActiveCell(); e.Handled = true; return; }
                if (key == Keys.Z) { _host.KeyDown(new KeyInfo(KeyAction.None, shift, true, false)); e.Handled = true; return; }
                if (key == Keys.Y) { _host.KeyDown(new KeyInfo(KeyAction.None, true, true, false)); e.Handled = true; return; }
            }

            // 组合进行中的 Enter 留给输入法：它要先确认候选。
            // 这一条与 WPF 腿同源（src/OODD.Ui.Hosts.Wpf/WpfPropertyGridControl.cs 的 OnPreviewKeyDown）。
            if (key == Keys.Return && _host.IsComposing) return;

            KeyAction action;
            if (!WinFormsKeyMap.TryMap(key, out action)) return;

            _host.KeyDown(new KeyInfo(action, shift, ctrl, alt));
            e.Handled = true;
        }

        /// <inheritdoc />
        protected override void OnKeyUp(KeyEventArgs e)
        {
            base.OnKeyUp(e);

            KeyAction action;
            if (!WinFormsKeyMap.TryMap(e.KeyCode & Keys.KeyCode, out action)) return;
            _host.KeyUp(new KeyInfo(action, e.Shift, e.Control, e.Alt));
        }

        /// <inheritdoc />
        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            base.OnKeyPress(e);

            // 控制字符（Tab/Enter/Esc…）放行给框架与内核的按键那条路处理，不能当正文。
            if (!WinFormsImeMessage.IsTextCodeUnit(e.KeyChar)) return;

            string text = _assembler.Append(e.KeyChar);
            if (text.Length > 0) _host.ImeText(text);
            e.Handled = true;
        }

        // ---------- 输入法消息 ----------

        /// <inheritdoc />
        protected override void WndProc(ref Message m)
        {
            // 先让框架把 IME 上下文更新完，再读——读在写前会拿到上一个串。
            base.WndProc(ref m);

            if (WinFormsImeMessage.IsComposition(m.Msg))
            {
                OnImeComposition(m.LParam.ToInt64());
            }
            else if (WinFormsImeMessage.IsEndComposition(m.Msg))
            {
                // 上屏或取消都到这一步：先把 preedit 收掉。
                // 成品串随后从 WM_CHAR 进来（一次一个码元），这里读 GCS_RESULTSTR 就会写两遍。
                if (_host.IsComposing) _host.ImeCommit(string.Empty);
            }
        }

        private void OnImeComposition(long flags)
        {
            if (!WinFormsImeMessage.HasCompositionString(flags)) return;

            WinFormsImeBridge? ime = Ime;
            if (ime == null) return;

            string composing = ime.GetCompositionString();
            if (composing.Length == 0)
            {
                // 组合区被清空（输入法内部取消）：按空提交收尾，不留残影。
                if (_host.IsComposing) _host.ImeCommit(string.Empty);
                return;
            }

            int caret = WinFormsImeMessage.CaretOffsetFromFlags(flags);
            if (caret > composing.Length) caret = composing.Length;
            if (caret < 0) caret = 0;

            // 组合串里的插入符位置只能算显示用：基座的 ReportComposition 会把偏移丢掉
            // （七个宿主一致），传进来是为了让这一条在换掉基座行为时立刻被测试发现。
            _host.ImeComposition(composing, caret);
        }

        // ---------- 焦点 ----------

        /// <inheritdoc />
        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            _host.FocusGrid();
        }

        /// <inheritdoc />
        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);

            // 焦点要走之前把挂着的半个代理对交出去——丢了就是少一个字，
            // 而且丢的是看不见的那一半。
            string tail = _assembler.Flush();
            if (tail.Length > 0) _host.ImeText(tail);

            _host.BlurGrid();
            _host.CaptureLost();
        }

        // ---------- 绘制与帧 ----------

        /// <inheritdoc />
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);

            int width = ClientSize.Width;
            int height = ClientSize.Height;
            if (width <= 0 || height <= 0) return;

            // 表面按设备像素尺寸建立，逻辑尺寸与缩放交给基座。
            // 高分屏（DeviceScale>1，例如 150% DPI 时＝1.5）下这一步才是“清晰”的根：
            // 用逻辑像素建表面再按设备像素贴图会让整张图被放大拉伸，既糊又可能溢出表面。
            int deviceWidth = (int)Math.Max(1, Math.Round(width * DeviceScale));
            int deviceHeight = (int)Math.Max(1, Math.Round(height * DeviceScale));
            _surface.Ensure(deviceWidth, deviceHeight);
            SKCanvas? canvas = _surface.Canvas;
            if (canvas == null) return;

            // RenderTo 收的是设备像素尺寸，基座内部按 DeviceScale 把逻辑布局撑满整块表面；
            // BlitTo 再按设备像素 1:1 贴到 DC。100% DPI 时 device==logical，行为与改动前一致。
            _host.RenderTo(canvas, deviceWidth, deviceHeight, DeviceScale);

            IntPtr hdc = e.Graphics.GetHdc();
            try
            {
                _surface.BlitTo(hdc, 0, 0);
            }
            finally
            {
                e.Graphics.ReleaseHdc(hdc);
            }

            EnsureTimer();
        }

        private void EnsureTimer()
        {
            if (_timerRunning || _disposed) return;
            _timer.Start();
            _timerRunning = true;
        }

        private void OnTimerTick(object? sender, EventArgs e)
        {
            bool changed = _host.Tick(TickMs);
            if (changed) Invalidate();

            // 空闲停表：没有待办动画就不占着计时器。
            if (!_host.Root.Frames.FramePending)
            {
                _timer.Stop();
                _timerRunning = false;
            }
        }

        // ---------- 剪贴板 ----------

        private string ClipboardGet()
        {
            try
            {
                return Clipboard.ContainsText() ? Clipboard.GetText() : string.Empty;
            }
            catch (Exception exception)
            {
                // 剪贴板被别的进程锁住时 WinForms 会抛 ExternalException。
                // 这里不挑类型：读不出来就当空，绝不能让一次复制把网格带崩。
                System.Diagnostics.Debug.WriteLine("剪贴板读取失败：" + exception.Message);
                return string.Empty;
            }
        }

        private void ClipboardSet(string text)
        {
            try
            {
                // WinForms 的 Clipboard 没有 WPF 那个 Flush()（实测 CS0117）：
                // SetText 已经把数据交给剪贴链，进程退出时由框架负责留在剪贴板上。
                Clipboard.SetText(text ?? string.Empty);
            }
            catch (Exception exception)
            {
                // 剪贴板被别的进程锁住时 WinForms 会抛 ExternalException。
                // 这里不挑类型：写不进去就当这次复制没发生，绝不能让它把网格带崩。
                System.Diagnostics.Debug.WriteLine("剪贴板写入失败：" + exception.Message);
            }
        }

        private void CopyActiveCell()
        {
            // 取值、脏判定、转换与错误显示都在网格里，宿主只负责把 Ctrl+C 转过来。
            // 七条腿各写一份"取当前格文本"迟早会漂移，新编辑器也总要漏一腿。
            _host.Grid.CopySelection();
        }

        private void CutActiveCell()
        {
            // 剪切是"复制 + 复位"，语义只在网格里有一份；壳层不自己取文本。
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

        // ---------- 生命周期 ----------

        /// <inheritdoc />
        protected override void Dispose(bool disposing)
        {
            if (disposing && !_disposed)
            {
                _disposed = true;

                _timer.Stop();
                _timerRunning = false;
                _timer.Dispose();

                _popupForm.Dispose();
                _surface.Dispose();
                _systemTheme?.Dispose();
                _host.Dispose();
            }

            base.Dispose(disposing);
        }

        private static Cursor ToWinFormsCursor(UiCursor cursor)
        {
            switch (cursor)
            {
                case UiCursor.Text: return Cursors.IBeam;
                case UiCursor.ResizeHorizontal: return Cursors.SizeWE;
                case UiCursor.ResizeVertical: return Cursors.SizeNS;
                case UiCursor.Hand: return Cursors.Hand;
                case UiCursor.Wait: return Cursors.WaitCursor;
                default: return Cursors.Default;
            }
        }
    }
}
