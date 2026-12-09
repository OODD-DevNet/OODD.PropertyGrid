// 文本块的验收：测量宽度与绘制宽度一致、换行策略。
//
// 源文件写明的三条口径：
//   1. 换行按词断行；单词本身比一行还长时按字符硬断（不硬断就是内容溢出）；
//   2. 测量量出来的是逻辑尺寸；
//   3. 换行结果被缓存：内容、字号、最大宽度任一变化才重算。
//
// 期望值一律现场量取：宽度都用同一个 TextEngine 量，不写死 advance 数值。

using System;
using System.Collections.Generic;
using SkiaSharp;
using Xunit;
using OODD.Ui;
using OODD.Ui.Text;

namespace OODD.Ui.Tests.Text
{
    /// <summary>文本块测试。</summary>
    public sealed class TextBlockTests
    {
        private static TextEngine NewEngine()
        {
            return new TextEngine();
        }

        /// <summary>
        /// 测量宽度与绘制宽度一致：量出来的宽就是画出来的宽。
        /// 期望值现场量取：同一个引擎量同一串。
        /// </summary>
        [Fact]
        public void MeasuredWidth_EqualsDrawnWidth()
        {
            using (TextEngine engine = NewEngine())
            {
                TextBlock block = new TextBlock(engine) { Text = "Measure me" };
                float fontSize = block.FontSize;

                SKSize size = block.Measure(0f);
                float measured = engine.Measure("Measure me", fontSize);
                Assert.Equal(measured, size.Width, 3);

                using (SKSurface surface = NewSurface(200, 60))
                {
                    SKCanvas canvas = surface.Canvas;
                    canvas.Clear(SKColors.White);
                    using (SKPaint paint = new SKPaint { Color = SKColors.Black, IsAntialias = true })
                    {
                        float pen = block.Draw(canvas, 10f, 30f, paint);
                        // 画笔最终停在测量宽度上（现场量取，容差留给整形取整）
                        Assert.Equal(10f + measured, pen, 3);
                    }
                }
            }
        }

        /// <summary>
        /// 换行按词断行。期望值现场量取：断行点是"再塞一个词就放不下"的地方。
        /// </summary>
        [Fact]
        public void WrapsOnWordBoundaries()
        {
            using (TextEngine engine = NewEngine())
            {
                TextBlock block = new TextBlock(engine) { Text = "alpha beta gamma" };
                float fontSize = block.FontSize;

                // 放得下 "alpha beta"，放不下 "alpha beta gamma"
                block.MaxWidth = engine.Measure("alpha beta", fontSize);

                IReadOnlyList<string> lines = block.Lines;
                Assert.Equal(2, lines.Count);
                Assert.Equal("alpha beta", lines[0]);
                Assert.Equal("gamma", lines[1]);

                // 每行都不超宽（现场量取）
                for (int i = 0; i < lines.Count; i++)
                {
                    Assert.True(engine.Measure(lines[i], fontSize) <= block.MaxWidth + 0.01f,
                        "第 " + i + " 行超宽了：" + lines[i]);
                }
            }
        }

        /// <summary>
        /// 单词本身比一行还长时按字符硬断：不硬断就是内容溢出。
        /// 硬断之后内容一个字都不能少。
        /// </summary>
        [Fact]
        public void WordLongerThanTheLine_IsHardBroken_AndNothingIsLost()
        {
            using (TextEngine engine = NewEngine())
            {
                const string Word = "supercalifragilistic";
                TextBlock block = new TextBlock(engine) { Text = Word };
                float fontSize = block.FontSize;

                // 一行只放得下三个字母
                block.MaxWidth = engine.Measure("sup", fontSize);

                IReadOnlyList<string> lines = block.Lines;
                Assert.True(lines.Count > 1, "这么窄的一行不可能只断成一行");

                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                for (int i = 0; i < lines.Count; i++) sb.Append(lines[i]);
                Assert.Equal(Word, sb.ToString());

                // 除了"至少塞一个字符"的兜底，每行都不超宽
                for (int i = 0; i < lines.Count; i++)
                {
                    float width = engine.Measure(lines[i], fontSize);
                    Assert.True(width <= block.MaxWidth + 0.01f,
                        "第 " + i + " 行超宽了：" + lines[i]);
                }
            }
        }

        /// <summary>
        /// 高度是行数乘行距。行距也可以显式指定。
        /// </summary>
        [Fact]
        public void Height_IsLineCountTimesLineHeight()
        {
            using (TextEngine engine = NewEngine())
            {
                TextBlock block = new TextBlock(engine) { Text = "alpha beta gamma" };
                block.MaxWidth = engine.Measure("alpha beta", block.FontSize);
                Assert.Equal(2, block.Lines.Count);

                float auto = block.LineHeightPixels;
                Assert.True(auto > 0f);
                Assert.Equal(2f * auto, block.Measure(0f).Height, 3);

                block.LineHeight = 20f;
                Assert.Equal(20f, block.LineHeightPixels, 3);
                Assert.Equal(40f, block.Measure(0f).Height, 3);
            }
        }

        /// <summary>
        /// 显式换行符另起一行；空段落也算一行。
        /// </summary>
        [Fact]
        public void ExplicitNewline_StartsANewLine()
        {
            using (TextEngine engine = NewEngine())
            {
                TextBlock block = new TextBlock(engine) { Text = "first\nsecond" };
                IReadOnlyList<string> lines = block.Lines;

                Assert.Equal(2, lines.Count);
                Assert.Equal("first", lines[0]);
                Assert.Equal("second", lines[1]);
            }
        }

        /// <summary>
        /// 最大宽度为 0 表示不换行：整段一行。
        /// </summary>
        [Fact]
        public void ZeroMaxWidth_MeansNoWrapping()
        {
            using (TextEngine engine = NewEngine())
            {
                TextBlock block = new TextBlock(engine) { Text = "alpha beta gamma" };
                Assert.Equal(0f, block.MaxWidth, 3);

                IReadOnlyList<string> lines = block.Lines;
                Assert.Single(lines);
                Assert.Equal("alpha beta gamma", lines[0]);
            }
        }

        /// <summary>
        /// 换行结果被缓存，但内容、字号、最大宽度任一变化就重算。
        /// </summary>
        [Fact]
        public void ChangingContent_FontSizeOrMaxWidth_RecomputesTheWrap()
        {
            using (TextEngine engine = NewEngine())
            {
                TextBlock block = new TextBlock(engine) { Text = "alpha beta gamma" };
                block.MaxWidth = engine.Measure("alpha beta", block.FontSize);
                Assert.Equal(2, block.Lines.Count);

                block.Text = "alpha beta";
                Assert.Single(block.Lines);

                block.Text = "alpha beta gamma";
                Assert.Equal(2, block.Lines.Count);

                block.MaxWidth = engine.Measure("alpha beta gamma", block.FontSize);
                Assert.Single(block.Lines);

                block.FontSize = 28f;
                Assert.True(block.Lines.Count >= 2, "字号变大后换行结果必须重算");
            }
        }

        /// <summary>
        /// 多行绘制时返回的是最后一行的右边缘。
        /// 期望值现场量取：最后一行的宽度用同一个引擎量。
        /// </summary>
        [Fact]
        public void Draw_ReturnsTheRightEdgeOfTheLastLine()
        {
            using (TextEngine engine = NewEngine())
            {
                TextBlock block = new TextBlock(engine) { Text = "alpha beta gamma" };
                block.MaxWidth = engine.Measure("alpha beta", block.FontSize);

                using (SKSurface surface = NewSurface(200, 80))
                {
                    SKCanvas canvas = surface.Canvas;
                    canvas.Clear(SKColors.White);
                    using (SKPaint paint = new SKPaint { Color = SKColors.Black, IsAntialias = true })
                    {
                        float pen = block.Draw(canvas, 10f, 20f, paint);
                        string last = block.Lines[block.Lines.Count - 1];
                        Assert.Equal(10f + engine.Measure(last, block.FontSize), pen, 3);
                    }
                }
            }
        }

        /// <summary>
        /// 像素取证：文本确实画出来了。
        /// 正对照与负对照在同一块表面上取样——
        /// 文字所在的那条带上有墨，下面的空白带上一像素都没有。
        /// </summary>
        [Fact]
        public void Drawing_PutsInkWhereTheTextIs_AndNowhereElse()
        {
            using (TextEngine engine = NewEngine())
            {
                TextBlock block = new TextBlock(engine) { Text = "Hello" };
                float fontSize = block.FontSize;
                float width = engine.Measure("Hello", fontSize);

                using (SKSurface surface = NewSurface(200, 80))
                {
                    SKCanvas canvas = surface.Canvas;
                    canvas.Clear(SKColors.White);
                    using (SKPaint paint = new SKPaint { Color = SKColors.Black, IsAntialias = true })
                    {
                        block.Draw(canvas, 10f, 30f, paint);
                    }
                    surface.Flush();

                    SKPixmap? pixmap = surface.PeekPixels();
                    Assert.NotNull(pixmap);

                    // 正对照：文字那一带上有墨
                    int ink = CountNonWhite(pixmap!, new SKRectI(8, 16, (int)(10f + width) + 4, 34));
                    Assert.True(ink > 0, "文字区域一像素墨都没有，实际 " + ink);

                    // 负对照：同一块表面上本来就该空着的下方带，一像素墨都没有
                    int empty = CountNonWhite(pixmap!, new SKRectI(8, 45, 190, 60));
                    Assert.Equal(0, empty);
                }
            }
        }

        private static SKSurface NewSurface(int width, int height)
        {
            return SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul))
                   ?? throw new InvalidOperationException("SKSurface.Create 失败");
        }

        private static int CountNonWhite(SKPixmap pixmap, SKRectI rect)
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
                    if (c.Red <= 247 || c.Green <= 247 || c.Blue <= 247) count++;
                }
            }
            return count;
        }
    }
}
