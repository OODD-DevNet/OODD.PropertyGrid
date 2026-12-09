// 度量令牌：与 DPI 无关的逻辑像素。
//
// 内核里凡是"尺寸"都出自这里，而且一律是 96dpi 基准的逻辑像素。
// 宿主把画布缩放到设备像素之后，内核画的每一个坐标都还在逻辑空间里，
// 所以同一份布局代码在 100% 与 200% 下产生的相对关系完全一样。
//
// 需要落到设备像素的只有三处（脏矩形、IME 候选窗、弹层定位），
// 那三处乘一次 ScaleFactor 就够，UiScaledMetrics 就是干这件事的。

using System;
using SkiaSharp;

namespace OODD.Ui.Theme
{
    /// <summary>
    /// 度量令牌。全部是 96dpi 基准的逻辑像素，与明暗主题无关。
    /// </summary>
    public static class UiMetrics
    {
        /// <summary>每级缩进的宽度。</summary>
        public const float IndentWidth = 16f;

        /// <summary>行间距。</summary>
        public const float RowGap = 2f;

        /// <summary>列分隔条的绘制厚度。</summary>
        public const float SplitterThickness = 5f;

        /// <summary>列分隔条命中区在厚度两侧各外扩的量。</summary>
        public const float SplitterHitSlop = 3f;

        /// <summary>键盘左右方向键调整列宽的步长。</summary>
        public const float SplitterKeyboardStep = 8f;

        /// <summary>列宽的下限。</summary>
        public const float MinimumColumnWidth = 48f;

        /// <summary>标签列的默认宽度。</summary>
        public const float DefaultLabelColumnWidth = 150f;

        /// <summary>标签列与值列之间的间隔。</summary>
        public const float ColumnGap = 8f;

        /// <summary>文本块的行距系数（相对于字号）。</summary>
        public const float LineHeightFactor = 1.25f;
    }

    /// <summary>
    /// 按 DPI 缩放后的度量。缩放在这里做一次，之后各处拿到的都是设备像素值。
    /// </summary>
    public readonly struct UiScaledMetrics
    {
        /// <summary>缩放系数。1 表示 96dpi。</summary>
        public float ScaleFactor { get; }

        /// <summary>每级缩进的宽度（设备像素）。</summary>
        public float IndentWidth { get; }

        /// <summary>行间距（设备像素）。</summary>
        public float RowGap { get; }

        /// <summary>列分隔条的绘制厚度（设备像素）。</summary>
        public float SplitterThickness { get; }

        /// <summary>列分隔条命中区外扩量（设备像素）。</summary>
        public float SplitterHitSlop { get; }

        /// <summary>列宽下限（设备像素）。</summary>
        public float MinimumColumnWidth { get; }

        /// <summary>缩放系数合法时的度量。</summary>
        /// <param name="scaleFactor">缩放系数。小于等于 0 时按 1 处理。</param>
        public UiScaledMetrics(float scaleFactor)
        {
            float s = scaleFactor > 0f ? scaleFactor : 1f;
            ScaleFactor = s;
            IndentWidth = UiMetrics.IndentWidth * s;
            RowGap = UiMetrics.RowGap * s;
            SplitterThickness = UiMetrics.SplitterThickness * s;
            SplitterHitSlop = UiMetrics.SplitterHitSlop * s;
            MinimumColumnWidth = UiMetrics.MinimumColumnWidth * s;
        }

        /// <summary>把逻辑长度换算成设备像素。只乘一次。</summary>
        /// <param name="logical">逻辑长度。</param>
        public float ToDevice(float logical)
        {
            return logical * ScaleFactor;
        }

        /// <summary>把逻辑矩形换算成设备像素矩形。只乘一次。</summary>
        /// <param name="logical">逻辑矩形。</param>
        public SKRect ToDevice(SKRect logical)
        {
            return new SKRect(
                logical.Left * ScaleFactor,
                logical.Top * ScaleFactor,
                logical.Right * ScaleFactor,
                logical.Bottom * ScaleFactor);
        }

        /// <summary>把逻辑矩形换算成设备像素矩形（整数）。只乘一次。</summary>
        /// <param name="logical">逻辑矩形。</param>
        public SKRectI ToDevice(SKRectI logical)
        {
            return new SKRectI(
                (int)Math.Round(logical.Left * ScaleFactor),
                (int)Math.Round(logical.Top * ScaleFactor),
                (int)Math.Round(logical.Right * ScaleFactor),
                (int)Math.Round(logical.Bottom * ScaleFactor));
        }
    }
}
