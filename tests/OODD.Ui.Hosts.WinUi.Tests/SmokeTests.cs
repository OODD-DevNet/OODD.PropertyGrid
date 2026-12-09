// WinUI 宿主腿的无头冒烟测试：A 层能真的把网格画到离屏表面。
//
// 纪律（见 WinUiHarness.cs 文件头）：
//   1. 期望值现场量取；2. 零结果断言必须配正对照；3. 非白阈值不得高于 247。
//
// 关键负对照：把网格从内核树摘掉（DetachGrid）之后，表面必须**什么都不画**
// （WinUiPropertyGridHost.cs 文件头写明）。这样"这块地方有墨"才是有区分度的断言，
// 而不是"只要画了白底就算有墨"。

using OODD.PropertyGrid.Samples;
using SkiaSharp;
using Xunit;

namespace OODD.Ui.Hosts.WinUi.Tests
{
    public sealed class SmokeTests
    {
        [Fact]
        public void Render_ProducesInk_AndCanvasIsNotPreScaled()
        {
            using var harness = new WinUiHarness(new DeviceModel());
            harness.Render(1f);

            // A 层已声明 CanvasPreScaled 恒为 false（见 WinUiPropertyGridHost.cs）：
            // 内核的缩放只乘一次，不能由宿主预乘。这是这条腿最容易翻车的地方。
            Assert.False(harness.Host.IsCanvasPreScaled);

            // 网格确实画出来了：有墨（文本/网格线），不是空表面。
            int ink = harness.Ink();
            Assert.True(ink > 0, "渲染后表面应有墨（文本/网格线），实际 ink=" + ink);

            // 墨的外接矩形非空（与 ink>0 互为正/负对照的几何版本）。
            SKRectI bounds = harness.InkBounds();
            Assert.False(bounds.IsEmpty, "墨的外接矩形不应为空");
        }

        [Fact]
        public void Render_AtScale2_StillProducesInk()
        {
            using var harness = new WinUiHarness(new DeviceModel());
            harness.Render(2f);

            int ink = harness.Ink();
            Assert.True(ink > 0, "2x 缩放下表面仍应有墨，实际 ink=" + ink);
        }

        [Fact]
        public void DetachGrid_ZeroInk_NegativeControl()
        {
            using var harness = new WinUiHarness(new DeviceModel());
            harness.Render(1f);
            Assert.True(harness.Ink() > 0, "摘掉网格前应先有墨");

            // 负对照：摘掉网格再画，表面必须什么都不画（面板底色 250,250,250 落在阈值之外，不计墨）。
            harness.Host.DetachGrid();
            harness.Render(1f);
            Assert.Equal(0, harness.Ink());

            // 挂回网格，墨重新出现——证明之前的零不是"渲染器坏了"。
            harness.Host.AttachGrid();
            harness.Render(1f);
            Assert.True(harness.Ink() > 0, "挂回网格后墨应重新出现");
        }
    }
}
