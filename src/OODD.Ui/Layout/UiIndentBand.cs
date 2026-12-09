// 缩进带：按层级把内容往右推。
//
// 属性树里"这个属性属于某个分组/某个子对象"这件事，全靠缩进表达。
// 缩进宽度取主题令牌而不是各处写死：改一个令牌，全树的缩进一起变，
// 不会出现标签缩进 16 而值列缩进 14 的错位。
//
// 它是一个占位控件：宽度就是 深度×缩进宽，内容排在它右边。

using System;
using SkiaSharp;
using OODD.Ui.Core;
using OODD.Ui.Theme;

namespace OODD.Ui.Layout
{
    /// <summary>缩进带：按深度占位。</summary>
    public sealed class UiIndentBand : UiPaintableWidget
    {
        private int _depth;
        private float _indentWidth = UiMetrics.IndentWidth;

        /// <summary>构造缩进带。用主题令牌的默认缩进宽。</summary>
        public UiIndentBand()
        {
        }

        /// <summary>构造缩进带。缩进宽取给定的 DPI 度量。</summary>
        /// <param name="metrics">按 DPI 缩放后的度量。</param>
        public UiIndentBand(UiScaledMetrics metrics)
        {
            _indentWidth = metrics.IndentWidth;
        }

        /// <summary>层级深度。0 表示不缩进。</summary>
        public int Depth
        {
            get { return _depth; }
            set { _depth = value < 0 ? 0 : value; }
        }

        /// <summary>每级缩进的宽度（逻辑单位）。默认取主题令牌。</summary>
        public float IndentWidth
        {
            get { return _indentWidth; }
            set { _indentWidth = value < 0f ? 0f : value; }
        }

        /// <summary>总缩进宽度。</summary>
        public float TotalIndent
        {
            get { return _depth * _indentWidth; }
        }

        /// <summary>是否画一条缩进参考线。</summary>
        public bool DrawsGuide { get; set; }

        public override SKSize Measure(SKSize available)
        {
            return new SKSize(TotalIndent, 0f);
        }

        public override void Arrange(SKRect finalRect)
        {
            // 缩进带贴在左边缘，宽度就是它占掉的横向空间。
            Bounds = new SKRect(finalRect.Left, finalRect.Top, finalRect.Left + TotalIndent, finalRect.Bottom);
        }

        public override void Paint(SKCanvas canvas, UiTheme theme)
        {
            if (!IsVisible || !DrawsGuide) return;
            StrokePaint.Color = theme.GridLineColor;
            StrokePaint.StrokeWidth = 1f;
            float x = Bounds.Right - 0.5f;
            canvas.DrawLine(x, Bounds.Top, x, Bounds.Bottom, StrokePaint);
        }
    }
}
