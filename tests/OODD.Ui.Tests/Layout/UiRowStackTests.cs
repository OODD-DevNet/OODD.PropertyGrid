// 纵向行序列的验收：行高不等时按各自高度排布。
//
// 源文件写明的两条纪律：
//   1. 相邻两行不许重叠——下一行的顶边必须正好等于上一行的底边（加上行间距）；
//   2. 行不许越界——最后一行的底边不许超出容器。
// 这一层刻意不做"所有行等高"的假设：下拉、复选、颜色这些单元格的天然高度并不相同。

using System;
using System.Collections.Generic;
using SkiaSharp;
using Xunit;
using OODD.Ui.Layout;
using OODD.Ui.Tests.LegE;

namespace OODD.Ui.Tests.Layout
{
    /// <summary>纵向行序列测试。</summary>
    public sealed class UiRowStackTests
    {
        private static UiRowStack NewStack(out List<LegEWidget> rows)
        {
            UiRowStack stack = new UiRowStack();
            rows = new List<LegEWidget>();
            // 三行高度各不相同：内核不做"所有行等高"的假设
            float[] heights = new float[] { 10f, 20f, 30f };
            for (int i = 0; i < heights.Length; i++)
            {
                LegEWidget row = new LegEWidget { Width = 50f, Height = heights[i] };
                rows.Add(row);
                stack.Add(row);
            }
            return stack;
        }

        /// <summary>
        /// 每行量多高就画多高，下一行从它的底边接着排。
        /// 期望值现场量取：行高就是各行自己量出来的高。
        /// </summary>
        [Fact]
        public void Rows_AreStackedByTheirOwnHeights()
        {
            {
                UiRowStack stack = NewStack(out List<LegEWidget> rows);
                stack.Arrange(new SKRect(0f, 0f, 200f, 200f));

                float expectedTop = 0f;
                for (int i = 0; i < rows.Count; i++)
                {
                    float height = rows[i].Measure(new SKSize(200f, 200f)).Height;
                    Assert.Equal(expectedTop, rows[i].Bounds.Top, 4);
                    Assert.Equal(height, rows[i].Bounds.Height, 4);
                    expectedTop += height;
                }
                Assert.Equal(60f, expectedTop, 4);   // 10 + 20 + 30
            }
        }

        /// <summary>
        /// 相邻两行不重叠：下一行的顶边正好等于上一行的底边加上行间距。
        /// </summary>
        [Fact]
        public void AdjacentRows_TouchExactly_AndNeverOverlap()
        {
            {
                UiRowStack stack = NewStack(out List<LegEWidget> rows);
                stack.RowGap = 3f;
                stack.Arrange(new SKRect(0f, 0f, 200f, 200f));

                for (int i = 1; i < rows.Count; i++)
                {
                    Assert.Equal(rows[i - 1].Bounds.Bottom + stack.RowGap, rows[i].Bounds.Top, 4);
                    Assert.True(rows[i].Bounds.Top >= rows[i - 1].Bounds.Bottom,
                        "第 " + i + " 行压到了上一行上面");
                }
            }
        }

        /// <summary>
        /// 行不许越界：最后一行的底边不许超出容器。
        /// </summary>
        [Fact]
        public void LastRow_DoesNotOverflowTheContainer()
        {
            {
                UiRowStack stack = NewStack(out List<LegEWidget> rows);
                SKRect container = new SKRect(0f, 0f, 200f, 200f);
                stack.Arrange(container);

                Assert.True(rows[rows.Count - 1].Bounds.Bottom <= container.Bottom,
                    "最后一行越界了：" + rows[rows.Count - 1].Bounds.Bottom);
            }
        }

        /// <summary>
        /// 内边距参与排布：内容从内边距开始，量算高度也含内边距。
        /// </summary>
        [Fact]
        public void Padding_IsAppliedOnBothSides()
        {
            {
                UiRowStack stack = NewStack(out List<LegEWidget> rows);
                stack.Padding = new SKRect(5f, 7f, 9f, 11f);
                stack.Arrange(new SKRect(0f, 0f, 200f, 200f));

                Assert.Equal(5f, rows[0].Bounds.Left, 4);
                Assert.Equal(7f, rows[0].Bounds.Top, 4);
                Assert.True(rows[0].Bounds.Right <= 200f - 9f, "右边压到了内边距上");

                SKSize size = stack.Measure(new SKSize(200f, 200f));
                Assert.Equal(60f + 7f + 11f, size.Height, 4);
            }
        }

        /// <summary>
        /// 行默认拉满容器宽度：属性网格的行要满宽，
        /// 否则标签列与值列的边界在各行之间对不齐。
        /// </summary>
        [Fact]
        public void StretchRows_FillsTheContainerWidth()
        {
            {
                UiRowStack stack = NewStack(out List<LegEWidget> rows);
                stack.Arrange(new SKRect(0f, 0f, 200f, 200f));
                for (int i = 0; i < rows.Count; i++)
                {
                    Assert.Equal(200f, rows[i].Bounds.Width, 4);
                }

                stack.StretchRows = false;
                stack.Arrange(new SKRect(0f, 0f, 200f, 200f));
                for (int i = 0; i < rows.Count; i++)
                {
                    Assert.Equal(rows[i].Width, rows[i].Bounds.Width, 4);
                }
            }
        }

        /// <summary>
        /// 不可见的行不参与排布，也不计入可见行数。
        /// </summary>
        [Fact]
        public void InvisibleRows_AreSkipped()
        {
            {
                UiRowStack stack = NewStack(out List<LegEWidget> rows);
                Assert.Equal(3, stack.VisibleRowCount);

                rows[1].IsVisible = false;
                Assert.Equal(2, stack.VisibleRowCount);

                stack.Arrange(new SKRect(0f, 0f, 200f, 200f));
                Assert.Equal(10f, rows[2].Bounds.Top, 4);   // 中间那行没占位
            }
        }
    }
}
