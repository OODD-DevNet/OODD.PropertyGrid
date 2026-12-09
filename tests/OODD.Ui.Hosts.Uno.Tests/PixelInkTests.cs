// 像素取证：画出来的到底是画了东西，还是只有一块底色。
//
// 这条断言守的是"A 层真的把内核的画面搬到表面上来了"。
// 光有行数、几何、命中这些断言，一个什么都不画的宿主也能全过——所以这里必须落到像素上。
//
// 取证全部在离屏 SKSurface 上完成：**不开窗口、不起调度器、不进消息循环**。
// B 层那块 SKXamlCanvas 把 PaintSurface 给的 SKSurface 直接送到 CPU 位图，
// 所以这里走的与真机上的光栅化是同一条代码路径（SkiaSharp 的 CPU 后端），
// 只是不往屏幕上贴。
//
// 三条纪律：
//   1. 区域边界取自控件自己的布局（行控件的标签格 Bounds），不写死像素坐标；
//   2. 阈值 247；
//   3. 说"这里没有墨"的地方必须配一条"这里有墨"作正对照，
//      而且两条最好落在同一块表面上——否则整个渲染停了，空 surface 一样能通过。

using System;
using SkiaSharp;
using OODD.PropertyGrid;
using OODD.PropertyGrid.Samples;
using Xunit;

namespace OODD.Ui.Hosts.Uno.Tests
{
    public sealed class PixelInkTests
    {
        /// <summary>正对照：渲染一帧之后画面上有墨。</summary>
        [Fact]
        public void 渲染一帧之后画面上有墨()
        {
            using UnoHarness harness = new UnoHarness(new DeviceModel());
            harness.Render();

            int ink = harness.Ink();
            Assert.True(ink > 0, "一帧画完，画面上一个墨点都没有——渲染根本没发生");
        }

        /// <summary>标签格那一块必须有墨。区域取自行控件自己的标签格 Bounds。</summary>
        [Fact]
        public void 标签格里必须有墨()
        {
            using UnoHarness harness = new UnoHarness(new DeviceModel());
            harness.Render();

            int rows = 0;
            int labelInk = 0;
            for (int i = 0; i < harness.Grid.Rows.Count; i++)
            {
                if (harness.Grid.RowWidgetAt(i) == null) continue;

                SKRectI label = harness.LabelRect(i);
                labelInk += harness.Ink(label);
                rows++;
            }

            Assert.True(rows > 0, "一行都没物化，这条断言等于没测");
            Assert.True(labelInk > 0, "所有物化行的标签格里没有墨——画面上不是网格");
        }

        /// <summary>
        /// 反证：把绘制关掉（不调 RenderTo），画面上一个墨点都不能有。
        /// 这一条证明"墨点统计"这个统计量真的有区分力。
        /// </summary>
        [Fact]
        public void 反证_不调用RenderTo就没有墨()
        {
            using UnoHarness harness = new UnoHarness(new DeviceModel());

            // 刻意不调 harness.Render()：绘制这条路整个不发生。
            int ink = harness.Ink();
            Assert.Equal(0, ink);
        }

        /// <summary>
        /// 反证的正面对照：**同一块表面**上先量"没画"（必须 0），再画一帧量一次（必须大于 0）。
        /// 两条必须在同一块 buffer 上取，"0"才说明得了问题。
        /// </summary>
        [Fact]
        public void 同一块表面上_画之前没有墨_画之后有墨()
        {
            using UnoHarness harness = new UnoHarness(new DeviceModel());

            int before = harness.Ink();
            harness.Render();
            int after = harness.Ink();

            Assert.Equal(0, before);
            Assert.True(after > before,
                "画了一帧之后墨点数没有增加（before=" + before + ", after=" + after + "）");
        }

        /// <summary>
        /// 缩放只发生一次。两个测试台刻意让**逻辑视口完全相同**
        /// （420×600 设备像素 @scale1 与 840×1200 设备像素 @scale2，
        /// 除出来的逻辑尺寸都是 420×600），于是画面内容一模一样，
        /// 唯一的区别是那一次乘：墨的外接矩形必须**正好**两倍。
        ///
        /// 反证方向两个都覆盖：
        ///   * 一次都没乘 → 2 倍表面上的墨仍铺在 420×600 的左上角，外接矩形不翻倍；
        ///   * 乘了两次 → 内容变成四倍大，顶边被推到 y=4×24、底边超出表面，
        ///     外接矩形既不是两倍高（被表面裁掉）也不是两倍顶边。
        /// </summary>
        [Fact]
        public void 缩放只乘一次_同一逻辑视口下墨的外接矩形正好翻倍()
        {
            using UnoHarness one = new UnoHarness(new DeviceModel());
            one.Render(1f);
            SKRect boundsAtOne = one.Grid.Bounds;
            SKRectI inkAtOne = one.InkBounds();

            using UnoHarness two = new UnoHarness(
                new DeviceModel(),
                UnoHarness.SurfaceWidth * 2,
                UnoHarness.SurfaceHeight * 2);
            two.Render(2f);
            SKRect boundsAtTwo = two.Grid.Bounds;
            SKRectI inkAtTwo = two.InkBounds();

            Assert.True(inkAtOne.Height > 0 && inkAtOne.Width > 0, "1 倍表面上没有墨，这条断言等于没测");
            Assert.False(inkAtTwo.IsEmpty, "2 倍表面上没有墨，这条断言等于没测");

            // 逻辑尺寸 = 设备像素 ÷ scale：420×600 ÷1 与 840×1200 ÷2 必须相等。
            Assert.Equal(boundsAtOne.Width, boundsAtTwo.Width, 2);
            Assert.Equal(boundsAtOne.Height, boundsAtTwo.Height, 2);

            // 设备像素上的落点 = 逻辑尺寸 × scale，只乘这一次。
            Assert.Equal(2 * inkAtOne.Top, inkAtTwo.Top);
            Assert.Equal(2 * inkAtOne.Height, inkAtTwo.Height);
            Assert.Equal(2 * inkAtOne.Left, inkAtTwo.Left);
            Assert.Equal(2 * inkAtOne.Width, inkAtTwo.Width);
        }

        /// <summary>
        /// 重绘请求这条出口真的在响，而且带的是**设备像素**脏区。
        /// 判据：脏区高度 = 那个控件的逻辑高度 × scale，**只乘一次**。
        /// 正对照在同一个测试台上：scale=2 与 scale=1 各请求一次同一个控件，
        /// 前者脏区必须是后者的两倍高——乘了两次的话会变成四倍。
        /// </summary>
        [Fact]
        public void 重绘请求带的是乘过一次缩放的设备脏区()
        {
            using UnoHarness harness = new UnoHarness(new DeviceModel());

            // 先画一帧：内核按可见性物化行控件，没画过就没有行可取。
            harness.Render(1f);
            int rowIndex = harness.FirstPlainRow();
            PropertyGridRowWidget row = harness.Row(rowIndex);
            float logicalHeight = row.Label.Bounds.Height;
            Assert.True(logicalHeight > 0f, "标签格逻辑高度为 0，这条断言没有区分力");

            int beforeOne = harness.InvalidateCount;
            harness.Host.Root.RequestWidgetRepaint(row.Label);
            Assert.True(harness.InvalidateCount > beforeOne, "控件请求重绘没有走到宿主出口");
            int dirtyHeightAtOne = harness.LastDirty.Height;

            harness.Render(2f);
            int beforeTwo = harness.InvalidateCount;
            harness.Host.Root.RequestWidgetRepaint(row.Label);
            Assert.True(harness.InvalidateCount > beforeTwo, "scale=2 时控件请求重绘没有走到宿主出口");
            int dirtyHeightAtTwo = harness.LastDirty.Height;

            Assert.True(dirtyHeightAtOne > 0, "脏区没有高度，等于没给出重绘区域");

            // 脏区是整数设备矩形，1 倍时的取整误差最多 1 像素，放大两倍后仍是 1 像素，
            // 所以容差固定为 1（不是按比例放宽）：把缩放乘两次会得到四倍高，落不进这个区间。
            Assert.InRange(dirtyHeightAtTwo, 2 * dirtyHeightAtOne - 1, 2 * dirtyHeightAtOne + 1);
        }
    }
}
