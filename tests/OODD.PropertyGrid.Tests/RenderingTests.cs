// G 腿：离屏渲染取证。
//
// 这份用例守的是"网格真的往屏幕上画了东西"。
// 光有行数与几何的断言，一个什么都不画的网格也能全过——
// 所以这里必须落到像素上。
//
// 每条断言都配一条反证：
//   · 说"这里有墨"的，同一块表面上另有一条"这里没有墨"；
//   · 说"这里没有墨"的，同一块表面上另有一条"这里有墨"
//     （否则可能整个渲染都停了，空白只是因为什么都没画）。
//
// 口径：非白阈值一律 247（抗锯齿边缘会差一两个通道，阈值再高就把浅底色当成墨）；
// 区域边界全部取自被测对象自己的布局，不写死像素坐标。

using System;
using System.Diagnostics;
using System.Linq;
using SkiaSharp;
using OODD.PropertyModel;
using Xunit;

namespace OODD.PropertyGrid.Tests
{
    public sealed class RenderingTests
    {
        private const int Threshold = GridPixels.NonWhiteThreshold;

        /// <summary>末行之下、视口之内、避开分隔条那一列的空白带。</summary>
        private static SKRectI BlankBand(GridHarness harness, out SKRectI splitterStrip)
        {
            PropertyGridWidget grid = harness.Grid;
            SKRect viewport = grid.Viewport.Bounds;
            PropertyGridRowWidget? last = grid.RowWidgetAt(grid.Window.LastMaterializedRow);
            SKRect splitter = grid.Splitter.Bounds;

            int top = last == null ? (int)viewport.Top : (int)last.Bounds.Bottom + 4;
            int bottom = (int)viewport.Bottom - 4;
            int left = (int)grid.Options.LabelColumnWidth + 8;
            int right = harness.SurfaceWidth - 8;

            splitterStrip = new SKRectI(
                (int)splitter.Left,
                top,
                (int)splitter.Right,
                bottom);
            return new SKRectI(left, top, right, bottom);
        }

        /// <summary>
        /// 每一行的标签列与值列都得真有墨。
        /// 少画一行、少画一列，这一条立刻塌。
        /// </summary>
        [Fact]
        public void 每一行的标签列与值列都真的有墨()
        {
            using GridHarness harness = new GridHarness(new SampleModel());
            SKPixmap pixmap = harness.Pixels();
            PropertyGridWidget grid = harness.Grid;

            int labelWidth = (int)grid.Options.LabelColumnWidth;
            int checkedRows = 0;

            for (int i = 0; i < grid.Rows.Count; i++)
            {
                PropertyGridRowWidget? row = grid.RowWidgetAt(i);
                if (row == null) continue;

                int top = (int)row.Bounds.Top;
                int bottom = (int)row.Bounds.Bottom;

                int labelInk = GridPixels.CountNonWhite(pixmap, new SKRectI(0, top, labelWidth, bottom), Threshold);
                Assert.True(labelInk > 0, "第 " + i + " 行（" + row.Row.Path + "）的标签列没有墨");

                int valueInk = GridPixels.CountNonWhite(pixmap, new SKRectI(labelWidth, top, harness.SurfaceWidth, bottom), Threshold);
                Assert.True(valueInk > 0, "第 " + i + " 行（" + row.Row.Path + "）的值列没有墨");

                checkedRows++;
            }

            Assert.True(checkedRows > 0, "一行都没物化，这条断言等于没测");
        }

        /// <summary>
        /// 末行之下是空白；同一段纵向区间上的分隔条却是有墨的。
        /// 这一对是互相咬住的：只有分隔条那一列有墨，说明网格画了分隔条却没多画行。
        /// </summary>
        [Fact]
        public void 末行之下没有墨_同一段上的分隔条有墨()
        {
            // 32px 行高下样例模型行内容更高，夹具高度从默认 320 提到 560，
            // 保证末行之下仍有空白带（测试侧几何假设，不是产品回归）。
            using GridHarness harness = new GridHarness(new SampleModel(), height: 560);
            SKPixmap pixmap = harness.Pixels();

            SKRectI blank = BlankBand(harness, out SKRectI splitterStrip);

            int blankInk = GridPixels.CountNonWhite(pixmap, blank, Threshold);
            Assert.Equal(0, blankInk);

            // 反证：同一块表面、同一段纵向区间，分隔条那一列必须真的有墨。
            int splitterInk = GridPixels.CountNonWhite(pixmap, splitterStrip, Threshold);
            Assert.True(splitterInk > 0,
                "末行之下本该只有分隔条那一列有墨，结果分隔条也没有墨——"
                + "很可能整个渲染都没发生，上一条的 0 是假的");
        }

        /// <summary>
        /// 选中带说明的行之后，描述面板出现文字；没选中时面板内部是空的。
        /// 面板上沿那条分隔线不算文字，所以量的是分隔线以下。
        /// </summary>
        [Fact]
        public void 选中行之后描述面板才出现文字()
        {
            using GridHarness harness = new GridHarness(new SampleModel());
            SKPixmap pixmap = harness.Pixels();
            PropertyGridWidget grid = harness.Grid;

            int panelTop = (int)grid.Viewport.Bounds.Bottom + 2;
            SKRectI panelInterior = new SKRectI(0, panelTop, harness.SurfaceWidth, harness.SurfaceHeight);

            // 负对照：还没选中任何行，面板里只有上沿那条分隔线。
            Assert.Equal(-1, grid.ActiveRowIndex);
            Assert.Equal(0, GridPixels.CountNonWhite(pixmap, panelInterior, Threshold));

            // 正对照：点中带说明的行，面板里出现文字。
            harness.Click(20f, 36f);
            harness.Render();
            pixmap = harness.Pixels();

            Assert.Equal(0, grid.ActiveRowIndex);
            Assert.False(string.IsNullOrEmpty(grid.DescriptionText), "选中行之后描述文本不该为空");

            int ink = GridPixels.CountNonWhite(pixmap, panelInterior, Threshold);
            Assert.True(ink > 0, "描述面板里没有墨：文本没有真画出来");
        }

        /// <summary>
        /// 一万行的首开与滚动帧时间。
        /// 判据来自 Phase 3：首开 &lt; 150ms、滚动不掉帧。
        /// 滚动帧取多次的中位数：单次采样会被一次 GC 打断，中位数不会。
        /// </summary>
        [Fact]
        public void 一万行的首开与滚动帧时间在判据之内()
        {
            var options = new PropertyModelOptions { MaxChildrenPerNode = 0 };
            var model = new BigModel(10000);

            var sw = Stopwatch.StartNew();
            using GridHarness harness = new GridHarness(model, options);
            sw.Stop();
            long firstOpenMs = sw.ElapsedMilliseconds;

            // 展开集合：这一步才把一万条投影成行。
            sw.Restart();
            harness.Grid.SetExpanded(PropertyPath.Root.AppendName("Items"), true);
            harness.Render();
            sw.Stop();
            long expandMs = sw.ElapsedMilliseconds;

            Assert.True(harness.Grid.Rows.Count >= 10000,
                "投影出来的行数 " + harness.Grid.Rows.Count + " 不到一万，展开这一步没真干活");

            // 连续滚动若干帧，取中位数。
            const int Frames = 20;
            double[] samples = new double[Frames];
            for (int i = 0; i < Frames; i++)
            {
                sw.Restart();
                harness.Grid.ScrollTo(i * 1500f);
                harness.Render();
                sw.Stop();
                samples[i] = sw.Elapsed.TotalMilliseconds;
            }

            double[] sorted = samples.OrderBy(v => v).ToArray();
            double median = sorted[sorted.Length / 2];
            double worst = sorted[sorted.Length - 1];

            // 一帧的预算就是 16ms（60fps）。中位数超过它就是掉帧。
            Assert.True(median < 16d,
                "滚动帧中位数 " + median.ToString("F2") + "ms 超过一帧预算 16ms（最差一帧 " + worst.ToString("F2") + "ms）");
            Assert.True(firstOpenMs < 150,
                "一万行首开 " + firstOpenMs + "ms 超过判据 150ms");
            Assert.True(expandMs < 150,
                "展开一万行并渲染 " + expandMs + "ms 超过判据 150ms");

            // 滚了一路，物化行数仍然只占可见窗口那一小段。
            int visible = harness.Grid.Window.VisibleRowCount;
            int overscan = harness.Grid.Options.OverscanRows;
            Assert.True(harness.Grid.MaterializedRowCount <= visible + 2 * overscan + 1,
                "滚动之后物化了 " + harness.Grid.MaterializedRowCount + " 行，超过了可见行数 " + visible + " 加两侧预取带");
        }
    }
}
