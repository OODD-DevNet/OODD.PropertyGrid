// WinUI 宿主腿的像素取证测试。
//
// 纪律（WinUiHarness.cs 文件头第 2 条）：零结果断言必须配正对照。
// 所以"空白带没有墨"这条旁边一定有"标签列有墨"——两条落在同一块表面上，
// 整个渲染停了也会一起变，负对照才有区分度。

using OODD.PropertyGrid.Samples;
using SkiaSharp;
using Xunit;

namespace OODD.Ui.Hosts.WinUi.Tests
{
    public sealed class PixelInkTests
    {
        [Fact]
        public void LabelColumn_HasInk_PositiveControl()
        {
            using var harness = new WinUiHarness(new DeviceModel());
            harness.Render(1f);

            // 标签列里画的是属性名（文本），必有墨。
            int plainRow = harness.FirstPlainRow();
            SKRectI label = harness.LabelRect(plainRow);
            int labelInk = harness.Ink(label);
            Assert.True(labelInk > 0, "标签列应有文本墨，实际 ink=" + labelInk);
        }

        [Fact]
        public void BlankBand_HasNoInk_NegativeControl()
        {
            using var harness = new WinUiHarness(new DeviceModel());
            harness.Render(1f);

            // 末行之下、视口之内的空白带：不在任何行 Bounds 里，不应有墨。
            SKPoint blank = harness.BlankPoint();
            var region = new SKRectI((int)blank.X, (int)blank.Y, (int)blank.X + 8, (int)blank.Y + 8);
            int blankInk = harness.Ink(region);
            Assert.Equal(0, blankInk);
        }

        [Fact]
        public void InkCount_PositiveAlwaysExceedsNegative()
        {
            // 把"有墨"与"无墨"放在同一次渲染里比：正区域 ink > 0 且负区域 ink == 0。
            using var harness = new WinUiHarness(new DeviceModel());
            harness.Render(1f);

            int plainRow = harness.FirstPlainRow();
            int labelInk = harness.Ink(harness.LabelRect(plainRow));
            SKPoint blank = harness.BlankPoint();
            var region = new SKRectI((int)blank.X, (int)blank.Y, (int)blank.X + 8, (int)blank.Y + 8);
            int blankInk = harness.Ink(region);

            Assert.True(labelInk > 0, "标签列应有墨");
            Assert.Equal(0, blankInk);
        }
    }
}
