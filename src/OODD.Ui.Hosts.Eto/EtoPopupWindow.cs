// Eto 宿主适配 · 重量层弹层（**框架壳层**）。
//
// Eto 2.10.0 **没有** Popup / OverlayPopup 这类类型（ilspycmd -l c Eto.dll 实证，
// 见 FINDINGS 第 5 条），而 Drawable/Container 会被父容器裁切，
// 所以"逃出父容器裁剪"的唯一 Eto 级机制是**无边框顶层 Form**。
//
// 为什么不复用 ContextMenu：ContextMenu 的条目是系统样式画的菜单项，
// 字号/行高/配色全归宿主，量不出"我们自己那一套行"——
// 而属性网格的下拉必须和网格里的下拉长得一模一样，所以这里自己画。
//
// 定位口径：PopupRequest.DeviceRect 已经是设备像素、且相对自绘表面，
// 所以这里只做一次"表面 → 屏幕"的平移（Control.RectangleToScreen，
// WinForms 后端下就是 swf 的 PointToScreen，纯加法不乘系数），绝不再乘 scale。
//
// 生命周期：一次弹层一个 Form。关掉即 Dispose，不复用——
// 复用要处理"上一次的尺寸/内容/焦点"三种脏状态，比多分配一个窗口的代价更贵。

using System;
using System.Collections.Generic;
using Eto.Drawing;
using Eto.Forms;
using SkiaSharp;
using OODD.Ui;

namespace OODD.Ui.Hosts.Eto
{
    /// <summary>
    /// 无边框顶层窗承载的下拉弹层。
    /// </summary>
    public sealed class EtoPopupWindow : IDisposable
    {
        private readonly Form _form;
        private readonly Drawable _content;
        private readonly EtoBitmapSurface _surface = new EtoBitmapSurface();
        private readonly TextEngine _engine;
        private readonly UiPaints _paints = new UiPaints();
        private readonly UiTheme _theme;

        private IReadOnlyList<string> _items = new string[0];
        private Point _lastLocation = new Point(-1, -1);
        private Size _lastSize = new Size(-1, -1);
        private double _scale = 1.0d;
        private float _itemHeight = 20f;
        private int _selected = -1;
        private int _hover = -1;
        private bool _disposed;

        /// <summary>构造弹层。</summary>
        /// <param name="engine">文本引擎（与主表面共用同一个，避免两套字形度量）。</param>
        /// <param name="theme">主题令牌。</param>
        public EtoPopupWindow(TextEngine engine, UiTheme theme)
        {
            _engine = engine ?? throw new ArgumentNullException(nameof(engine));
            _theme = theme;

            _content = new Drawable();
            _content.CanFocus = false;   // 弹层不抢焦点：焦点留在主窗的网格上，
                                         // 这样选完一项之后键盘还走同一条桥，不用二次激活。
            _content.Paint += OnPaint;
            _content.MouseDown += OnMouseDown;
            _content.MouseMove += OnMouseMove;
            _content.MouseLeave += OnMouseLeave;

            _form = new Form
            {
                Title = "OODD 属性网格下拉",
                Content = _content,
                WindowStyle = WindowStyle.None,
                ShowInTaskbar = false,
                Resizable = false,
                Maximizable = false,
                Minimizable = false,
                Topmost = false,
            };
        }

        /// <summary>用户选了第几项（-1 表示没选）。</summary>
        public event Action<int>? ItemChosen;

        /// <summary>当前显示的候选项，顺序与 <c>PopupRequest.Items</c> 一致。</summary>
        public IReadOnlyList<string> Items
        {
            get { return _items; }
        }

        /// <summary>弹层窗口（供宿主把它挂到自己的 owner 上）。</summary>
        public Window Window
        {
            get { return _form; }
        }

        /// <summary>
        /// 把弹层摆到屏幕上的绝对位置（设备像素），并刷新内容与选中项。
        /// </summary>
        /// <param name="owner">主窗。弹层以它为 owner，跟着它显示与收起。</param>
        /// <param name="screenTopLeft">屏幕绝对位置（设备像素）。</param>
        /// <param name="deviceSize">弹层尺寸（设备像素）。</param>
        /// <param name="items">候选项。</param>
        /// <param name="selectedIndex">当前选中项下标。</param>
        /// <param name="itemHeight">单项高度（逻辑单位）。</param>
        /// <param name="scale">设备像素 / 逻辑单位。</param>
        public void Show(Window owner, Point screenTopLeft, Size deviceSize, IReadOnlyList<string> items,
                         int selectedIndex, float itemHeight, double scale)
        {
            if (_disposed) return;
            if (_form.Owner == null && owner != null) _form.Owner = owner;

            _items = items ?? new string[0];
            _selected = selectedIndex;
            _itemHeight = itemHeight > 0f ? itemHeight : 20f;
            _scale = scale > 0d ? scale : 1.0d;

            if (!_lastLocation.Equals(screenTopLeft))
            {
                _form.Location = screenTopLeft;
                _lastLocation = screenTopLeft;
            }

            if (!_lastSize.Equals(deviceSize))
            {
                _form.ClientSize = deviceSize;
                _lastSize = deviceSize;
            }

            if (!_form.Loaded) _form.Show();
            else _form.Visible = true;

            _content.Invalidate();
        }

        /// <summary>关掉并释放弹层。</summary>
        public void Close()
        {
            if (_disposed) return;
            if (_form.Loaded) _form.Close();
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
            _content.Invalidate();
        }

        /// <summary>
        /// 键盘挪高亮后重画：行底色读的是 <see cref="_selected"/>，
        /// 只 Invalidate 不改它，画面会一直停在开层时那一行。
        /// </summary>
        public void Refresh(int highlightedIndex)
        {
            if (_disposed) return;
            _selected = highlightedIndex;
            _content.Invalidate();
        }

        // ---------- 绘制 ----------

        private void OnPaint(object? sender, PaintEventArgs e)
        {
            int deviceWidth = Math.Max(1, _content.Size.Width);
            int deviceHeight = Math.Max(1, _content.Size.Height);
            _surface.EnsureSize(deviceWidth, deviceHeight);

            _paints.Apply(_theme);

            SKCanvas canvas = _surface.Canvas;
            canvas.Save();
            canvas.Scale((float)_scale);   // 唯一一次逻辑→设备换算，与主表面同一条口径
            DrawRows(canvas);
            canvas.Restore();

            _surface.Blit(e.Graphics);
            e.Graphics.Flush();
        }

        private void DrawRows(SKCanvas canvas)
        {
            float width = _surface.DeviceWidth / (float)_scale;
            float height = _surface.DeviceHeight / (float)_scale;
            canvas.Clear(_theme.PopupBgColor);

            SKRect box = new SKRect(0f, 0f, width, height);
            canvas.DrawRect(box, _paints.PopupBg);
            canvas.DrawRect(box, _paints.Grid);

            for (int i = 0; i < _items.Count; i++)
            {
                SKRect row = new SKRect(box.Left, box.Top + i * _itemHeight, box.Right, box.Top + (i + 1) * _itemHeight);
                if (row.Top > height) break;
                bool selected = i == _selected;
                if (selected || i == _hover)
                {
                    // Modern 下选中行主题蓝实心（HandyControl），hover 仍淡 SelectionColor；Light 零回归。
                    if (_theme.ModernChrome && selected)
                    {
                        using (var hl = new SKPaint { Style = SKPaintStyle.Fill, Color = _theme.AccentColor })
                            canvas.DrawRect(row, hl);
                    }
                    else
                    {
                        canvas.DrawRect(row, _paints.Fill);
                    }
                }
                SKPaint text = _theme.ModernChrome && selected
                    ? new SKPaint { Color = SKColors.White, IsAntialias = true }
                    : _paints.Value;
                try
                {
                    _engine.Draw(canvas, _items[i], row.Left + 6f, row.Top + _itemHeight * 0.72f,
                                 _theme.ValueFontSize, SKTextAlign.Left, text);
                }
                finally
                {
                    if (!ReferenceEquals(text, _paints.Value)) text.Dispose();
                }
            }
        }

        // ---------- 指针 ----------

        private void OnMouseDown(object? sender, MouseEventArgs e)
        {
            int index = RowIndexOf(e.Location.Y);
            if (index >= 0)
            {
                Action<int>? handler = ItemChosen;
                if (handler != null) handler(index);
            }
            e.Handled = true;
        }

        private void OnMouseMove(object? sender, MouseEventArgs e)
        {
            int index = RowIndexOf(e.Location.Y);
            if (index == _hover) return;
            _hover = index;
            _content.Invalidate();
        }

        private void OnMouseLeave(object? sender, MouseEventArgs e)
        {
            if (_hover < 0) return;
            _hover = -1;
            _content.Invalidate();
        }

        /// <summary>
        /// 设备像素 Y → 行号。这里必须做且只做一次 ÷scale：
        /// 弹层的高度与行高按设备像素摆，而内容按逻辑像素画，两套口径在这一个式子里合上。
        /// </summary>
        private int RowIndexOf(float deviceY)
        {
            float logicalY = deviceY / (float)_scale;
            int index = (int)(logicalY / _itemHeight);
            if (index < 0 || index >= _items.Count) return -1;
            return index;
        }

        /// <summary>释放弹层持有的原生资源。</summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _surface.Dispose();
            _paints.Dispose();
            if (_form.Loaded) _form.Close();
        }
    }
}
