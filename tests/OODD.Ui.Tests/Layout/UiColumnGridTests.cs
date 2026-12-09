// 两列网格的验收：列宽等式、总宽不够时的让步、分隔条与网格之间的回路。
//
// 源文件点名的可测形式：
//   "LabelColumnWidth + ValueColumnWidth 恒等于总宽"——这条等式是
//   "拖完之后两列仍然铺满整行"的直接可测形式，而不是一个需要另外核对的性质。
//   "回路只有一条，所以拖出来的宽度与键盘调出来的宽度不可能对不上。"

using System;
using System.Collections.Generic;
using SkiaSharp;
using Xunit;
using OODD.Ui;
using OODD.Ui.Layout;
using OODD.Ui.Tests.LegE;

namespace OODD.Ui.Tests.Layout
{
    /// <summary>两列网格测试。</summary>
    public sealed class UiColumnGridTests
    {
        private static UiColumnGrid NewGrid(out UiColumnRow row)
        {
            UiColumnGrid grid = new UiColumnGrid();
            LegEWidget label = new LegEWidget { Width = 40f, Height = 18f };
            LegEWidget value = new LegEWidget { Width = 60f, Height = 22f };
            row = grid.AddRow(label, value);
            return grid;
        }

        /// <summary>
        /// 标签列宽 + 值列宽 == 总宽。期望值现场量取：总宽就是排版时给的矩形宽。
        /// </summary>
        [Fact]
        public void LabelWidth_Plus_ValueWidth_EqualsTotalWidth()
        {
            using (UiColumnGrid grid = NewGrid(out UiColumnRow _))
            {
                SKRect rect = new SKRect(0f, 0f, 400f, 200f);
                grid.Arrange(rect);

                float total = rect.Width;
                Assert.Equal(total, grid.LabelColumnWidth + grid.ValueColumnWidth, 4);
                Assert.Equal(total - grid.LabelColumnWidth, grid.ValueColumnWidth, 4);
            }
        }

        /// <summary>
        /// 总宽不够时标签列让步，值列不被压没（MinimumValueWidth）。
        /// </summary>
        [Fact]
        public void NarrowTotal_LabelYields_AndValueKeepsItsMinimum()
        {
            using (UiColumnGrid grid = NewGrid(out UiColumnRow _))
            {
                float minimumValue = grid.MinimumValueWidth;
                SKRect rect = new SKRect(0f, 0f, 100f, 200f);
                grid.Arrange(rect);

                Assert.True(grid.ValueColumnWidth >= minimumValue,
                    "值列被压没了：" + grid.ValueColumnWidth + " < " + minimumValue);
                Assert.True(grid.LabelColumnWidth < 150d,
                    "总宽不够时标签列没有让步：" + grid.LabelColumnWidth);
                Assert.Equal(rect.Width, grid.LabelColumnWidth + grid.ValueColumnWidth, 4);
            }
        }

        /// <summary>
        /// 连两个下限都放不下时，网格按一半一半分，等式仍然成立。
        /// 期望值现场量取：分法是"总宽的一半"。
        /// </summary>
        [Fact]
        public void VeryNarrowTotal_StillSumsToTotalWidth()
        {
            using (UiColumnGrid grid = NewGrid(out UiColumnRow _))
            {
                SKRect rect = new SKRect(0f, 0f, 80f, 200f);
                grid.Arrange(rect);

                Assert.Equal(rect.Width, grid.LabelColumnWidth + grid.ValueColumnWidth, 4);
                Assert.Equal(rect.Width * 0.5f, grid.LabelColumnWidth, 4);
                Assert.Equal(rect.Width * 0.5f, grid.ValueColumnWidth, 4);
            }
        }

        /// <summary>
        /// 分隔条拖动 → 列宽回灌网格 → 排版后两列仍然铺满整行。
        /// </summary>
        [Fact]
        public void SplitterDrag_FeedsTheWidthBackIntoTheGrid()
        {
            using (UiColumnGrid grid = NewGrid(out UiColumnRow _))
            using (UiColumnSplitter splitter = new UiColumnSplitter())
            {
                grid.Splitter = splitter;
                grid.Arrange(new SKRect(0f, 0f, 400f, 200f));

                float grabbedAt = grid.LabelColumnWidth;
                Assert.True(splitter.BeginDrag(grabbedAt));
                Assert.True(splitter.DragTo(grabbedAt + 50f));

                // 回灌：网格的标签列宽就是分隔条拖出来的那个数
                Assert.Equal(splitter.ColumnWidth, grid.LabelColumnWidth, 4);

                grid.Arrange(new SKRect(0f, 0f, 400f, 200f));
                Assert.Equal(400f, grid.LabelColumnWidth + grid.ValueColumnWidth, 4);
                Assert.Equal(grid.LabelColumnWidth, splitter.ColumnWidth, 4);
            }
        }

        /// <summary>
        /// 拖出来的宽度与键盘调出来的宽度落在同一份列宽上——回路只有一条。
        /// </summary>
        [Fact]
        public void DragAndKeyboard_EndUpOnTheSameWidth()
        {
            using (UiColumnGrid grid = NewGrid(out UiColumnRow _))
            using (UiColumnSplitter splitter = new UiColumnSplitter())
            {
                grid.Splitter = splitter;
                grid.Arrange(new SKRect(0f, 0f, 400f, 200f));

                // 甲：拖
                float grabbedAt = grid.LabelColumnWidth;
                splitter.BeginDrag(grabbedAt);
                splitter.DragTo(grabbedAt + 40f);
                float afterDrag = splitter.ColumnWidth;
                Assert.Equal(afterDrag, grid.LabelColumnWidth, 4);

                // 乙：键盘
                Assert.True(splitter.HandleKey(KeyAction.Right));
                float afterKey = splitter.ColumnWidth;
                Assert.NotEqual(afterDrag, afterKey);
                Assert.Equal(afterKey, grid.LabelColumnWidth, 4);

                // 两条路最后落到同一个数上
                Assert.Equal(splitter.ColumnWidth, grid.LabelColumnWidth, 4);

                // 排版之后仍然一致，且两列仍然铺满整行
                grid.Arrange(new SKRect(0f, 0f, 400f, 200f));
                Assert.Equal(grid.LabelColumnWidth, splitter.ColumnWidth, 4);
                Assert.Equal(400f, grid.LabelColumnWidth + grid.ValueColumnWidth, 4);
            }
        }

        /// <summary>
        /// 行自上而下排布，行高取标签与值里更高的那个，行间距生效。
        /// 期望值现场量取：行高就是两个子控件量出来的高。
        /// </summary>
        [Fact]
        public void Rows_AreStackedTopToBottom_WithTheirOwnHeights()
        {
            using (UiColumnGrid grid = NewGrid(out UiColumnRow first))
            {
                LegEWidget label2 = new LegEWidget { Width = 40f, Height = 10f };
                LegEWidget value2 = new LegEWidget { Width = 60f, Height = 30f };
                UiColumnRow second = grid.AddRow(label2, value2);
                grid.RowGap = 4f;

                grid.Arrange(new SKRect(0f, 0f, 400f, 200f));

                float expectedFirst = Math.Max(first.Label.Measure(new SKSize(100f, 100f)).Height,
                                               first.Value.Measure(new SKSize(100f, 100f)).Height);
                float expectedSecond = Math.Max(second.Label.Measure(new SKSize(100f, 100f)).Height,
                                                second.Value.Measure(new SKSize(100f, 100f)).Height);

                Assert.Equal(expectedFirst, first.Height, 4);
                Assert.Equal(expectedSecond, second.Height, 4);
                Assert.Equal(0f, first.Bounds.Top, 4);
                Assert.Equal(first.Height, second.Bounds.Top - grid.RowGap, 4);
                Assert.True(second.Bounds.Bottom <= 200f, "最后一行越界了：" + second.Bounds.Bottom);
            }
        }

        /// <summary>
        /// 量算结果：标签列宽 + 最宽的值列，缺的那部分不补。
        /// 期望值现场量取：值列宽就是各行值控件量出来的宽度取最大。
        /// </summary>
        [Fact]
        public void Measure_ReportsLabelPlusWidestValue()
        {
            using (UiColumnGrid grid = NewGrid(out UiColumnRow _))
            {
                float labelColumn = grid.LabelColumnWidth;
                SKSize size = grid.Measure(new SKSize(400f, 200f));

                float valueWidth = grid.Rows[0].Value.Measure(new SKSize(400f - labelColumn, 200f)).Width;
                Assert.Equal(labelColumn + valueWidth, size.Width, 4);
            }
        }

        /// <summary>
        /// 标签列宽有下限：小于下限的赋值被夹住。
        /// </summary>
        [Fact]
        public void LabelColumnWidth_IsClampedToTheMinimum()
        {
            using (UiColumnGrid grid = NewGrid(out UiColumnRow _))
            {
                float minimum = grid.MinimumLabelWidth;
                grid.LabelColumnWidth = 1f;
                Assert.Equal(minimum, grid.LabelColumnWidth, 4);

                grid.LabelColumnWidth = 220f;
                Assert.Equal(220f, grid.LabelColumnWidth, 4);
            }
        }
    }
}
