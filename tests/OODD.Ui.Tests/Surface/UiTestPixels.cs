// 像素取证小工具：断言只允许看"目标位置的墨色统计"。
//
// 两条纪律：
//   1. 非白阈值不得高于 247。用 247 是因为抗锯齿的边缘像素会差一两个通道，
//      阈值再高就会把浅色背景误判成墨。
//   2. 不许靠"旧位置应该留白"判断没画东西——密集元素会重叠，
//      那个位置本来就该有东西。要判"没画"，就在同一块表面上找一个
//      本来就该空着的区域，用同一套阈值去数。

using System;
using SkiaSharp;

namespace OODD.Ui.Tests
{
    /// <summary>像素取证工具。</summary>
    public static class UiTestPixels
    {
        /// <summary>非白阈值上限。抗锯齿边缘会差一两个通道，247 足够严。</summary>
        public const int NonWhiteThreshold = 247;

        /// <summary>
        /// 统计一块区域里"非白"像素的个数。
        /// </summary>
        /// <param name="pixmap">像素视图。</param>
        /// <param name="rect">区域。</param>
        /// <param name="threshold">阈值，不得高于 <see cref="NonWhiteThreshold"/>。</param>
        public static int CountNonWhite(SKPixmap pixmap, SKRectI rect, int threshold)
        {
            if (threshold > NonWhiteThreshold)
                throw new ArgumentOutOfRangeException(nameof(threshold), "非白阈值不得高于 " + NonWhiteThreshold);
            int count = 0;
            int left = Math.Max(0, rect.Left);
            int top = Math.Max(0, rect.Top);
            int right = Math.Min(pixmap.Width, rect.Right);
            int bottom = Math.Min(pixmap.Height, rect.Bottom);
            for (int y = top; y < bottom; y++)
            {
                for (int x = left; x < right; x++)
                {
                    SKColor c = pixmap.GetPixelColor(x, y);
                    if (c.Red <= threshold || c.Green <= threshold || c.Blue <= threshold) count++;
                }
            }
            return count;
        }

        /// <summary>
        /// 统计一块区域里"与底色不同"的像素个数。
        /// </summary>
        /// <param name="pixmap">像素视图。</param>
        /// <param name="rect">区域。</param>
        /// <param name="background">底色。</param>
        /// <param name="tolerance">允许的通道差。</param>
        public static int CountDifferent(SKPixmap pixmap, SKRectI rect, SKColor background, int tolerance)
        {
            int count = 0;
            int left = Math.Max(0, rect.Left);
            int top = Math.Max(0, rect.Top);
            int right = Math.Min(pixmap.Width, rect.Right);
            int bottom = Math.Min(pixmap.Height, rect.Bottom);
            for (int y = top; y < bottom; y++)
            {
                for (int x = left; x < right; x++)
                {
                    SKColor c = pixmap.GetPixelColor(x, y);
                    if (Math.Abs(c.Red - background.Red) > tolerance
                        || Math.Abs(c.Green - background.Green) > tolerance
                        || Math.Abs(c.Blue - background.Blue) > tolerance
                        || Math.Abs(c.Alpha - background.Alpha) > tolerance)
                    {
                        count++;
                    }
                }
            }
            return count;
        }

        /// <summary>
        /// 找出所有"有墨"的行段。返回每段的首行与末行（含）。
        /// </summary>
        /// <param name="pixmap">像素视图。</param>
        /// <param name="background">底色。</param>
        /// <param name="tolerance">允许的通道差。</param>
        public static System.Collections.Generic.List<int[]> InkRowBands(SKPixmap pixmap, SKColor background, int tolerance)
        {
            System.Collections.Generic.List<int[]> bands = new System.Collections.Generic.List<int[]>();
            int bandStart = -1;
            for (int y = 0; y < pixmap.Height; y++)
            {
                bool ink = false;
                for (int x = 0; x < pixmap.Width; x++)
                {
                    SKColor c = pixmap.GetPixelColor(x, y);
                    if (Math.Abs(c.Red - background.Red) > tolerance
                        || Math.Abs(c.Green - background.Green) > tolerance
                        || Math.Abs(c.Blue - background.Blue) > tolerance)
                    {
                        ink = true;
                        break;
                    }
                }
                if (ink && bandStart < 0) bandStart = y;
                else if (!ink && bandStart >= 0)
                {
                    bands.Add(new int[] { bandStart, y - 1 });
                    bandStart = -1;
                }
            }
            if (bandStart >= 0) bands.Add(new int[] { bandStart, pixmap.Height - 1 });
            return bands;
        }

        /// <summary>
        /// 求一块行段里墨迹的横向范围。
        /// </summary>
        /// <param name="pixmap">像素视图。</param>
        /// <param name="top">行段首行。</param>
        /// <param name="bottom">行段末行。</param>
        /// <param name="background">底色。</param>
        /// <param name="tolerance">允许的通道差。</param>
        public static int[] InkColumnRange(SKPixmap pixmap, int top, int bottom, SKColor background, int tolerance)
        {
            int left = -1;
            int right = -1;
            for (int y = Math.Max(0, top); y <= Math.Min(pixmap.Height - 1, bottom); y++)
            {
                for (int x = 0; x < pixmap.Width; x++)
                {
                    SKColor c = pixmap.GetPixelColor(x, y);
                    bool ink = Math.Abs(c.Red - background.Red) > tolerance
                               || Math.Abs(c.Green - background.Green) > tolerance
                               || Math.Abs(c.Blue - background.Blue) > tolerance;
                    if (!ink) continue;
                    if (left < 0 || x < left) left = x;
                    if (x > right) right = x;
                }
            }
            return new int[] { left, right };
        }
    }
}
