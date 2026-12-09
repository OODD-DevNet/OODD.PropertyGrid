// WinUI 3 宿主适配 · 独立弹出层窗口（B 层，重量层）。
//
// 为什么用二级窗口而不是 XAML Popup：Popup 仍在同一顶层 HWND 里，最底行的下拉会被窗口下沿裁掉，
// "完整可见"这件事就演示不出来（Phase-0 探针 README 里的同一条结论）。
// 二级 Window 是真正独立的顶层，能越出主窗边界。
//
// 这个类**只做窗口该做的事**：把给定矩形搬到位、把候选项画出来、把"点了第几行"报出去。
// 摆在哪儿、开几次、选完之后写回哪里——那些全在 A 层的 WinUiPopupLayerLogic 里，
// 那一份是无头可测的；本类里没有一条判断能在那里被验证，所以本类里不留判断。
//
// 定位口径（一条都不能错）：
//   · 传进来的 screenRect 已经是**设备像素**（A 层已经把表面原点加过一次）；
//   · AppWindow.Move/Resize 要的也是设备像素；
//   · 两者之间**不再有任何换算**——再乘一次 scale 就是 DPI 换算做两次。
//
// 一条纪律：**不抢焦点**。
//   显示走 AppWindow.Show(false)：窗口出来但不激活。弹层一旦抢了焦点，
//   主表面那颗隐藏输入法代理就再也收不到键，表现是"下拉一开就再也打不了字"。
//   IWinUiPopupWindow.Activate 留在契约里只是为了"抢焦点"可被记账，不是给适配层用的。
//
// 内容渲染：共享引擎 + 主题色把 Items 逐行画到 SKXamlCanvas；
// 单项高度用 A 层从内核拿到的那一份（DropdownEditor.ItemHeight），这里不反推。

using System;
using System.Collections.Generic;
using Colors = Microsoft.UI.Colors;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using SkiaSharp;
using SkiaSharp.Views.Windows;
using OODD.Ui;

namespace OODD.Ui.Hosts.WinUi
{
    /// <summary>独立弹出层：一个真正独立的顶层窗口，内容是下拉的候选项。</summary>
    public sealed class WinUiPopupLayer : Window, IWinUiPopupWindow, IDisposable
    {
        private readonly TextEngine _engine;
        private readonly SKXamlCanvas _canvas;
        private readonly SKPaint _textPaint;
        private readonly SKPaint _selectedTextPaint;
        private readonly SKPaint _bgPaint;
        private readonly SKPaint _gridPaint;
        private readonly SKPaint _selectedPaint;

        private IReadOnlyList<string> _items = Array.Empty<string>();
        private int _selectedIndex = -1;
        private double _scale = 1.0;
        private float _itemHeight = 20f;
        private bool _shown;
        private bool _disposed;

        /// <inheritdoc />
        public event Action<int>? ItemPicked;

        /// <summary>构造弹层窗口。</summary>
        /// <param name="theme">主题令牌。默认取内核的亮色主题。</param>
        public WinUiPopupLayer(UiTheme theme)
        {
            _engine = new TextEngine();
            _textPaint = new SKPaint { Color = theme.ValueColor };
            _selectedTextPaint = new SKPaint { Color = theme.ModernChrome ? SKColors.White : theme.PanelColor };
            _bgPaint = new SKPaint { Color = theme.PopupBgColor };
            _gridPaint = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = 1f, Color = theme.GridLineColor };
            _selectedPaint = new SKPaint { Color = theme.AccentColor };

            _canvas = new SKXamlCanvas
            {
                // 设备像素表面：缩放由 OnPaint 按同一口径乘一次（见那里）。
                IgnorePixelScaling = false,
                Background = new SolidColorBrush(Colors.Transparent),
            };
            _canvas.PaintSurface += OnPaint;
            _canvas.PointerPressed += OnPointerPressed;

            Grid root = new Grid();
            root.Children.Add(_canvas);
            Content = root;
        }

        /// <inheritdoc />
        public void ShowAt(SKRectI screenRect, IReadOnlyList<string> items, int selectedIndex, double scale, float itemHeight)
        {
            _items = items ?? Array.Empty<string>();
            _selectedIndex = selectedIndex;
            _scale = scale > 0 ? scale : 1.0;
            _itemHeight = itemHeight > 0 ? itemHeight : 20f;

            // 只搬不改：screenRect 已是设备像素，A 层已经加过表面原点。
            AppWindow.Move(new PointInt32(screenRect.Left, screenRect.Top));
            AppWindow.Resize(new SizeInt32(Math.Max(1, screenRect.Width), Math.Max(1, screenRect.Height)));

            // 显示但不激活（抢焦点会断掉主表面的键盘通道，见文件头那条纪律）。
            if (!_shown)
            {
                AppWindow.Show(false);
                _shown = true;
            }

            _canvas.Invalidate();
        }

        /// <inheritdoc />
        public void Hide()
        {
            try
            {
                AppWindow.Hide();
            }
            catch (InvalidOperationException)
            {
                // 窗口还没就绪或已经关掉：收弹层是尽力而为，不该拖垮宿主。
            }
        }

        /// <inheritdoc />
        public void InvalidateSurface()
        {
            // 候选项是内核那份活列表：重画一遍就会读到新的勾选标记。
            if (_disposed) return;
            _canvas.Invalidate();
        }

        /// <inheritdoc />
        public void SetHighlightedIndex(int index)
        {
            _selectedIndex = index;
        }

        /// <inheritdoc />
        /// <remarks>
        /// 契约里的这一条**只存在于契约里**：适配层从不调它（本类自己也没调用点）。
        /// 它是 <see cref="Window.Activate()"/> 的转手，留着是为了"抢焦点"这件事
        /// 在 A 层的假窗口里能被记账、能被证伪。
        /// </remarks>
        void IWinUiPopupWindow.Activate()
        {
            Activate();
        }

        private void OnPaint(object? sender, SKPaintSurfaceEventArgs e)
        {
            SKCanvas canvas = e.Surface.Canvas;
            canvas.Clear(SKColors.Transparent);

            canvas.Save();
            canvas.Scale((float)_scale);   // 与主表面同一口径：逻辑→设备只做这一次

            float rowH = _itemHeight;
            float width = e.Info.Width / (float)_scale;
            float height = _items.Count * rowH;

            SKRect box = SKRect.Create(0f, 0f, width, height);
            canvas.DrawRect(box, _bgPaint);
            canvas.DrawRect(box, _gridPaint);

            for (int i = 0; i < _items.Count; i++)
            {
                float top = i * rowH;
                bool selected = i == _selectedIndex;
                if (selected)
                {
                    canvas.DrawRect(SKRect.Create(0f, top, width, rowH), _selectedPaint);
                }

                SKPaint paint = selected ? _selectedTextPaint : _textPaint;
                _engine.Draw(canvas, _items[i], 6f, top + rowH * 0.72f, 14f, paint);
            }

            canvas.Restore();
        }

        private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
        {
            // XAML 已给逻辑 DIP；行下标由 A 层那一个纯函数算，窗口这边不养第二套几何。
            Windows.Foundation.Point p = e.GetCurrentPoint(_canvas).Position;
            int index = WinUiPopupLayerLogic.IndexAtLogicalY((float)p.Y, _itemHeight, _items.Count);
            if (index < 0) return;

            ItemPicked?.Invoke(index);
        }

        /// <summary>释放本弹层持有的原生资源（文本引擎与常驻画笔）。</summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            _canvas.PaintSurface -= OnPaint;
            _canvas.PointerPressed -= OnPointerPressed;

            _engine.Dispose();
            _textPaint.Dispose();
            _selectedTextPaint.Dispose();
            _bgPaint.Dispose();
            _gridPaint.Dispose();
            _selectedPaint.Dispose();
        }
    }
}
