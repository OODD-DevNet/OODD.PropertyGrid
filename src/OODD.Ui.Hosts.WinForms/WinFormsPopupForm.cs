// 重量层弹层的真实窗口（框架壳层）：无边框、**不抢焦点**的顶层窗。
//
// 为什么不抢焦点这件事是这一条腿的生死线：
//   弹层一旦 Activate，键盘通道就改道了——之后的方向键、字符、IME 消息全进弹层窗，
//   主表面再也收不到，症状是"下拉一开就再也打不了字"。
//   所以这里用 ShowWithoutActivation + WS_EX_NOACTIVATE，并且**永不调用** Activate()。
//   这条纪律在 A 层用假窗口记账（WinFormsPopupLayerTests），真窗口这一侧只做一件事：不开。
//
// 画面从哪来：不自己排版。内核给的 IPopupContent 里有 PaintContent——
//   轻量层与重量层共用同一份绘制，于是"下拉列表在两条路径上长得一样"不是愿望，是事实。
//   这也是本腿不碰 System.Drawing 绘图 API 的原因：一碰就有了第二套排版。
//
// 坐标口径：ShowAt 给的宽高与位置都是**设备像素**，这里不再乘 scale；
//   绘制时 canvas.Scale(scale) 一次、再平移到弹层矩形原点，命中测试则在设备像素上除回来。

using System;
using System.Drawing;
using System.Windows.Forms;
using SkiaSharp;
using OODD.Ui.Layer;

namespace OODD.Ui.Hosts.WinForms
{
    /// <summary>
    /// 属性网格的 WinForms 重量层弹层窗口。由 <see cref="WinFormsPopupLayer"/> 驱动。
    /// </summary>
    public sealed class WinFormsPopupForm : Form, IWinFormsPopupWindow
    {
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;

        private readonly WinFormsPropertyGridHost _host;
        private readonly WinFormsSkiaSurface _surface = new WinFormsSkiaSurface();
        private bool _disposed;

        /// <summary>构造弹层窗口。</summary>
        /// <param name="host">纯逻辑宿主（绘制要从它拿主题、画笔与当前弹层内容）。</param>
        public WinFormsPopupForm(WinFormsPropertyGridHost host)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;

            // 本窗的尺寸就是设备像素，不接受框架按 DPI/字体再缩放一次。
            // （AutoScaleMode 不是虚成员，只能这样赋值——实测 CS0506。）
            this.AutoScaleMode = AutoScaleMode.None;

            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Color.White;

            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                   | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

            // 勾选态变了要重画：flags 勾一位之后弹层还开着，
            // 勾选标记不重画就是一份过期的假信息。
            _host.Events.Popups.ContentChanged += OnPopupContentChanged;
        }

        /// <summary>内核说弹层内容变了：重画一次。</summary>
        private void OnPopupContentChanged()
        {
            if (IsDisposed) return;
            Invalidate();
        }

        /// <summary>显示时不激活：键盘通道必须留在主表面。</summary>
        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        /// <inheritdoc />
        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW;
                return cp;
            }
        }

        /// <inheritdoc />
        public void ShowAt(int screenX, int screenY, int width, int height,
                          System.Collections.Generic.IReadOnlyList<string> items, int selectedIndex)
        {
            // items / selectedIndex 不在这里用：绘制走内核那份 PaintContent，
            // 这里再数一遍就是两套排版。契约要求收下它们，收下即可。
            if (width <= 0 || height <= 0) return;

            Location = new Point(screenX, screenY);
            Size = new Size(width, height);

            if (!Visible) Show();
            Invalidate();
        }

        /// <summary>
        /// 契约里的"抢焦点"那一条。适配层不会调它（调了键盘就断了），
        /// 真实现留在这里只为"真要激活时能激活"，行为与 Form.Activate 一致。
        /// </summary>
        void IWinFormsPopupWindow.Activate()
        {
            Activate();
        }

        /// <summary>点中一项：写回交给内核，宿主只把设备像素翻成逻辑坐标报过去。</summary>
        /// <param name="e">鼠标事件。</param>
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);

            // 设备像素 → 逻辑：这是本窗唯一一处除法。命中（网格二维 / 窗口化列表 /
            // 竖直列表分行）与收不收层都由内核决定，本窗不自己算下标、不自己 Hide，
            // 免得两处各算一次对不上。
            float scale = _host.ScaleFactor > 0f ? _host.ScaleFactor : 1f;
            _host.SelectPopupAt(e.X / scale, e.Y / scale);
        }

        /// <summary>
        /// 弹层窗上的滚轮：窗口化列表（字体族）滚自己的可见窗口，消费了才重画；
        /// 其余内容不认滚轮（老契约没有"滚轮关层"的重量层语义，宿主不处置）。
        /// </summary>
        /// <param name="e">滚轮事件。</param>
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (_host.SelectPopupWheel(e.Delta)) Invalidate();
        }

        /// <inheritdoc />
        protected override void OnPaint(PaintEventArgs e)
        {
            int width = ClientSize.Width;
            int height = ClientSize.Height;
            if (width <= 0 || height <= 0) return;

            _surface.Ensure(width, height);
            SKCanvas? canvas = _surface.Canvas;
            if (canvas == null) return;

            // 先铺一层不透明底：贴图走 32bpp BI_RGB，GDI 不看 alpha 通道，
            // 没铺底的地方就会把缓冲里的未定义字节直接显示出来。
            canvas.Clear(new SKColor(255, 255, 255));

            IPopupContent? content = _host.Events.Popups.Content;
            if (content != null)
            {
                float scale = _host.ScaleFactor > 0f ? _host.ScaleFactor : 1f;
                SKRect box = content.ContentBounds;

                canvas.Save();
                try
                {
                    canvas.Scale(scale);
                    canvas.Translate(-box.Left, -box.Top);
                    content.PaintContent(canvas, _host.Root.Theme, _host.Root.Paints);
                }
                finally
                {
                    canvas.Restore();
                }
            }

            IntPtr hdc = e.Graphics.GetHdc();
            try
            {
                _surface.BlitTo(hdc, 0, 0);
            }
            finally
            {
                e.Graphics.ReleaseHdc(hdc);
            }
        }

        /// <summary>
        /// 收起弹层就是 <see cref="Control.Hide"/>，接口那一份由它隐式实现——
        /// 不再自己声明一个 Hide()，否则"谁真的关了窗"就有两句话可说。
        /// </summary>
        protected override void Dispose(bool disposing)
        {
            if (disposing && !_disposed)
            {
                _disposed = true;
                _host.Events.Popups.ContentChanged -= OnPopupContentChanged;
                _surface.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
