// 下拉编辑器。
//
// 两条硬口径：
//   1. 选中即**整值替换**，不是插入。探针第一版按插入写，选中后缓冲区变成
//      "布尔 True选项 Alpha"——旧值留在前面，这种值写进对象图就是脏数据。
//   2. 打开下拉要走 L6 弹层请求，OwnerCellIndex 指向本格。
//      宿主靠这个下标知道"用户选的那一项写回哪一格"，不必从几何反推——
//      不等高的行上反推过一次就认错过格子。
//
// 取消不写：ESC 关闭时缓冲区一个字符都不动。

using System;
using System.Collections.Generic;
using SkiaSharp;
using OODD.Ui.Controls;
using OODD.Ui.Input;
using OODD.Ui.Layer;

namespace OODD.Ui.Editors
{
    /// <summary>下拉编辑器：整值替换的下拉选择。</summary>
    public sealed class DropdownEditor : UiValueEditor, IUiKeyHandler, IUiPointerHandler, IPopupHostingEditor
    {
        private readonly List<string> _items = new List<string>();
        private int _selectedIndex = -1;
        private string _value = string.Empty;
        private IPopupService? _popupService;
        private bool _popupOpen;

        /// <summary>构造编辑器。</summary>
        public DropdownEditor()
        {
        }

        /// <summary>构造编辑器并填入候选项。</summary>
        public DropdownEditor(IEnumerable<string> items)
        {
            SetItems(items);
        }

        /// <summary>候选项。</summary>
        public IReadOnlyList<string> Items
        {
            get { return _items; }
        }

        /// <summary>当前选中下标，-1 表示无选中。</summary>
        public int SelectedIndex
        {
            get { return _selectedIndex; }
            set { _selectedIndex = value; }
        }

        /// <summary>当前值。外部写入视为已提交，不触发写回事件。</summary>
        public string Value
        {
            get { return _value; }
            set
            {
                _value = value ?? string.Empty;
                _selectedIndex = IndexOfValue(_value);
            }
        }

        /// <summary>
        /// 锚点格子下标。随请求发给宿主，宿主据此把选择结果写回同一格；没有锚点时为 -1。
        /// </summary>
        public int OwnerCellIndex { get; set; } = -1;

        /// <summary>单项高度（逻辑单位）。</summary>
        public float ItemHeight { get; set; } = 20f;

        /// <summary>弹层服务。为空时点击不会打开下拉。</summary>
        public IPopupService? PopupService
        {
            get { return _popupService; }
            set { _popupService = value; }
        }

        /// <summary>
        /// 下拉当前是否打开。由弹层管理器的四条关闭路径共同维护（见
        /// <see cref="IPopupDismissAware"/>）——以前它开过一次就永远返回 true，值不可信。
        /// </summary>
        public bool IsPopupOpen
        {
            get { return _popupOpen; }
        }

        /// <summary>值写回宿主。整值替换，已过脏值闸门。</summary>
        public event Action<string>? ValueChanged;

        /// <summary>替换候选项。外部刷新，不触发写回事件。</summary>
        public void SetItems(IEnumerable<string>? items)
        {
            _items.Clear();
            if (items != null)
            {
                foreach (string item in items) _items.Add(item ?? string.Empty);
            }
            _selectedIndex = IndexOfValue(_value);
        }

        /// <inheritdoc />
        public override SKSize Measure(SKSize available)
        {
            float height = ItemHeight;
            if (height < 16f) height = 16f;
            float width = available.Width < 160f ? available.Width : 160f;
            return new SKSize(width, height);
        }

        /// <inheritdoc />
        public override void Arrange(SKRect finalRect)
        {
            Bounds = finalRect;
        }

        /// <inheritdoc />
        public override void Paint(SKCanvas canvas, UiTheme theme)
        {
            SyncTheme(theme);
            SKRect bounds = Bounds;
            TextEngine engine = Engine;
            float fontSize = theme.ValueFontSize;
            float baseline = bounds.Top + (bounds.Height + fontSize * 0.7f) * 0.5f;

            // 外壳先画：静止态也要看得出这是个能展开的组合框（圆角框 + 右端按钮区），
            // 而不是一行纯文本旁边挂了个灰箭头。焦点框也归它管，不再另画直角框。
            PaintExpandableChrome(canvas, bounds, theme, IsFocused, IsPopupOpen);

            Brush.Style = SKPaintStyle.Fill;
            Brush.Color = theme.ValueColor;
            engine.Draw(canvas, _value, bounds.Left + 4f, baseline, fontSize, SKTextAlign.Left, Brush);

            // 下拉箭头：一个朝下的 V 形笔画。画成实心方块的话用户看不出这是"能点开"的 affordance，
            // 只当成一块灰斑；V 形两笔不分配对象，稳态每帧零新增托管分配。
            SKRect arrow = new SKRect(bounds.Right - 16f, bounds.Top + 4f, bounds.Right - 4f, bounds.Bottom - 4f);
            Brush.Color = IsFocused ? theme.AccentColor
                : (theme.ModernChrome ? theme.SectionAccentColor : theme.UnknownColor);
            Brush.Style = SKPaintStyle.Stroke;
            Brush.StrokeWidth = 1.5f;
            float tipX = (arrow.Left + arrow.Right) * 0.5f;
            float tipY = arrow.Bottom - 3f;
            float armY = arrow.Top + 4f;
            canvas.DrawLine(arrow.Left + 2f, armY, tipX, tipY, Brush);
            canvas.DrawLine(tipX, tipY, arrow.Right - 2f, armY, Brush);
            Brush.Style = SKPaintStyle.Fill;
        }

        // ---------- 输入 ----------

        /// <inheritdoc />
        public bool OnKey(KeyInfo key)
        {
            switch (key.Action)
            {
                case KeyAction.Enter:
                case UiEditKey.Action:
                    return OpenPopup();
                default:
                    return false;
            }
        }

        /// <inheritdoc />
        public bool OnPointerDown(PointerPoint point)
        {
            OpenPopup();
            return true;
        }

        /// <inheritdoc />
        public bool OnPointerMove(PointerPoint point)
        {
            return false;
        }

        /// <inheritdoc />
        public bool OnPointerUp(PointerPoint point)
        {
            return false;
        }

        /// <summary>捕获丢失：下拉是弹层，不靠指针捕获维持，丢弃即可。</summary>
        public void OnPointerCaptureLost()
        {
        }

        // ---------- 弹层 ----------

        /// <summary>打开下拉。走 L6 弹层请求，锚点指向本格。</summary>
        public bool OpenPopup()
        {
            IPopupService? service = _popupService;
            if (service == null) return false;
            if (_items.Count == 0) return false;

            SKRect content = ComputeContentBounds();
            SKRect surface = UiSurfaceMapping.ToSurface(content, this);
            DropdownPopupContent popup = new DropdownPopupContent(this, content, surface);
            _popupOpen = service.Show(popup);
            return _popupOpen;
        }

        /// <summary>弹层矩形（树坐标）：挂在本格下方。</summary>
        private SKRect ComputeContentBounds()
        {
            SKRect bounds = Bounds;
            float height = _items.Count * ItemHeight;
            return new SKRect(bounds.Left, bounds.Bottom, bounds.Right, bounds.Bottom + height);
        }

        /// <summary>被选中：整值替换，不是追加。</summary>
        internal bool ApplySelection(int index)
        {
            if (index < 0 || index >= _items.Count) return false;
            _selectedIndex = index;
            string item = _items[index];
            if (string.Equals(item, _value, StringComparison.Ordinal)) return true;
            _value = item;
            Action<string>? handler = ValueChanged;
            if (handler != null) handler(item);
            RaiseValueCommitted();
            return true;
        }

        private int IndexOfValue(string value)
        {
            for (int i = 0; i < _items.Count; i++)
            {
                if (string.Equals(_items[i], value, StringComparison.Ordinal)) return i;
            }
            return -1;
        }

        /// <summary>
        /// 下拉弹层的内容。轻量层由内核画，重量层由宿主按 Items 自己画。
        /// 键盘高亮与已提交选中初始重合：方向键只挪高亮，Enter 才写值，Esc 收层不写——
        /// 高亮行归 PaintContent 画（轻量层）与 ContentChanged 通知（重量层重画）。
        /// </summary>
        private sealed class DropdownPopupContent : IPopupContent, IPopupDismissAware, IPopupMutableContent, IPopupKeyboardContent
        {
            private readonly DropdownEditor _owner;
            private readonly SKRect _contentBounds;
            private readonly SKRect _surfaceBounds;
            private int _highlight;

            internal DropdownPopupContent(DropdownEditor owner, SKRect contentBounds, SKRect surfaceBounds)
            {
                _owner = owner;
                _contentBounds = contentBounds;
                _surfaceBounds = surfaceBounds;
                _highlight = owner._selectedIndex >= 0 ? owner._selectedIndex : 0;
            }

            /// <summary>键盘挪了高亮：重量层宿主靠这条重画（轻量层由输入处理的 Kick 兜住）。</summary>
            public event Action? Changed;

            /// <summary>
            /// 弹层被收掉（点外面 / ESC / 滚轮 / 选完收层，四条路都走这儿）。
            /// 这里唯一要做的事是把 owner 那个"我开着弹层"的标记抹掉——
            /// 不抹它就是让一个公开属性从此永久撒谎。
            /// </summary>
            public void OnPopupDismissed()
            {
                _owner._popupOpen = false;
            }

            public IReadOnlyList<string> Items
            {
                get { return _owner._items; }
            }

            public int SelectedIndex
            {
                get { return _owner._selectedIndex; }
            }

            public int OwnerCellIndex
            {
                get { return _owner.OwnerCellIndex; }
            }

            public object? Payload
            {
                get { return _owner; }
            }

            public float ItemHeight
            {
                get { return _owner.ItemHeight; }
            }

            public SKRect ContentBounds
            {
                get { return _contentBounds; }
            }

            public SKRect SurfaceBounds
            {
                get { return _surfaceBounds; }
            }

            public void PaintContent(SKCanvas canvas, UiTheme theme, UiPaints paints)
            {
                SKRect box = _contentBounds;
                float radius = theme.ModernChrome ? theme.CornerRadius : 4f;

                // 软投影 + 圆角底，与内联文本框的圆角风格统一（原来只有直角矩形加 1px 描边）。
                using (var shadow = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill, Color = theme.ModernChrome ? theme.ElevationShadowColor : new SKColor(0, 0, 0, 36) })
                {
                    canvas.DrawRoundRect(new SKRect(box.Left + 1f, box.Top + 2f, box.Right + 1f, box.Bottom + 2f), radius + 1f, radius + 1f, shadow);
                }

                using (var bg = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill, Color = theme.PopupBgColor })
                using (var border = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1f, Color = theme.ModernChrome ? theme.ToolbarBorderColor : theme.GridLineColor })
                {
                    var rounded = new SKRoundRect(box, radius, radius);
                    canvas.DrawRoundRect(rounded, bg);
                    canvas.DrawRoundRect(rounded, border);

                    // 内容按圆角裁剪：选中行高亮不会顶出圆角。
                    canvas.Save();
                    canvas.ClipRoundRect(rounded, antialias: true);
                    TextEngine engine = _owner.Engine;
                    float fontSize = theme.ValueFontSize;
                    float itemHeight = _owner.ItemHeight;
                    for (int i = 0; i < _owner._items.Count; i++)
                    {
                        SKRect row = new SKRect(box.Left, box.Top + i * itemHeight, box.Right, box.Top + (i + 1) * itemHeight);
                        // 画的是键盘高亮行（初始与已提交行重合）：方向键挪高亮时
                        // 高亮跟着走而已提交值不动，Enter 才落值。
                        // HandyControl 风格：Modern 下高亮行 = 主题蓝实心 + 白字；
                        // Light 下保持 paints.Fill(SelectionColor) + 原文字色，判据零回归。
                        bool highlighted = i == _highlight;
                        if (highlighted)
                        {
                            if (theme.ModernChrome)
                            {
                                using (var hl = new SKPaint { Style = SKPaintStyle.Fill, Color = theme.AccentColor })
                                    canvas.DrawRect(row, hl);
                            }
                            else
                            {
                                canvas.DrawRect(row, paints.Fill);
                            }
                        }
                        SKPaint textPaint = highlighted && theme.ModernChrome
                            ? new SKPaint { Color = SKColors.White, IsAntialias = true }
                            : paints.Value;
                        try
                        {
                            engine.Draw(canvas, _owner._items[i], row.Left + 6f, row.Top + fontSize + 2f,
                                fontSize, SKTextAlign.Left, textPaint);
                        }
                        finally
                        {
                            if (!ReferenceEquals(textPaint, paints.Value)) textPaint.Dispose();
                        }
                    }
                    canvas.Restore();
                }
            }

            public bool SelectItem(int index)
            {
                if (!_owner.ApplySelection(index)) return false;
                _highlight = index;
                return true;
            }

            // ---------- 键盘（IPopupKeyboardContent） ----------

            public int HighlightedIndex
            {
                get { return _highlight; }
            }

            public bool Move(int delta)
            {
                int count = _owner._items.Count;
                if (count == 0) return false;
                int next = _highlight + delta;
                if (next < 0) next = 0;
                if (next > count - 1) next = count - 1;
                if (next != _highlight)
                {
                    _highlight = next;
                    Action? handler = Changed;
                    if (handler != null) handler();
                }
                // 到头没动也算消费：弹层开着时方向键不该漏给焦点导航。
                return true;
            }

            public bool Confirm()
            {
                return _owner.ApplySelection(_highlight);
            }
        }
    }
}
