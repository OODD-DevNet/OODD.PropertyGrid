// 输入法组合区的验收：组合串的绘制与光标位置。
//
// 源文件写死的纪律：
//   · 组合串要画在已提交文本之后，带一条下划线；
//   · 组合期间光标落在**组合串内部**（跟着组合串自己的插入符走），
//     不是落在组合串末尾，更不是留在已提交文本末尾。
//   · 组合串左边缘、组合串右边缘、组合区光标 x 三者由同一套度量算出。
//
// 期望值现场量取：宽度与偏移都用同一个 TextEngine 量，不写死 advance。

using System;
using System.Collections.Generic;
using SkiaSharp;
using Xunit;
using OODD.Ui;
using OODD.Ui.Text;
using OODD.Ui.Tests.LegE;

namespace OODD.Ui.Tests.Text
{
    /// <summary>组合区绘制测试。</summary>
    public sealed class CompositionRendererTests
    {
        private const float FontSize = 14f;

        /// <summary>
        /// 组合串左边缘就是已提交文本的右边缘。
        /// 期望值现场量取：同一个引擎量同一串前缀。
        /// </summary>
        [Fact]
        public void CompositionLeft_SitsRightAfterTheCommittedText()
        {
            using (TextEngine engine = new TextEngine())
            {
                CompositionRenderer renderer = new CompositionRenderer(engine);
                const string Committed = "abc";
                const float OriginX = 20f;

                float left = renderer.CompositionLeft(Committed, OriginX, FontSize);
                float expected = OriginX + engine.OffsetAtIndex(Committed, Committed.Length, FontSize);
                Assert.Equal(expected, left, 3);
            }
        }

        /// <summary>
        /// 组合期间光标落在组合串内部：跟着组合串自己的插入符走。
        /// 关键反证：光标不在"已提交文本末尾"——拼音输入时这是最要命的一处。
        /// </summary>
        [Fact]
        public void CaretX_LandsInsideTheComposition_NotAtTheEndOfCommittedText()
        {
            using (TextEngine engine = new TextEngine())
            {
                CompositionRenderer renderer = new CompositionRenderer(engine);
                const string Committed = "ab";
                const string Composing = "ni";
                const float OriginX = 20f;

                float committedEnd = OriginX + engine.OffsetAtIndex(Committed, Committed.Length, FontSize);

                // 组合串首字符之前：光标落在组合串开头
                float caretAtStart = renderer.CaretX(Committed, Composing, 0, OriginX, FontSize);
                Assert.Equal(committedEnd, caretAtStart, 3);

                // 组合串中间：光标在组合串内部，不在已提交文本末尾
                float caretInside = renderer.CaretX(Committed, Composing, 1, OriginX, FontSize);
                Assert.True(caretInside > committedEnd,
                    "光标没有落在组合串内部：" + caretInside + " <= " + committedEnd);

                // 组合串末尾：光标落在组合串右边缘
                float caretAtEnd = renderer.CaretX(Committed, Composing, Composing.Length, OriginX, FontSize);
                Assert.Equal(committedEnd + engine.OffsetAtIndex(Composing, Composing.Length, FontSize),
                    caretAtEnd, 3);
                Assert.True(caretAtEnd > caretInside);
            }
        }

        /// <summary>
        /// 越界的组合区插入符被夹回合法范围，不越界也不算崩。
        /// </summary>
        [Fact]
        public void CaretIndex_IsClampedToTheComposition()
        {
            using (TextEngine engine = new TextEngine())
            {
                CompositionRenderer renderer = new CompositionRenderer(engine);
                const string Committed = "ab";
                const string Composing = "ni";
                const float OriginX = 20f;

                float negative = renderer.CaretX(Committed, Composing, -5, OriginX, FontSize);
                float zero = renderer.CaretX(Committed, Composing, 0, OriginX, FontSize);
                Assert.Equal(zero, negative, 3);

                float beyond = renderer.CaretX(Committed, Composing, 99, OriginX, FontSize);
                float atEnd = renderer.CaretX(Committed, Composing, Composing.Length, OriginX, FontSize);
                Assert.Equal(atEnd, beyond, 3);
            }
        }

        /// <summary>
        /// 没有组合串时，光标落在已提交文本末尾。
        /// </summary>
        [Fact]
        public void WithoutComposition_CaretSitsAtTheEndOfCommittedText()
        {
            using (TextEngine engine = new TextEngine())
            {
                CompositionRenderer renderer = new CompositionRenderer(engine);
                const string Committed = "abcd";
                const float OriginX = 20f;

                float caret = renderer.CaretX(Committed, string.Empty, 0, OriginX, FontSize);
                Assert.Equal(OriginX + engine.OffsetAtIndex(Committed, Committed.Length, FontSize), caret, 3);
            }
        }

        /// <summary>
        /// 绘制返回组合串的右边缘；组合串为空时是已提交文本的右边缘。
        /// 期望值现场量取：两段宽度都用同一个引擎量。
        /// </summary>
        [Fact]
        public void Draw_ReturnsTheRightEdgeOfTheComposition()
        {
            using (TextEngine engine = new TextEngine())
            {
                CompositionRenderer renderer = new CompositionRenderer(engine);
                const string Committed = "ab";
                const string Composing = "ni";
                const float OriginX = 20f;

                using (SKSurface surface = NewSurface(240, 80))
                {
                    SKCanvas canvas = surface.Canvas;
                    canvas.Clear(SKColors.White);
                    using (SKPaint text = new SKPaint { Color = SKColors.Black, IsAntialias = true })
                    using (SKPaint underline = new SKPaint { Color = SKColors.Blue, Style = SKPaintStyle.Stroke, StrokeWidth = 1f, IsAntialias = false })
                    {
                        float pen = renderer.Draw(canvas, Committed, Composing, OriginX, 30f, FontSize, text, underline);
                        float expected = OriginX
                                        + engine.OffsetAtIndex(Committed, Committed.Length, FontSize)
                                        + engine.OffsetAtIndex(Composing, Composing.Length, FontSize);
                        Assert.Equal(expected, pen, 3);

                        // 没有组合串时返回已提交文本的右边缘
                        float plain = renderer.Draw(canvas, Committed, string.Empty, OriginX, 30f, FontSize, text, underline);
                        Assert.Equal(OriginX + engine.OffsetAtIndex(Committed, Committed.Length, FontSize), plain, 3);
                    }
                }
            }
        }

        /// <summary>
        /// 像素取证：组合串下面有一条下划线，且只画在组合串那一段。
        /// 正对照与负对照取自同一块表面：下划线所在的那条带有墨，它下面本来就空着的带一像素墨都没有。
        /// </summary>
        [Fact]
        public void Composition_IsUnderlined_AndTheUnderlineSitsAtTheDroppedBaseline()
        {
            using (TextEngine engine = new TextEngine())
            {
                CompositionRenderer renderer = new CompositionRenderer(engine);
                const string Composing = "ni";
                const float OriginX = 20f;
                const float Baseline = 30f;
                float drop = renderer.UnderlineDrop;

                using (SKSurface surface = NewSurface(240, 80))
                {
                    SKCanvas canvas = surface.Canvas;
                    canvas.Clear(SKColors.White);
                    float pen = 0f;
                    using (SKPaint text = new SKPaint { Color = SKColors.Black, IsAntialias = true })
                    using (SKPaint underline = new SKPaint { Color = SKColors.Blue, Style = SKPaintStyle.Stroke, StrokeWidth = 1f, IsAntialias = false })
                    {
                        pen = renderer.Draw(canvas, string.Empty, Composing, OriginX, Baseline, FontSize, text, underline);
                    }
                    surface.Flush();

                    SKPixmap? pixmap = surface.PeekPixels();
                    Assert.NotNull(pixmap);

                    int left = (int)OriginX;
                    int right = (int)Math.Ceiling(pen);
                    Assert.True(right > left);

                    // 正对照：下划线那一带上有墨
                    int underlineInk = LegEPixels.CountNonWhite(pixmap!,
                        new SKRectI(left, (int)(Baseline + drop) - 1, right, (int)(Baseline + drop) + 2));
                    Assert.True(underlineInk > 0, "组合串下面没有下划线，实际墨数 " + underlineInk);

                    // 负对照：同一块表面上本来就该空着的下方带，一像素墨都没有
                    int below = LegEPixels.CountNonWhite(pixmap!,
                        new SKRectI(left, (int)(Baseline + drop) + 6, right, (int)(Baseline + drop) + 10));
                    Assert.Equal(0, below);

                    // 文字本身在基线之上：那一条带也得有墨（正对照，证明不是"整张图都空"）
                    int glyphInk = LegEPixels.CountNonWhite(pixmap!,
                        new SKRectI(left, (int)(Baseline - 12), right, (int)Baseline));
                    Assert.True(glyphInk > 0, "组合串本身没有画出来，实际墨数 " + glyphInk);
                }
            }
        }

        /// <summary>
        /// 没有组合串就不画下划线：同一条下划线位置上的墨数是零。
        /// 正对照在同一张表面上——组合串本身的字有墨。
        /// </summary>
        [Fact]
        public void WithoutComposition_NoUnderlineIsDrawn()
        {
            using (TextEngine engine = new TextEngine())
            {
                CompositionRenderer renderer = new CompositionRenderer(engine);
                const string Committed = "ni";
                const float OriginX = 20f;
                const float Baseline = 30f;
                float drop = renderer.UnderlineDrop;

                using (SKSurface surface = NewSurface(240, 80))
                {
                    SKCanvas canvas = surface.Canvas;
                    canvas.Clear(SKColors.White);
                    using (SKPaint text = new SKPaint { Color = SKColors.Black, IsAntialias = true })
                    using (SKPaint underline = new SKPaint { Color = SKColors.Blue, Style = SKPaintStyle.Stroke, StrokeWidth = 1f, IsAntialias = false })
                    {
                        renderer.Draw(canvas, Committed, string.Empty, OriginX, Baseline, FontSize, text, underline);
                    }
                    surface.Flush();

                    SKPixmap? pixmap = surface.PeekPixels();
                    Assert.NotNull(pixmap);

                    int left = (int)OriginX;
                    int right = (int)Math.Ceiling(OriginX + engine.OffsetAtIndex(Committed, Committed.Length, FontSize));

                    // 正对照：文字确实画了（否则"零墨"分不清是"没画下划线"还是"什么都没画"）
                    int glyphInk = LegEPixels.CountNonWhite(pixmap!,
                        new SKRectI(left, (int)(Baseline - 12), right, (int)Baseline));
                    Assert.True(glyphInk > 0, "已提交文本没有画出来，实际墨数 " + glyphInk);

                    // 下划线位置：零墨
                    int underlineInk = LegEPixels.CountNonWhite(pixmap!,
                        new SKRectI(left, (int)(Baseline + drop) - 1, right, (int)(Baseline + drop) + 2));
                    Assert.Equal(0, underlineInk);
                }
            }
        }

        private static SKSurface NewSurface(int width, int height)
        {
            return SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul))
                   ?? throw new InvalidOperationException("SKSurface.Create 失败");
        }
    }
}
