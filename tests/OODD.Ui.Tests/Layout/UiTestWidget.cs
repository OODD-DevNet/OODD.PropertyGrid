// 布局测试用的最小控件。
//
// 它只做三件事：按给定的宽高量自己、按给的矩形摆自己、把绘制次数记下来。
// 不画任何东西——布局测试要断言的是几何，不是像素。

using System;
using SkiaSharp;
using OODD.Ui.Core;

namespace OODD.Ui.Tests
{
    /// <summary>固定宽高的测试控件。</summary>
    public sealed class UiTestWidget : UiWidget, IUiFocusable
    {
        /// <summary>构造测试控件。</summary>
        /// <param name="width">期望宽（逻辑单位）。</param>
        /// <param name="height">期望高（逻辑单位）。</param>
        public UiTestWidget(float width, float height)
        {
            DesiredWidth = width;
            DesiredHeight = height;
        }

        /// <summary>期望宽。</summary>
        public float DesiredWidth { get; set; }

        /// <summary>期望高。</summary>
        public float DesiredHeight { get; set; }

        /// <summary>被绘制的次数。</summary>
        public int PaintCount { get; private set; }

        /// <summary>获得焦点的次数。</summary>
        public int FocusInCount { get; private set; }

        /// <summary>失去焦点的次数。</summary>
        public int FocusOutCount { get; private set; }

        /// <summary>是否可获焦。</summary>
        public bool CanFocus { get; set; } = true;

        public override SKSize Measure(SKSize available)
        {
            // 量多少就是多少：不因为 available 变窄就缩水，
            // 这样"行高不等"这件事在布局结果里看得见。
            return new SKSize(DesiredWidth, DesiredHeight);
        }

        public override void Arrange(SKRect finalRect)
        {
            Bounds = finalRect;
        }

        public override void Paint(SKCanvas canvas, UiTheme theme)
        {
            PaintCount++;
        }

        public void FocusIn()
        {
            FocusInCount++;
        }

        public void FocusOut()
        {
            FocusOutCount++;
        }
    }
}
