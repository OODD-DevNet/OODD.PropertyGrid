// (a) 像素取证：画一帧之后真的有墨吗？关掉绘制步骤之后同一套计数读得到零吗？
//
// 判据的形状（任务书要求）：
//   · 正对照：整块表面与**标签列区域**都必须有墨；
//   · 负对照：**真的**把绘制步骤关掉再跑一遍，同一套计数必须读到 0。
//     读不到 0 就说明这套计数没有鉴别力，测试是假的——所以负对照走的是同一条 RenderTo 路径
//     （把网格从控件树上摘掉），不是"另写一段不算的代码"。
//
// 区域一律来自控件自己的布局：标签列矩形取自那一行的 Label.Bounds（内容坐标），
// 经"内容坐标 − 滚动偏移 = 表面坐标"、"表面坐标 × scale = 设备像素"两次换算得到，
// 不写死任何屏幕坐标。

using System;
using SkiaSharp;
using OODD.PropertyGrid.Samples;
using Xunit;

namespace OODD.Ui.Hosts.Maui.Tests
{
    public sealed class MauiHostRenderTests
    {
        [Fact]
        public void 画一帧_整块表面与标签列都有墨_关掉绘制步骤后同一套计数读到零()
        {
            using var fixture = new MauiHostFixture(new DeviceModel());
            fixture.Render();

            SKPixmap pixmap = fixture.Pixels();
            SKRectI whole = new SKRectI(0, 0, fixture.DeviceWidth, fixture.DeviceHeight);
            Assert.True(MauiPixels.CountInk(pixmap, whole) > 0, "画完一帧，整块表面上应该有墨。");

            SKRectI labelDevice = MauiPixels.ToDevice(
                MauiGridLocator.LabelColumn(fixture.Grid, nameof(DeviceModel.Name)), fixture.Scale);
            Assert.True(MauiPixels.CountInk(pixmap, labelDevice) > 0, "标签列里应该有墨。");

            // ---- 负对照：关掉绘制步骤 ----
            // 把网格从控件树上摘掉，再走同一条 RenderTo 路径：
            // 内核照样清屏（底色 250,250,250，三个通道都 > 247），但不再画任何东西。
            fixture.Host.Root.Root.Remove(fixture.Grid);
            fixture.Render();

            pixmap = fixture.Pixels();
            Assert.Equal(0, MauiPixels.CountInk(pixmap, labelDevice));
            Assert.Equal(0, MauiPixels.CountInk(pixmap, whole));
        }

        [Fact]
        public void 负对照_不调RenderTo只刷底色_同一套计数读到零()
        {
            using var fixture = new MauiHostFixture(new DeviceModel());
            fixture.Render();

            SKPixmap pixmap = fixture.Pixels();
            SKRectI whole = new SKRectI(0, 0, fixture.DeviceWidth, fixture.DeviceHeight);
            Assert.True(MauiPixels.CountInk(pixmap, whole) > 0, "画完一帧，整块表面上应该有墨。");

            // 只刷底色、不画网格：墨必须是 0。
            fixture.ClearToBackground();
            pixmap = fixture.Pixels();
            Assert.Equal(0, MauiPixels.CountInk(pixmap, whole));
        }

        [Fact]
        public void 缩放只做一次_scale为二时墨落在逻辑矩形乘二的位置上()
        {
            using var one = new MauiHostFixture(new DeviceModel(), 480, 640, 1f);
            using var two = new MauiHostFixture(new DeviceModel(), 960, 1280, 2f);
            one.Render();
            two.Render();

            SKRectI labelOne = MauiPixels.ToDevice(
                MauiGridLocator.LabelColumn(one.Grid, nameof(DeviceModel.Name)), one.Scale);
            SKRectI labelTwo = MauiPixels.ToDevice(
                MauiGridLocator.LabelColumn(two.Grid, nameof(DeviceModel.Name)), two.Scale);

            Assert.True(MauiPixels.CountInk(one.Pixels(), labelOne) > 0, "scale=1 的标签列里应该有墨。");
            Assert.True(MauiPixels.CountInk(two.Pixels(), labelTwo) > 0, "scale=2 的标签列里应该有墨。");

            // 内容没变、只是缩放不同 → 墨的包围盒宽度应当随 scale 一起长。
            SKRectI inkOne = MauiPixels.InkBounds(one.Pixels(), new SKRectI(0, 0, one.DeviceWidth, one.DeviceHeight));
            SKRectI inkTwo = MauiPixels.InkBounds(two.Pixels(), new SKRectI(0, 0, two.DeviceWidth, two.DeviceHeight));
            Assert.True(inkOne.Width > 0, "scale=1 的墨包围盒应该有宽度。");
            Assert.True(inkTwo.Width >= inkOne.Width * 1.8,
                "scale=2 的墨包围盒宽度应当接近两倍，实际 " + inkTwo.Width + " 对 " + inkOne.Width);
        }
    }
}
