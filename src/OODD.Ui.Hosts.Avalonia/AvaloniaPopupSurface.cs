// Avalonia 宿主适配 · 下拉候选弹层表面。
//
// 为什么不用 ListBox / ItemsControl（FINDINGS 第 9 条）：
//   本工程不加载任何主题（Fluent / Simple 的 PackageVersion 不在仓库的集中管理清单里，
//   而并行任务不允许改 Directory.Packages.props）。没有主题就没有 ControlTheme，
//   ListBox / ItemsControl 没有模板就是空白——所以下拉候选列表必须**自绘成一块表面**。
//   Popup 本身不需要模板（11.3.18 直接把 Child 挂到 PopupHost 上），所以这条路走得通。
//
// 坐标：Popup 的偏移量与尺寸按 DIP 解释，而内核给的 LogicalRect 是逻辑单位（= DIP），
// 所以这里一次都不乘。DeviceRect 是设备像素，摆放时只在那一次除 scale。
//
// 字形度量：弹层里的字由**内核那一份 TextEngine** 画，字号/行高/配色全部取自内核主题——
// 弹层与主表面的字形度量、行高、选中色因此是同一套口径，可比。

using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Input;
using SkiaSharp;
using OODD.Ui;

namespace OODD.Ui.Hosts.Avalonia
{
    /// <summary>
    /// 下拉候选列表：一个自绘表面，挂在 Popup 里，点某一行回传索引。
    /// </summary>
    public sealed class AvaloniaPopupSurface : AvaloniaSkiaPictureControl
    {
        private readonly TextEngine _engine;
        private readonly SKPaint _fill = new SKPaint();
        private readonly SKPaint _text = new SKPaint();
        private readonly SKPaint _grid = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = 1f };

        private IReadOnlyList<string> _items = Array.Empty<string>();
        private int _selectedIndex = -1;
        private int _hover = -1;
        private float _itemHeight = 20f;
        private float _contentWidth = 1f;
        private float _contentHeight = 1f;
        private UiTheme _theme = UiTheme.Light();
        private bool _disposed;

        /// <summary>构造弹层表面。</summary>
        /// <param name="engine">内核的文本引擎（不归本表面所有，不在这里释放）。</param>
        public AvaloniaPopupSurface(TextEngine engine)
        {
            _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        }

        /// <summary>用户点中了第几行（顺序与候选项一致）。</summary>
        public event EventHandler<int>? ItemChosen;

        /// <summary>候选项。</summary>
        public IReadOnlyList<string> Items
        {
            get { return _items; }
        }

        /// <summary>换一帧内容。</summary>
        /// <param name="items">候选项。</param>
        /// <param name="selectedIndex">当前选中下标，-1 表示无选中。</param>
        /// <param name="itemHeight">单项高度（逻辑单位）。</param>
        /// <param name="width">内容宽（逻辑单位）。</param>
        /// <param name="height">内容高（逻辑单位）。</param>
        /// <param name="theme">主题令牌。</param>
        public void Update(
            IReadOnlyList<string> items,
            int selectedIndex,
            float itemHeight,
            float width,
            float height,
            UiTheme theme)
        {
            _items = items ?? Array.Empty<string>();
            _selectedIndex = selectedIndex;
            _itemHeight = itemHeight > 0f ? itemHeight : 20f;
            _contentWidth = width;
            _contentHeight = height;
            _theme = theme;
            RequestFrame();
        }

        /// <summary>弹层表面尺寸 = 内容尺寸（DIP 与逻辑单位同口径）。</summary>
        /// <param name="availableSize">父给的约束。</param>
        /// <returns>期望尺寸。</returns>
        protected override Size MeasureOverride(Size availableSize)
        {
            return new Size(_contentWidth, _contentHeight);
        }

        /// <summary>在 UI 线程录这一帧。</summary>
        /// <param name="canvas">录制画布（逻辑单位）。</param>
        /// <param name="nativeScaling">系统缩放倍率（本表面不用它换算，只用来核对尺寸）。</param>
        /// <param name="deviceWidth">设备像素宽。</param>
        /// <param name="deviceHeight">设备像素高。</param>
        protected override void RecordFrame(SKCanvas canvas, double nativeScaling, int deviceWidth, int deviceHeight)
        {
            canvas.Clear(_theme.PopupBgColor);
            if (_items.Count == 0) return;

            // 行高取内核给的那一份，不用"总高 ÷ 项数"反推：窗口化弹层只有 12 行可见，
            // 但 Items 可能是几百个族名，反推会把每行压成细线。
            float rowHeight = _itemHeight > 0f ? _itemHeight : _contentHeight / _items.Count;
            float fontSize = _theme.ValueFontSize;

            _fill.Style = SKPaintStyle.Fill;
            _text.Style = SKPaintStyle.Fill;

            for (int i = 0; i < _items.Count; i++)
            {
                float top = i * rowHeight;
                SKRect row = new SKRect(0f, top, _contentWidth, top + rowHeight);

                if (i == _selectedIndex || i == _hover)
                {
                    // Modern 下选中行主题蓝实心（HandyControl 风格），悬停仍用淡 SelectionColor；
                    // Light 下两者都保持原 SelectionColor，零回归。
                    bool selected = i == _selectedIndex;
                    _fill.Color = _theme.ModernChrome && selected ? _theme.AccentColor : _theme.SelectionColor;
                    canvas.DrawRect(row, _fill);
                }

                _text.Color = i == _selectedIndex
                    ? (_theme.ModernChrome ? SKColors.White : _theme.AccentColor)
                    : _theme.ValueColor;
                _engine.Draw(canvas, _items[i], 6f, top + (rowHeight + fontSize * 0.7f) * 0.5f,
                    fontSize, SKTextAlign.Left, _text);
            }

            // 描边内收半格，避免最后一像素被裁剪掉（弹层尺寸是按行高算满的）。
            _grid.Color = _theme.GridLineColor;
            canvas.DrawRect(new SKRect(0.5f, 0.5f, _contentWidth - 1f, _contentHeight - 1f), _grid);
        }

        /// <inheritdoc />
        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            int index = HitRow(e.GetCurrentPoint(this).Position);
            if (index < 0) return;
            ItemChosen?.Invoke(this, index);
            e.Handled = true;
        }

        /// <inheritdoc />
        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            int index = HitRow(e.GetCurrentPoint(this).Position);
            if (index == _hover) return;
            _hover = index;
            RequestFrame();
        }

        /// <inheritdoc />
        protected override void OnPointerExited(PointerEventArgs e)
        {
            base.OnPointerExited(e);
            if (_hover < 0) return;
            _hover = -1;
            RequestFrame();
        }

        /// <summary>释放本表面持有的原生资源。</summary>
        public override void DisposeResources()
        {
            if (_disposed) return;
            _disposed = true;
            _fill.Dispose();
            _text.Dispose();
            _grid.Dispose();
            base.DisposeResources();
        }

        /// <summary>点落在第几行上（-1 表示没有）。</summary>
        /// <param name="point">控件本地 DIP 坐标（DIP 与逻辑单位同口径）。</param>
        /// <returns>行下标。</returns>
        private int HitRow(Point point)
        {
            if (_items.Count == 0) return -1;
            float rowHeight = _itemHeight > 0f ? _itemHeight : _contentHeight / _items.Count;
            if (rowHeight <= 0f) return -1;

            int index = (int)(point.Y / rowHeight);
            if (index < 0 || index >= _items.Count) return -1;
            if (point.X < 0f || point.X > _contentWidth) return -1;
            return index;
        }
    }
}
