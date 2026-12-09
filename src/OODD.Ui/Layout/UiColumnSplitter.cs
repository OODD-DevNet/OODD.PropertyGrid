// 列分隔条：可拖动、可键盘调整的分隔线。
//
// 它是"两列宽度可调"这件事的交互面。列宽的数字住在网格上，
// 分隔条只负责把它改掉——所以拖动与键盘两条路最后落到同一个出口，
// 不会出现"拖出来的宽度"和"键盘调出来的宽度"两套数。
//
// 拖动按增量口径：列宽 = 抓取时的列宽 + (指针当前位置 − 抓取位置)。
// 增量口径在指针越过边界时不会被夹断，手感上是"拖不动了"；
// 而且抓偏了两像素，拖完也还是偏两像素，分隔条不会突然跳到指针底下。
//
// 键盘调整走的是同一个出口（ApplyWidth），所以拖出来的宽度与键盘调出来的宽度
// 不可能出现两套数字——两条路最后都落到 WidthChanged 事件上。

using System;
using SkiaSharp;
using OODD.Ui.Core;
using OODD.Ui.Theme;

namespace OODD.Ui.Layout
{
    /// <summary>列分隔条：拖动或键盘调整标签列宽。</summary>
    public sealed class UiColumnSplitter : UiPaintableWidget
    {
        private float _columnWidth = UiMetrics.DefaultLabelColumnWidth;
        private float _dragAnchorX;
        private float _dragStartWidth;
        private bool _dragging;

        /// <summary>绘制厚度（逻辑单位）。</summary>
        public float Thickness { get; set; } = UiMetrics.SplitterThickness;

        /// <summary>命中区在厚度两侧各外扩的量。分隔条太细不好抓。</summary>
        public float HitSlop { get; set; } = UiMetrics.SplitterHitSlop;

        /// <summary>当前标签列宽。</summary>
        public float ColumnWidth
        {
            get { return _columnWidth; }
            set { _columnWidth = Math.Max(MinimumColumnWidth, value); }
        }

        /// <summary>列宽下限。</summary>
        public float MinimumColumnWidth { get; set; } = UiMetrics.MinimumColumnWidth;

        /// <summary>是否正在拖动。</summary>
        public bool IsDragging
        {
            get { return _dragging; }
        }

        /// <summary>指针是否悬停在分隔条上。宿主在指针移动时更新；悬停时画粗一点、用强调色提示可拖。</summary>
        public bool IsHovered { get; set; }

        /// <summary>列宽变化时触发。参数是新的列宽。</summary>
        public event Action<float>? WidthChanged;

        /// <summary>拖动结束时触发。</summary>
        public event Action? DragEnded;

        /// <summary>
        /// 命中测试。命中区比可见厚度宽，外扩 <see cref="HitSlop"/>。
        /// </summary>
        /// <param name="point">逻辑坐标下的点。</param>
        public override bool HitTest(SKPoint point)
        {
            if (!IsVisible || !IsEnabled) return false;
            if (!UiRects.HasArea(Bounds)) return false;
            SKRect hit = new SKRect(
                Bounds.Left - HitSlop,
                Bounds.Top,
                Bounds.Right + HitSlop,
                Bounds.Bottom);
            return hit.Contains(point);
        }

        /// <summary>
        /// 开始拖动。记下抓取点，拖动过程按增量走：
        /// 抓偏了两像素，拖完也还是偏两像素，分隔条不会突然跳到指针底下。
        /// </summary>
        /// <param name="pointerX">指针的逻辑 x。</param>
        /// <returns>是否开始拖动。</returns>
        public bool BeginDrag(float pointerX)
        {
            if (!IsEnabled || !IsVisible) return false;
            _dragging = true;
            _dragAnchorX = pointerX;
            _dragStartWidth = _columnWidth;
            return true;
        }

        /// <summary>
        /// 拖动中。列宽按指针相对抓取点的位移增减。
        /// </summary>
        /// <param name="pointerX">指针的逻辑 x。</param>
        /// <returns>列宽是否真的变了。</returns>
        public bool DragTo(float pointerX)
        {
            if (!_dragging) return false;
            return ApplyWidth(_dragStartWidth + (pointerX - _dragAnchorX));
        }

        /// <summary>结束拖动。</summary>
        public void EndDrag()
        {
            if (!_dragging) return;
            _dragging = false;
            Action? handler = DragEnded;
            if (handler != null) handler();
        }

        /// <summary>
        /// 用键盘调整列宽。
        /// </summary>
        /// <param name="delta">增减量。</param>
        /// <returns>列宽是否真的变了。</returns>
        public bool Nudge(float delta)
        {
            return ApplyWidth(_columnWidth + delta);
        }

        /// <summary>
        /// 按键调整。左右方向键各走一个键盘步长。
        /// </summary>
        /// <param name="action">按键动作。</param>
        /// <returns>列宽是否真的变了。</returns>
        public bool HandleKey(KeyAction action)
        {
            switch (action)
            {
                case KeyAction.Left:
                    return Nudge(-UiMetrics.SplitterKeyboardStep);
                case KeyAction.Right:
                    return Nudge(UiMetrics.SplitterKeyboardStep);
                default:
                    return false;
            }
        }

        private bool ApplyWidth(float target)
        {
            float clamped = Math.Max(MinimumColumnWidth, target);
            if (Math.Abs(clamped - _columnWidth) < 0.0001f) return false;
            _columnWidth = clamped;
            Action<float>? handler = WidthChanged;
            if (handler != null) handler(clamped);
            return true;
        }

        public override SKSize Measure(SKSize available)
        {
            return new SKSize(Thickness, 0f);
        }

        public override void Arrange(SKRect finalRect)
        {
            // 分隔条自己是薄的，位置由网格给；这里只落一个居中的窄条。
            float half = Thickness * 0.5f;
            float center = (finalRect.Left + finalRect.Right) * 0.5f;
            Bounds = new SKRect(center - half, finalRect.Top, center + half, finalRect.Bottom);
        }

        public override void Paint(SKCanvas canvas, UiTheme theme)
        {
            if (!IsVisible) return;
            float center = (Bounds.Left + Bounds.Right) * 0.5f;

            // 三档视觉分级：常态细灰线 → 悬停半透明强调色加粗 → 拖动中实色强调色加粗。
            // 悬停加粗同时扩大了"这里能抓"的暗示，与命中区的外扩（HitSlop）呼应。
            if (_dragging)
            {
                StrokePaint.Color = theme.AccentColor;
                StrokePaint.StrokeWidth = 2f;
            }
            else if (IsHovered)
            {
                StrokePaint.Color = theme.AccentColor.WithAlpha(140);
                StrokePaint.StrokeWidth = 2f;
            }
            else
            {
                StrokePaint.Color = theme.GridLineColor;
                StrokePaint.StrokeWidth = 1f;
            }

            canvas.DrawLine(center, Bounds.Top, center, Bounds.Bottom, StrokePaint);
        }
    }
}
