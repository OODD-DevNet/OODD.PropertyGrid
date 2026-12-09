// 缩进带的验收：缩进层级与深度对应。
//
// 源文件写明的口径：缩进宽度取主题令牌而不是各处写死——
// 改一个令牌，全树的缩进一起变，不会出现标签缩进 16 而值列缩进 14 的错位。
// 它是一个占位控件：宽度就是 深度×缩进宽，内容排在它右边。

using System;
using SkiaSharp;
using Xunit;
using OODD.Ui.Layout;
using OODD.Ui.Theme;

namespace OODD.Ui.Tests.Layout
{
    /// <summary>缩进带测试。</summary>
    public sealed class UiIndentBandTests
    {
        /// <summary>
        /// 缩进层级与深度对应：每深一级多占一个缩进宽。
        /// 期望值现场量取：缩进宽取自 band 自己的 IndentWidth。
        /// </summary>
        [Fact]
        public void TotalIndent_IsDepthTimesIndentWidth()
        {
            using (UiIndentBand band = new UiIndentBand())
            {
                float indent = band.IndentWidth;

                band.Depth = 0;
                Assert.Equal(0f, band.TotalIndent, 4);
                Assert.Equal(0f, band.Measure(new SKSize(500f, 100f)).Width, 4);

                band.Depth = 1;
                Assert.Equal(indent, band.TotalIndent, 4);
                Assert.Equal(indent, band.Measure(new SKSize(500f, 100f)).Width, 4);

                band.Depth = 3;
                Assert.Equal(3f * indent, band.TotalIndent, 4);
                Assert.Equal(3f * indent, band.Measure(new SKSize(500f, 100f)).Width, 4);
            }
        }

        /// <summary>
        /// 排版之后占掉的横向空间就是缩进宽，贴在左边缘。
        /// </summary>
        [Fact]
        public void Arrange_TakesTheIndentWidthOnTheLeftEdge()
        {
            using (UiIndentBand band = new UiIndentBand())
            {
                band.Depth = 2;
                band.Arrange(new SKRect(10f, 5f, 300f, 40f));

                Assert.Equal(10f, band.Bounds.Left, 4);
                Assert.Equal(10f + band.TotalIndent, band.Bounds.Right, 4);
                Assert.Equal(band.TotalIndent, band.Bounds.Width, 4);
            }
        }

        /// <summary>
        /// 相邻两级的缩进差正好一个缩进宽——树上的层级与横向位移对得上。
        /// </summary>
        [Fact]
        public void SiblingLevels_DifferByExactlyOneIndent()
        {
            using (UiIndentBand shallow = new UiIndentBand())
            using (UiIndentBand deep = new UiIndentBand())
            {
                shallow.Depth = 1;
                deep.Depth = 2;

                Assert.Equal(shallow.TotalIndent + shallow.IndentWidth, deep.TotalIndent, 4);
                Assert.True(deep.TotalIndent > shallow.TotalIndent);
            }
        }

        /// <summary>
        /// 深度与缩进宽的非法值被夹住：深度不为负，缩进宽不为负。
        /// </summary>
        [Fact]
        public void NegativeDepthAndIndent_AreClamped()
        {
            using (UiIndentBand band = new UiIndentBand())
            {
                band.Depth = -5;
                Assert.Equal(0, band.Depth);
                Assert.Equal(0f, band.TotalIndent, 4);

                band.Depth = 2;
                band.IndentWidth = -10f;
                Assert.Equal(0f, band.IndentWidth, 4);
                Assert.Equal(0f, band.TotalIndent, 4);
            }
        }

        /// <summary>
        /// 缩进宽取主题令牌；按 DPI 缩放的度量另开一个入口。
        /// 期望值现场量取：令牌值取自 UiMetrics。
        /// </summary>
        [Fact]
        public void IndentWidth_ComesFromTheThemeToken()
        {
            using (UiIndentBand plain = new UiIndentBand())
            {
                Assert.Equal(UiMetrics.IndentWidth, plain.IndentWidth, 4);
            }

            UiScaledMetrics metrics = new UiScaledMetrics(2f);
            using (UiIndentBand scaled = new UiIndentBand(metrics))
            {
                Assert.Equal(metrics.IndentWidth, scaled.IndentWidth, 4);
                Assert.Equal(UiMetrics.IndentWidth * 2f, scaled.IndentWidth, 4);

                scaled.Depth = 2;
                Assert.Equal(metrics.IndentWidth * 2f, scaled.TotalIndent, 4);
            }
        }
    }
}
