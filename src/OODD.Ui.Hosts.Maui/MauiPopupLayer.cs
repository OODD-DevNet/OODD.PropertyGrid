// 重量层弹层：二级 MAUI Window（真独立顶层 HWND）。
//
// 为什么必须是独立顶层窗口：MAUI **没有跨窗口浮层原语**
// （Microsoft.Maui.Controls 里没有 Popup / Overlay 这类能挂在另一个窗口之上的东西），
// 留在主窗里就一定会被主窗裁掉，最底行那一项就永远"显示不全"。
// 二级 Window 是真独立的顶层 HWND，能越出主窗边界。
//
// 摆位口径（这一段最要紧）：
//   目标是把弹层的**客户区**正好摆在模型算出来的矩形上。
//   MAUI 的 Window.X/Y/Width/Height 是 DIP，经 WindowExtensions 映射成 AppWindow.Move/Resize；
//   而 AppWindow 搬的是**窗口框**（含标题栏与 Win11 的不可见缩放边），不是客户区。
//   差的就是这段边框。这里不猜：GetWindowRect / GetClientRect / ClientToScreen 三件套量出来，
//   再用 Win32 SetWindowPos 把窗口框摆到"目标客户区原点 − 左边框/上边框"处。
//   摆完再量一次，误差 ≤1px 就算准，最多修三轮（标题栏高度随缩放变，一次不一定够）。
//
// 内容渲染：条目逐行画到弹层自己的 SKCanvasView。点击回传行索引，
// 由宿主把它还原成落在弹层行上的指针事件交回内核——宿主不复制提交逻辑。

using System;
using System.Collections.Generic;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Platform;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Editors;
using MauiWindow = Microsoft.Maui.Controls.Window;
using WinWindow = Microsoft.UI.Xaml.Window;

namespace OODD.Ui.Hosts.Maui
{
    /// <summary>MAUI 上的重量层弹层窗口。</summary>
    internal sealed class MauiPopupLayer : IDisposable
    {
        private readonly SKCanvasView _canvas;
        private readonly MauiWindow _window;
        private readonly UiPaints _paints = new UiPaints();

        private IReadOnlyList<string> _items = Array.Empty<string>();
        private int _selectedIndex = -1;
        private UiTheme _theme = UiTheme.Light();
        private float _itemHeight = 20f;

        private float _scale = 1f;
        private bool _scaleKnown;
        private bool _disposed;

        private int _wantX;
        private int _wantY;
        private int _wantW;
        private int _wantH;
        private bool _wantSet;

        /// <summary>
        /// 条目行高（逻辑单位）。必须与内核里那个编辑器自己的 ItemHeight 一致：
        /// 内核 PopupLayerManager.SelectAt 是用 <c>content.ItemHeight</c> 把点击位置换算成行号的，
        /// 宿主这边画多高就按多高反算，两边不一致会选中错行。
        /// </summary>
        public float ItemHeight
        {
            get { return _itemHeight; }
            set { _itemHeight = value > 0f ? value : 20f; }
        }

        /// <summary>用户点中了第几行（0 基）。宿主拿它投影回内核，不在这里提交。</summary>
        public event Action<int>? ItemPicked;

        /// <summary>构造弹层窗口并打开它。</summary>
        public MauiPopupLayer()
        {
            _canvas = new SKCanvasView
            {
                // 设备像素表面：缩放由本层自己做一次（与主表面同一口径）。
                IgnorePixelScaling = false,
                EnableTouchEvents = true,
            };
            _canvas.PaintSurface += OnPaint;
            _canvas.Touch += OnTouch;

            ContentPage page = new ContentPage
            {
                BackgroundColor = Colors.White,
                Content = _canvas,
            };
            _window = new MauiWindow
            {
                Page = page,
                Title = "OODD 弹层",
            };

            // MAUI 的 OpenWindow 是同步的：它把窗口登记进 Application 再 invoke 命令映射，
            // 命令映射直接建平台窗口并激活，返回时 HWND 已经存在。
            Microsoft.Maui.Controls.Application? app = Microsoft.Maui.Controls.Application.Current;
            if (app == null) throw new InvalidOperationException("MAUI Application.Current 为空，弹层无处安放。");
            app.OpenWindow(_window);
        }

        /// <summary>
        /// 把弹层客户区摆到屏幕设备像素的 (x, y)，客户区尺寸 (w, h)。
        /// 这四个数已经是设备像素，**不再乘任何 scale**。
        /// </summary>
        /// <param name="x">屏幕设备像素 x。</param>
        /// <param name="y">屏幕设备像素 y。</param>
        /// <param name="w">客户区宽（设备像素）。</param>
        /// <param name="h">客户区高（设备像素）。</param>
        public void Place(int x, int y, int w, int h)
        {
            _wantX = x;
            _wantY = y;
            _wantW = w;
            _wantH = h;
            _wantSet = true;
            ApplyPlacement();
        }

        /// <summary>换一批条目与主题色。</summary>
        /// <param name="request">弹层请求。</param>
        /// <param name="theme">主题。</param>
        /// <param name="highlightedIndex">内核当前显示高亮（相对可见窗口）；空表示沿用请求里的已提交值。</param>
        /// <param name="visibleItems">窗口化内容只画可见窗口那一段；空表示用请求的全量项。</param>
        public void Update(PopupRequest request, UiTheme theme, int? highlightedIndex = null,
                           IReadOnlyList<string>? visibleItems = null)
        {
            _items = visibleItems ?? request.Items ?? Array.Empty<string>();
            _selectedIndex = highlightedIndex ?? request.SelectedIndex;
            _theme = theme;
            _paints.Apply(theme);
            if (!_disposed) _canvas.InvalidateSurface();
        }

        /// <summary>
        /// 重画弹层内容（不挪位置、不改尺寸）。
        ///
        /// 为什么需要它：flags 勾一位之后弹层还开着，勾选标记变了。
        /// 候选项是内核那份**活列表**，重画一遍就会读到新文本。
        /// </summary>
        public void Refresh()
        {
            if (_disposed) return;
            _canvas.InvalidateSurface();
        }

        /// <summary>
        /// 键盘挪高亮后重画：高亮底色读的是 <see cref="_selectedIndex"/>，
        /// 只 Invalidate 不改它，画面会一直停在开层时那一行。
        /// </summary>
        public void Refresh(int highlightedIndex)
        {
            if (_disposed) return;
            _selectedIndex = highlightedIndex;
            _canvas.InvalidateSurface();
        }

        /// <summary>关闭并释放。</summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            _canvas.PaintSurface -= OnPaint;
            _canvas.Touch -= OnTouch;
            _paints.Dispose();

            // 关掉平台窗口（MAUI 的 CloseWindow 映射到平台 Window.Close）。
            // 弹层是"内核请求开着才开着"的东西，内核一关就必须真的关掉，
            // 否则屏幕上会留一个点不掉的下拉。
            try
            {
                Microsoft.Maui.Controls.Application? app = Microsoft.Maui.Controls.Application.Current;
                if (app != null) app.CloseWindow(_window);
            }
            catch
            {
                // 应用正在退出：窗口已经没了。
            }
        }

        // ---------- 摆位 ----------

        private void ApplyPlacement()
        {
            if (!_wantSet || _disposed) return;
            IntPtr hwnd = WindowHandle();
            if (hwnd == IntPtr.Zero) return;     // 平台窗口还没建好，下一帧再来

            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (!Win32.TryMeasure(hwnd, out Win32.WindowMetrics m)) return;

                int x = _wantX - m.BorderLeft;
                int y = _wantY - m.BorderTop;
                int w = _wantW + m.BorderLeft + m.BorderRight;
                int h = _wantH + m.BorderTop + m.BorderBottom;

                if (!Win32.SetWindowPos(hwnd, IntPtr.Zero, x, y, w, h, Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE))
                    return;

                if (!Win32.TryMeasure(hwnd, out Win32.WindowMetrics after)) return;
                bool placed = Math.Abs(after.ClientX - _wantX) <= 1
                           && Math.Abs(after.ClientY - _wantY) <= 1
                           && Math.Abs(after.ClientWidth - _wantW) <= 1
                           && Math.Abs(after.ClientHeight - _wantH) <= 1;
                if (placed) return;
            }
        }

        private IntPtr WindowHandle()
        {
            try
            {
                if (_window.Handler?.PlatformView is WinWindow w) return w.GetWindowHandle();
            }
            catch
            {
                // 窗口句柄还没建好。
            }
            return IntPtr.Zero;
        }

        // ---------- 绘制 ----------

        private void OnPaint(object? sender, SKPaintSurfaceEventArgs e)
        {
            // 缩放口径与主表面一致：Skia 表面设备像素 ÷ MAUI 布局 DIP 宽。
            double logicalWidth = _canvas.Width;
            if (logicalWidth <= 0) return;
            float scale = e.Info.Width / (float)logicalWidth;
            if (scale <= 0) return;
            _scale = scale;
            _scaleKnown = true;

            SKCanvas canvas = e.Surface.Canvas;
            canvas.Clear(_theme.PopupBgColor);

            canvas.Save();
            canvas.Scale(scale);                    // 逻辑→设备，只做这一次

            float rowH = _itemHeight;
            float width = e.Info.Width / scale;
            float height = _items.Count * rowH;

            canvas.DrawRect(SKRect.Create(0f, 0f, width, height), _paints.PopupBg);
            canvas.DrawRect(SKRect.Create(0f, 0f, width, height), _paints.Grid);

            TextEngine engine = UiTextServices.Current;
            for (int i = 0; i < _items.Count; i++)
            {
                float top = i * rowH;
                bool selected = i == _selectedIndex;
                if (selected)
                {
                    _paints.Fill.Color = _theme.ModernChrome ? _theme.AccentColor : _theme.SelectionColor;
                    canvas.DrawRect(SKRect.Create(0f, top, width, rowH), _paints.Fill);
                }
                _paints.Value.Color = selected && _theme.ModernChrome ? SKColors.White : _theme.ValueColor;
                engine.Draw(canvas, _items[i], 6f, top + rowH * 0.72f, _theme.ValueFontSize, _paints.Value);
            }

            canvas.Restore();
        }

        // ---------- 指针 ----------

        private void OnTouch(object? sender, SKTouchEventArgs e)
        {
            if (e.ActionType != SKTouchAction.Pressed) return;
            if (!_scaleKnown) return;

            // 触摸坐标与表面同口径（设备像素），除一次回到逻辑。
            float y = MauiHostGeometry.ToLogicalY((float)e.Location.Y, _scale);
            int index = (int)Math.Floor(y / _itemHeight);
            if (index < 0 || index >= _items.Count) return;
            ItemPicked?.Invoke(index);
        }
    }
}
