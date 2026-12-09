// 颜色编辑器在宿主腿上的验收。
//
// 这一条守的是"色块"这条路径在**真实宿主**上也没断：
// 内核里画对了不等于宿主里画对了——宿主有自己的画布缩放与贴图管线，
// 中间任何一次换算出错，屏幕上的颜色就不是模型里的颜色。
//
// 负对照：
//   · 像素正对照 → 色块中心的像素必须等于模型里的颜色值；
//   · 改色 → 像素必须跟着变；
//   · Alpha 单独调 → RGB 三通道一个都不许动。

using System;
using System.Drawing;
using SkiaSharp;
using OODD.PropertyGrid.Samples;
using OODD.Ui;
using OODD.Ui.Editors;
using Xunit;

namespace OODD.Ui.Hosts.WinForms.Tests
{
    /// <summary>颜色编辑器的宿主腿验收。</summary>
    public sealed class ColorSwatchTests
    {
        /// <summary>取某一行值格里色块中心的像素颜色。</summary>
        private static SKColor SwatchPixel(WinFormsHarness harness, int rowIndex, ColorEditor editor)
        {
            SKRect swatch = editor.SwatchBounds;
            SKRectI valueRect = harness.ValueRect(rowIndex);
            SKRectI device = harness.ToDeviceRect(new SKRectI(
                (int)Math.Round(swatch.Left), (int)Math.Round(swatch.Top),
                (int)Math.Round(swatch.Right), (int)Math.Round(swatch.Bottom)));

            // 色块在值格左端，值格自身的下标可能被宿主挪过一点，
            // 取两者交集的中心才是真正落在色块上的那个点。
            int left = Math.Max(device.Left, valueRect.Left);
            int top = Math.Max(device.Top, valueRect.Top);
            int right = Math.Min(device.Right, valueRect.Right);
            int bottom = Math.Min(device.Bottom, valueRect.Bottom);
            Assert.True(right > left && bottom > top, "色块与值格没有交集，取不到像素");

            int x = (left + right) / 2;
            int y = (top + bottom) / 2;
            return harness.Pixels().GetPixelColor(x, y);
        }

        [Fact]
        public void 色块中心的像素等于模型里的颜色()
        {
            DeviceModel model = new DeviceModel();
            using WinFormsHarness harness = new WinFormsHarness(model);
            harness.Render();

            int rowIndex = harness.RowIndexOfValueType(typeof(Color));
            Assert.True(rowIndex >= 0, "样例模型里没有颜色属性行");

            var editor = (ColorEditor)harness.Grid.GetEditor(
                OODD.PropertyModel.PropertyPath.Root.AppendName("LampColor"))!;
            Assert.NotNull(editor);

            SKColor pixel = SwatchPixel(harness, rowIndex, editor);

            // 正对照：屏幕上的颜色就是模型里的颜色。
            // 宿主换算错一次（多乘一次 scale、通道顺序反了），这里必 FAIL。
            Assert.Equal(model.LampColor.R, pixel.Red);
            Assert.Equal(model.LampColor.G, pixel.Green);
            Assert.Equal(model.LampColor.B, pixel.Blue);
        }

        [Fact]
        public void 改色之后色块像素跟着变()
        {
            DeviceModel model = new DeviceModel();
            using WinFormsHarness harness = new WinFormsHarness(model);
            harness.Render();

            int rowIndex = harness.RowIndexOfValueType(typeof(Color));
            var editor = (ColorEditor)harness.Grid.GetEditor(
                OODD.PropertyModel.PropertyPath.Root.AppendName("LampColor"))!;

            SKColor before = SwatchPixel(harness, rowIndex, editor);
            Assert.Equal(model.LampColor.R, before.Red);

            Assert.True(editor.SetColor(new SKColor(0, 255, 0)));
            harness.Render();

            SKColor after = SwatchPixel(harness, rowIndex, editor);

            // 负对照：色块画的是"上一次的颜色"或者根本没接上值，这两行必 FAIL。
            Assert.Equal(0, after.Red);
            Assert.Equal(255, after.Green);
            Assert.Equal(0, after.Blue);
        }

        [Fact]
        public void 调Alpha只动Alpha通道_RGB原样保留()
        {
            DeviceModel model = new DeviceModel();
            using WinFormsHarness harness = new WinFormsHarness(model);
            harness.Render();

            var editor = (ColorEditor)harness.Grid.GetEditor(
                OODD.PropertyModel.PropertyPath.Root.AppendName("LampColor"))!;

            Assert.True(editor.SetAlpha(0x80));

            // 正对照：alpha 真的写回模型了。
            Assert.Equal(0x80, model.LampColor.A);

            // 负对照：RGB 三通道一个都没动。
            Assert.Equal(32, model.LampColor.R);
            Assert.Equal(128, model.LampColor.G);
            Assert.Equal(220, model.LampColor.B);
        }
    }
}
