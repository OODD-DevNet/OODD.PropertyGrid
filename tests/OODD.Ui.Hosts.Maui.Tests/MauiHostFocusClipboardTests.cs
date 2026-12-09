// (e) 焦点接管与 (f) 剪贴板。
//
// (e)：A.FocusGrid() → 网格拿到内核焦点；A.BlurGrid() → 焦点收回。
// (f)：剪贴板读写都走宿主出口：内核拿到的是宿主给的读法，写出去的是宿主收的那一份。

using OODD.PropertyGrid.Samples;
using Xunit;

namespace OODD.Ui.Hosts.Maui.Tests
{
    public sealed class MauiHostFocusClipboardTests
    {
        [Fact]
        public void 焦点接管_聚焦后网格是焦点控件_失焦后不是()
        {
            using var fixture = new MauiHostFixture(new DeviceModel());

            Assert.False(fixture.Grid.IsFocused);

            fixture.Host.FocusGrid();
            Assert.True(fixture.Grid.IsFocused, "FocusGrid 之后网格必须是焦点控件。");

            fixture.Host.BlurGrid();
            Assert.False(fixture.Grid.IsFocused, "BlurGrid 之后网格不能还是焦点控件。");
        }

        [Fact]
        public void 剪贴板_读写都走宿主出口()
        {
            using var fixture = new MauiHostFixture(new DeviceModel());

            string clipboard = "宿主里的内容";
            fixture.Host.ClipboardGet = () => clipboard;

            string? written = null;

            // 写出口把内容交给宿主，由宿主落到系统剪贴板——真实的 MAUI 壳层也是这么干的
            // （OnClipboardSet 先更新自己的缓存，再 Clipboard.SetTextAsync）。
            fixture.Host.ClipboardSet += text =>
            {
                written = text;
                clipboard = text;
            };

            Assert.Equal("宿主里的内容", fixture.Host.GetClipboardText());

            fixture.Host.SetClipboardText("内核写出来的");
            Assert.Equal("内核写出来的", written);
            Assert.Equal("内核写出来的", clipboard);
            Assert.Equal("内核写出来的", fixture.Host.GetClipboardText());
        }
    }
}
