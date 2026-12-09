// 颜色计算：主题层自己用得上的那几件事。
//
// 相对亮度不是审美判断，是 WCAG 定义的一个可计算的量。
// 有了它，"深色主题应该比浅色主题暗"就不再靠眼睛看，
// 而是可以在测试里现场算出来断言——主题切换写错一个字段时眼睛是看不出来的。

using System;
using SkiaSharp;

namespace OODD.Ui.Theme
{
    /// <summary>颜色相关的计算。</summary>
    public static class UiColorMath
    {
        /// <summary>
        /// 相对亮度（WCAG 口径）。0 是纯黑，1 是纯白。
        /// </summary>
        /// <param name="color">颜色。</param>
        public static double RelativeLuminance(SKColor color)
        {
            double r = Linearize(color.Red / 255.0);
            double g = Linearize(color.Green / 255.0);
            double b = Linearize(color.Blue / 255.0);
            return 0.2126 * r + 0.7152 * g + 0.0722 * b;
        }

        private static double Linearize(double channel)
        {
            // 分界点 0.03928 是 WCAG 给定的；低于它用线性除法，高于它用幂函数。
            if (channel <= 0.03928) return channel / 12.92;
            double v = (channel + 0.055) / 1.055;
            return Math.Pow(v, 2.4);
        }

        /// <summary>
        /// 两个颜色的欧氏距离（按 RGBA 分量）。
        /// </summary>
        /// <param name="a">颜色 a。</param>
        /// <param name="b">颜色 b。</param>
        public static int Distance(SKColor a, SKColor b)
        {
            int dr = a.Red - b.Red;
            int dg = a.Green - b.Green;
            int db = a.Blue - b.Blue;
            int da = a.Alpha - b.Alpha;
            return dr * dr + dg * dg + db * db + da * da;
        }
    }
}
