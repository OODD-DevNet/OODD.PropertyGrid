// WinUI 宿主腿的指针/焦点接线测试。
//
// 点进一个值格应当让内核进入编辑态并向宿主广播插入符矩形（A 层 OnCaretDeviceRect）。
// 这条连线是 A 层自己的事（不依赖 WinUI 运行时），所以无头可证。

using OODD.PropertyGrid.Samples;
using SkiaSharp;
using Xunit;

namespace OODD.Ui.Hosts.WinUi.Tests
{
    public sealed class PointerTests
    {
        [Fact]
        public void ClickValueCell_BroadcastsCaret()
        {
            using var harness = new WinUiHarness(new DeviceModel());
            harness.Render(1f);

            int before = harness.CaretRects.Count;

            int plainRow = harness.FirstPlainRow();
            harness.ClickValueCell(plainRow);

            // 点进值格 → 内核聚焦编辑器 → 广播插入符矩形。
            Assert.True(harness.CaretRects.Count > before,
                "点进值格后宿主应收到至少一个插入符矩形");

            // 渲染不应因点击而崩，且仍有墨。
            harness.Render(1f);
            Assert.True(harness.Ink() > 0);
        }

        [Fact]
        public void ClickBlankArea_DoesNotCrash()
        {
            using var harness = new WinUiHarness(new DeviceModel());
            harness.Render(1f);

            SKPoint blank = harness.BlankPoint();
            harness.Host.PointerDown(blank.X, blank.Y, PointerButton.Primary);
            harness.Host.PointerUp(blank.X, blank.Y);

            // 点空白只是取消选择/不动编辑态，不应抛异常。
            harness.Render(1f);
        }
    }
}
