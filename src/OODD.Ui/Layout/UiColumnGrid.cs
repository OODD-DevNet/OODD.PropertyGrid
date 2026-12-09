// 两列网格：标签列 + 值列。
//
// 属性表格的主体就是这个形状。列宽可调，所以网格与分隔条之间有一条明确的回路：
//   网格.Layout → 把生效列宽同步给分隔条；
//   分隔条.拖动/按键 → 改自己的列宽 → 事件回灌网格。
// 回路只有一条，所以"拖出来的宽度"与"键盘调出来的宽度"不可能对不上。
//
// 列宽口径：LabelColumnWidth 含列间隔，ValueColumnWidth 是剩余宽度。
// 于是 LabelColumnWidth + ValueColumnWidth 恒等于总宽——
// 这条等式是"拖完之后两列仍然铺满整行"的直接可测形式，
// 而不是一个需要另外核对的性质。

using System;
using System.Collections.Generic;
using SkiaSharp;
using OODD.Ui.Core;
using OODD.Ui.Theme;

namespace OODD.Ui.Layout
{
    /// <summary>网格的一行：标签控件与值控件。</summary>
    public sealed class UiColumnRow
    {
        /// <summary>构造一行。</summary>
        /// <param name="label">标签控件。</param>
        /// <param name="value">值控件。</param>
        public UiColumnRow(UiWidget label, UiWidget value)
        {
            Label = label ?? throw new ArgumentNullException(nameof(label));
            Value = value ?? throw new ArgumentNullException(nameof(value));
        }

        /// <summary>标签控件。</summary>
        public UiWidget Label { get; }

        /// <summary>值控件。</summary>
        public UiWidget Value { get; }

        /// <summary>本行的实际高度。布局时写入。</summary>
        public float Height { get; internal set; }

        /// <summary>本行的实际位置。布局时写入。</summary>
        public SKRect Bounds { get; internal set; }
    }

    /// <summary>两列网格：标签列 + 值列，列宽可调。</summary>
    public sealed class UiColumnGrid : UiPaintableWidget
    {
        private readonly List<UiColumnRow> _rows = new List<UiColumnRow>();
        private float _labelColumnWidth = UiMetrics.DefaultLabelColumnWidth;
        private float _valueColumnWidth;
        private UiColumnSplitter? _splitter;

        /// <summary>网格里的行。</summary>
        public IList<UiColumnRow> Rows
        {
            get { return _rows; }
        }

        /// <summary>
        /// 标签列宽（含列间隔）。取值不小于 <see cref="MinimumLabelWidth"/>。
        /// </summary>
        public float LabelColumnWidth
        {
            get { return _labelColumnWidth; }
            set { _labelColumnWidth = Math.Max(MinimumLabelWidth, value); }
        }

        /// <summary>值列宽。布局后等于 总宽 − 标签列宽。</summary>
        public float ValueColumnWidth
        {
            get { return _valueColumnWidth; }
        }

        /// <summary>标签列与值列之间的间隔。它从标签列宽里扣。</summary>
        public float ColumnGap { get; set; } = UiMetrics.ColumnGap;

        /// <summary>行间距。</summary>
        public float RowGap { get; set; }

        /// <summary>标签列宽下限。</summary>
        public float MinimumLabelWidth { get; set; } = UiMetrics.MinimumColumnWidth;

        /// <summary>值列宽下限。总宽不够时标签列让步，值列不被压没。</summary>
        public float MinimumValueWidth { get; set; } = UiMetrics.MinimumColumnWidth;

        /// <summary>
        /// 列分隔条。挂上来之后网格与它同步列宽：
        /// 网格排版时把生效列宽写给它，它拖动或键盘调整时把新列宽回灌给网格。
        /// </summary>
        public UiColumnSplitter? Splitter
        {
            get { return _splitter; }
            set
            {
                if (_splitter != null) _splitter.WidthChanged -= OnSplitterWidthChanged;
                _splitter = value;
                if (_splitter != null)
                {
                    _splitter.WidthChanged += OnSplitterWidthChanged;
                    _splitter.Parent = this;
                }
            }
        }

        private void OnSplitterWidthChanged(float width)
        {
            LabelColumnWidth = width;
        }

        /// <summary>
        /// 加一行。标签与值都会被挂到本网格下。
        /// </summary>
        /// <param name="label">标签控件。</param>
        /// <param name="value">值控件。</param>
        /// <returns>新建的行。</returns>
        public UiColumnRow AddRow(UiWidget label, UiWidget value)
        {
            UiColumnRow row = new UiColumnRow(label, value);
            label.Parent = this;
            value.Parent = this;
            _rows.Add(row);
            return row;
        }

        public override IEnumerable<UiWidget> Children
        {
            get
            {
                for (int i = 0; i < _rows.Count; i++)
                {
                    yield return _rows[i].Label;
                    yield return _rows[i].Value;
                }
                if (_splitter != null) yield return _splitter;
            }
        }

        public override UiWidget? HitChild(SKPoint point)
        {
            // 后加的画在上面，命中也要后加的优先。
            if (_splitter != null)
            {
                if (_splitter.HitTest(point))
                {
                    UiWidget? deeper = _splitter.HitChild(point);
                    return deeper ?? _splitter;
                }
            }
            for (int i = _rows.Count - 1; i >= 0; i--)
            {
                UiColumnRow row = _rows[i];
                UiWidget? hit = HitIn(row.Value, point) ?? HitIn(row.Label, point);
                if (hit != null) return hit;
            }
            return null;
        }

        private static UiWidget? HitIn(UiWidget widget, SKPoint point)
        {
            if (!widget.HitTest(point)) return null;
            return widget.HitChild(point) ?? widget;
        }

        public override SKSize Measure(SKSize available)
        {
            float labelWidth = _labelColumnWidth;
            float gap = ColumnGap;
            float valueWidth = 0f;
            float height = 0f;
            int visible = 0;

            for (int i = 0; i < _rows.Count; i++)
            {
                UiColumnRow row = _rows[i];
                if (!row.Label.IsVisible && !row.Value.IsVisible) continue;
                visible++;
                float contentLabel = Math.Max(0f, labelWidth - gap);
                SKSize labelSize = row.Label.Measure(new SKSize(contentLabel, available.Height));
                SKSize valueSize = row.Value.Measure(new SKSize(Math.Max(0f, available.Width - labelWidth), available.Height));
                if (valueSize.Width > valueWidth) valueWidth = valueSize.Width;
                float rowHeight = Math.Max(labelSize.Height, valueSize.Height);
                height += rowHeight;
            }
            if (visible > 1) height += RowGap * (visible - 1);

            return new SKSize(labelWidth + Math.Max(valueWidth, 0f), height);
        }

        public override void Arrange(SKRect finalRect)
        {
            Bounds = finalRect;

            float total = finalRect.Width;
            float label = _labelColumnWidth;

            // 总宽不够同时满足两个下限时，标签列让步——值列被压没的话属性值就看不见了。
            float maxLabel = total - MinimumValueWidth;
            if (maxLabel < MinimumLabelWidth)
            {
                maxLabel = total * 0.5f;
            }
            if (label > maxLabel) label = maxLabel;
            if (label < 0f) label = 0f;

            _labelColumnWidth = label;
            _valueColumnWidth = total - label;

            float labelContentRight = finalRect.Left + label - ColumnGap;
            if (labelContentRight < finalRect.Left) labelContentRight = finalRect.Left;
            float valueLeft = finalRect.Left + label;
            float valueWidth = finalRect.Right - valueLeft;
            if (valueWidth < 0f) valueWidth = 0f;

            float y = finalRect.Top;
            bool first = true;
            for (int i = 0; i < _rows.Count; i++)
            {
                UiColumnRow row = _rows[i];
                if (!row.Label.IsVisible && !row.Value.IsVisible) continue;
                if (!first) y += RowGap;
                first = false;

                float labelContentWidth = labelContentRight - finalRect.Left;
                SKSize labelSize = row.Label.Measure(new SKSize(labelContentWidth, finalRect.Height));
                SKSize valueSize = row.Value.Measure(new SKSize(valueWidth, finalRect.Height));

                float rowHeight = Math.Max(labelSize.Height, valueSize.Height);
                row.Height = rowHeight;
                row.Bounds = new SKRect(finalRect.Left, y, finalRect.Right, y + rowHeight);

                row.Label.Arrange(new SKRect(finalRect.Left, y, finalRect.Left + labelContentWidth, y + labelSize.Height));
                row.Value.Arrange(new SKRect(valueLeft, y, valueLeft + valueWidth, y + valueSize.Height));

                y += rowHeight;
            }

            if (_splitter != null)
            {
                // 同步生效列宽：分隔条自己那份不通过事件回灌，避免布局期的回路。
                _splitter.ColumnWidth = label;
                float center = finalRect.Left + label;
                float half = _splitter.Thickness * 0.5f;
                _splitter.Arrange(new SKRect(center - half, finalRect.Top, center + half, finalRect.Bottom));
            }
        }

        public override void Paint(SKCanvas canvas, UiTheme theme)
        {
            for (int i = 0; i < _rows.Count; i++)
            {
                UiColumnRow row = _rows[i];
                if (row.Label.IsVisible) row.Label.Paint(canvas, theme);
                if (row.Value.IsVisible) row.Value.Paint(canvas, theme);
            }
            if (_splitter != null && _splitter.IsVisible) _splitter.Paint(canvas, theme);
        }
    }
}
