// (e) 焦点、(f) 剪贴板。
//
// 这两条守的是"宿主与内核之间的两条来回通道"：
//   焦点：内核 → 宿主（控件拿到键盘焦点 → 网格拿到焦点；反过来网格失焦 → 宿主收到）；
//   剪贴板：内核 → 宿主（读）与 宿主 → 内核（写）。
//
// 剪贴板这一条尤其重要：内核不直接碰系统剪贴板（七个宿主的权限口径不一样），
// 读与写都必须走宿主出口。断言用的是一份假剪贴板（自己实现的宿主出口），
// 顺便证明读写真的是同一个通道。

using System;
using OODD.PropertyGrid.Samples;
using Xunit;

namespace OODD.Ui.Hosts.Avalonia.Tests
{
    /// <summary>假剪贴板：宿主出口那一侧的替身。</summary>
    internal sealed class FakeClipboard
    {
        private string _text;

        /// <summary>构造假剪贴板。</summary>
        /// <param name="initial">初始内容。</param>
        public FakeClipboard(string initial = "")
        {
            _text = initial;
        }

        /// <summary>读次数。</summary>
        public int ReadCount { get; private set; }

        /// <summary>写次数。</summary>
        public int WriteCount { get; private set; }

        /// <summary>内容。</summary>
        public string Text
        {
            get { return _text; }
        }

        /// <summary>读。</summary>
        /// <returns>内容。</returns>
        public string Read()
        {
            ReadCount++;
            return _text;
        }

        /// <summary>写。</summary>
        /// <param name="text">内容。</param>
        public void Write(string text)
        {
            WriteCount++;
            _text = text ?? string.Empty;
        }
    }

    public sealed class FocusAndClipboardTests
    {
        // ------------------------------------------------------------ 焦点

        /// <summary>把焦点交给网格 → 网格真的拿到焦点。</summary>
        [Fact]
        public void 焦点交给网格之后网格就是聚焦的()
        {
            using AvaloniaHarness harness = new AvaloniaHarness(new DeviceModel());

            Assert.False(harness.Grid.IsFocused);

            harness.Host.FocusGrid();

            Assert.True(harness.Grid.IsFocused);
        }

        /// <summary>把焦点拿走 → 网格不再聚焦。</summary>
        [Fact]
        public void 焦点拿走之后网格就不再聚焦()
        {
            using AvaloniaHarness harness = new AvaloniaHarness(new DeviceModel());

            harness.Host.FocusGrid();
            Assert.True(harness.Grid.IsFocused);

            harness.Host.BlurGrid();

            Assert.False(harness.Grid.IsFocused);
        }

        /// <summary>焦点这条通道必须是双向的：给一次、收一次。</summary>
        [Fact]
        public void 焦点给一次收一次之后回到原样()
        {
            using AvaloniaHarness harness = new AvaloniaHarness(new DeviceModel());

            harness.Host.FocusGrid();
            harness.Host.BlurGrid();
            harness.Host.FocusGrid();

            Assert.True(harness.Grid.IsFocused);
        }

        // ------------------------------------------------------------ 剪贴板

        /// <summary>写剪贴板走宿主出口：写的内容落在假剪贴板上。</summary>
        [Fact]
        public void 写剪贴板走宿主出口()
        {
            using AvaloniaHarness harness = new AvaloniaHarness(new DeviceModel());
            var clipboard = new FakeClipboard("初始");
            harness.Host.ClipboardSet = clipboard.Write;
            harness.Host.ClipboardGet = clipboard.Read;

            harness.Host.SetClipboardText("你好");

            Assert.Equal(1, clipboard.WriteCount);
            Assert.Equal("你好", clipboard.Text);
        }

        /// <summary>读剪贴板走宿主出口：读到的就是宿主那一份。</summary>
        [Fact]
        public void 读剪贴板走宿主出口()
        {
            using AvaloniaHarness harness = new AvaloniaHarness(new DeviceModel());
            var clipboard = new FakeClipboard("宿主里的内容");
            harness.Host.ClipboardSet = clipboard.Write;
            harness.Host.ClipboardGet = clipboard.Read;

            string text = harness.Host.GetClipboardText();

            Assert.Equal(1, clipboard.ReadCount);
            Assert.Equal("宿主里的内容", text);
        }

        /// <summary>读写往返：写进去什么就读出什么。</summary>
        [Fact]
        public void 剪贴板读写能往返()
        {
            using AvaloniaHarness harness = new AvaloniaHarness(new DeviceModel());
            var clipboard = new FakeClipboard();
            harness.Host.ClipboardSet = clipboard.Write;
            harness.Host.ClipboardGet = clipboard.Read;

            harness.Host.SetClipboardText("round trip");

            Assert.Equal("round trip", harness.Host.GetClipboardText());
        }
    }
}
