// (a) 像素取证：画出来的到底是画了东西，还是只有一块底色。
//
// 这条断言守的是"宿主真的把内核的画面搬到表面上来了"。
// 光有行数、几何、命中这些断言，一个什么都不画的宿主也能全过——
// 所以这里必须落到像素上。
//
// 三条纪律：
//   1. 区域边界全部取自控件自己的布局（行控件的标签格 Bounds），不写死像素坐标；
//   2. 阈值 247（抗锯齿边缘会差一两个通道，再高就把浅底色当成墨）；
//   3. 说"这里没有墨"的地方必须配一条"这里有墨"作反证，
//      否则整个渲染停了，空 surface 一样能通过。

using System;
using SkiaSharp;
using OODD.PropertyGrid.Samples;
using Xunit;

namespace OODD.Ui.Hosts.Avalonia.Tests
{
    public sealed class PixelInkTests
    {
        /// <summary>正对照：渲染一帧之后画面上有墨。</summary>
        [Fact]
        public void 渲染一帧之后画面上有墨()
        {
            using AvaloniaHarness harness = new AvaloniaHarness(new DeviceModel());
            harness.Render();

            int ink = harness.Ink();
            Assert.True(ink > 0, "一帧画完，画面上一个墨点都没有——渲染根本没发生");
        }

        /// <summary>
        /// 标签格那一块必须有墨。区域取自行控件自己的标签格 Bounds。
        /// </summary>
        [Fact]
        public void 标签格里必须有墨()
        {
            using AvaloniaHarness harness = new AvaloniaHarness(new DeviceModel());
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
        /// 这一条证明"墨点统计"这个统计量真的有区分力——
        /// 如果关掉绘制之后仍然有墨，那前面两条断言就是自欺欺人。
        /// </summary>
        [Fact]
        public void 反证_不调用RenderTo就没有墨()
        {
            using AvaloniaHarness harness = new AvaloniaHarness(new DeviceModel());

            // 刻意不调 harness.Render()：绘制这条路整个不发生。
            int ink = harness.Ink();
            Assert.Equal(0, ink);
        }

        /// <summary>
        /// 反证的正面对照：同一块表面，先量"没画"的墨点数（必须是 0），
        /// 再画一帧量一次（必须大于 0）。两者必须在同一块表面上取，
        /// 这样"0"才说明得了问题。
        /// </summary>
        [Fact]
        public void 同一块表面上_画之前没有墨_画之后有墨()
        {
            using AvaloniaHarness harness = new AvaloniaHarness(new DeviceModel());

            int before = harness.Ink();
            harness.Render();
            int after = harness.Ink();

            Assert.Equal(0, before);
            Assert.True(after > before, "画了一帧之后墨点数没有增加（before=" + before + ", after=" + after + "）");
        }
    }
}
