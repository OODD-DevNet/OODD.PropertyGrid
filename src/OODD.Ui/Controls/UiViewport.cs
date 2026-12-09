// 滚动视口：裁切到自身边界，滚轮在边界内才消费。
//
// 两条纪律：
//   1. 滚轮越界不消费——父级或宿主还要拿它做自己的滚动。属性网格嵌在别人的滚动区里时，
//      把滚轮吞掉会让外层滚不动。
//   2. 内容坐标与表面坐标只差一个滚动偏移。命中测试要把点换到内容坐标，
//      弹层要把矩形换到表面坐标，两边都用同一个偏移，别各算各的。

using System;
using SkiaSharp;
using OODD.Ui.Core;
using OODD.Ui.Input;

namespace OODD.Ui.Controls
{
    /// <summary>可滚动视口。</summary>
    public sealed class UiViewport : UiContainer, IUiWheelHandler, ISurfaceSpace
    {
        private float _scrollOffset;

        /// <summary>构造视口。</summary>
        public UiViewport()
        {
        }

        /// <summary>滚动偏移（内容向上滚了多少，逻辑单位）。</summary>
        public float ScrollOffset
        {
            get { return _scrollOffset; }
            set
            {
                if (value < 0f) value = 0f;
                float max = MaxScroll;
                if (value > max) value = max;
                _scrollOffset = value;
            }
        }

        /// <summary>内容总高度。宿主在排完内容后写入。</summary>
        public float ContentHeight { get; set; }

        /// <summary>一行的高度，滚轮步长按它算。</summary>
        public float RowHeight { get; set; } = 24f;

        /// <summary>一格滚轮滚几行。</summary>
        public float WheelLines { get; set; } = 3f;

        /// <summary>最大滚动偏移。</summary>
        public float MaxScroll
        {
            get
            {
                float max = ContentHeight - Bounds.Height;
                return max > 0f ? max : 0f;
            }
        }

        /// <inheritdoc />
        public override SKSize Measure(SKSize available)
        {
            return available;
        }

        /// <inheritdoc />
        public override void Arrange(SKRect finalRect)
        {
            Bounds = finalRect;
            for (int i = 0; i < Items.Count; i++)
            {
                UiWidget child = Items[i];
                if (!child.IsVisible) continue;
                child.Arrange(finalRect);
            }
        }

        /// <inheritdoc />
        public override void Paint(SKCanvas canvas, UiTheme theme)
        {
            canvas.Save();
            canvas.ClipRect(Bounds);
            canvas.Translate(0f, -_scrollOffset);
            base.Paint(canvas, theme);
            canvas.Restore();
        }

        /// <summary>命中测试要把表面坐标换到内容坐标，否则滚动之后点不中原来的位置。</summary>
        public override UiWidget? HitChild(SKPoint point)
        {
            SKPoint content = new SKPoint(point.X, point.Y + _scrollOffset);
            return base.HitChild(content);
        }

        /// <inheritdoc />
        public bool OnWheel(float delta, SKPoint point)
        {
            if (!Bounds.Contains(point)) return false;

            float step = RowHeight * WheelLines;
            float target = _scrollOffset - delta * step / 120f;
            if (target < 0f) target = 0f;
            float max = MaxScroll;
            if (target > max) target = max;
            if (Math.Abs(target - _scrollOffset) < 0.0001f)
            {
                // 已经到头：不消费，交给父级或宿主。
                return false;
            }
            _scrollOffset = target;
            return true;
        }

        /// <inheritdoc />
        public SKRect MapToSurface(SKRect rect)
        {
            return new SKRect(rect.Left, rect.Top - _scrollOffset, rect.Right, rect.Bottom - _scrollOffset);
        }
    }
}
