// MAUI 腿的剪贴板快捷键验收（U7 的收尾：MAUI 这条腿补上 Ctrl+C / Ctrl+V / Ctrl+X）。
//
// 这些用例只打 **A 层那一段**（键位档 → 网格 API），因为本工程不引用 B 层：
// 引用 B 层就要把 WinAppSDK 的打包任务拖进无头测试。壳层那一段
// （平台的 VirtualKey → 档位、事件出口、粘贴前的异步预取）是源码级事实，
// 由同工程的 MauiShellSourceTests 扫壳层源码核对。
//
// 断言纪律与其余腿一致：
//   · "复制出来的文本 == ActiveValueText" 配 "没选中时一格文本都不写"；
//   · "合法文本写回模型" 配 "非法文本被挡住、模型不动"；
//   · 编辑态与选中态是网格的两条不同出口，各打一次。
//
// 关掉机制会红在哪：
//   · 注释掉 MauiPropertyGridHost.TryHandleClipboardKey 的 Copy 分支 ⇒ 本文件复制类断言全红；
//   · 注释掉壳层 MauiImeProxy 里那句 ClipboardKeyRequested?.Invoke(...) ⇒
//     MauiShellSourceTests.壳层把剪贴板键位交给A层派发 红；
//   · 注释掉壳层 OnClipboardKey 里那句 await RefreshClipboardCacheAsync() ⇒
//     MauiShellSourceTests.壳层粘贴前先预取平台剪贴板 红。

using System;
using OODD.PropertyGrid.Samples;
using OODD.Ui.Editors;
using Xunit;

namespace OODD.Ui.Hosts.Maui.Tests
{
    /// <summary>MAUI 腿的 Ctrl+C / Ctrl+V / Ctrl+X 接线（A 层那一段）。</summary>
    public sealed class ClipboardShortcutTests
    {
        /// <summary>一块假剪贴板：读写都落在同一个字符串上，不碰系统剪贴板。</summary>
        private sealed class FakeClipboard
        {
            /// <summary>当前文本。</summary>
            public string Text = string.Empty;

            /// <summary>被写入的次数（负对照要断的是"一次都没写"）。</summary>
            public int WriteCount;

            /// <summary>挂到宿主的两个剪贴板出口上。</summary>
            /// <param name="host">A 层宿主。</param>
            public void Attach(MauiPropertyGridHost host)
            {
                host.ClipboardGet = () => Text;
                host.ClipboardSet += text =>
                {
                    Text = text ?? string.Empty;
                    WriteCount++;
                };
            }

            /// <summary>不经过写出口地预置一段文本（模拟别的进程放进剪贴板的内容）。</summary>
            /// <param name="text">文本。</param>
            public void Seed(string text) { Text = text; }
        }

        /// <summary>测试台 + 假剪贴板 + 被测模型（一起释放，`using` 只认这个壳）。</summary>
        private sealed class Harness : IDisposable
        {
            private readonly MauiHostFixture _fixture;
            private bool _disposed;

            internal Harness(MauiHostFixture fixture, FakeClipboard clipboard, DeviceModel model)
            {
                _fixture = fixture;
                Clipboard = clipboard;
                Model = model;
            }

            /// <summary>离屏测试台（A 层宿主 + 表面）。</summary>
            public MauiHostFixture Fixture => _fixture;

            /// <summary>属性网格本体。</summary>
            public OODD.PropertyGrid.PropertyGridWidget Grid => _fixture.Grid;

            /// <summary>假剪贴板。</summary>
            public FakeClipboard Clipboard { get; }

            /// <summary>被测模型：断言"模型值真的变了"就看它。</summary>
            public DeviceModel Model { get; }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                _fixture.Dispose();
            }
        }

        /// <summary>渲染一帧、挂上假剪贴板、把当前行落到指定属性上。</summary>
        private static Harness Open(DeviceModel model, string propertyName)
        {
            var fixture = new MauiHostFixture(model);
            fixture.Render();
            var clipboard = new FakeClipboard();
            clipboard.Attach(fixture.Host);

            int index = MauiGridLocator.RowIndexOf(fixture.Grid, propertyName);
            Assert.True(index >= 0, "投影里找不到属性行：" + propertyName);
            fixture.Grid.ActiveRowIndex = index;
            Assert.Equal(index, fixture.Grid.ActiveRowIndex);
            return new Harness(fixture, clipboard, model);
        }

        [Fact]
        public void CtrlC那一档_复制当前格文本_与ActiveValueText逐字一致()
        {
            using var h = Open(new DeviceModel(), "Name");

            string expected = h.Grid.ActiveValueText();
            Assert.False(string.IsNullOrEmpty(expected), "当前格没有可复制文本，这条用例没有区分度");

            Assert.True(h.Fixture.Host.TryHandleClipboardKey(MauiClipboardKey.Copy));

            // 逐字一致：取值由网格做，壳层不再各写一份"当前格是哪一族编辑器"的分支。
            Assert.Equal(expected, h.Clipboard.Text);
            Assert.Equal(h.Model.Name, h.Clipboard.Text);
            Assert.Equal(1, h.Clipboard.WriteCount);
        }

        [Fact]
        public void 没有选中行时_复制一格文本都不写()
        {
            using var fixture = new MauiHostFixture(new DeviceModel());
            fixture.Render();
            var clipboard = new FakeClipboard();
            clipboard.Attach(fixture.Host);

            // 负对照：ActiveRowIndex 的初值是 -1（没有任何选中）。
            Assert.Equal(-1, fixture.Grid.ActiveRowIndex);
            Assert.False(fixture.Host.TryHandleClipboardKey(MauiClipboardKey.Copy));
            Assert.Equal(0, clipboard.WriteCount);

            // 正对照：同一块剪贴板、同一个测试台，选中一行之后就写得进去。
            fixture.Grid.ActiveRowIndex = MauiGridLocator.RowIndexOf(fixture.Grid, "Name");
            Assert.True(fixture.Host.TryHandleClipboardKey(MauiClipboardKey.Copy));
            Assert.Equal(1, clipboard.WriteCount);
        }

        [Fact]
        public void None那一档不派发任何网格动作()
        {
            using var h = Open(new DeviceModel(), "Name");

            // 负对照：这一档的意思是"这不是剪贴板键"，网格与剪贴板都不许被碰。
            Assert.False(h.Fixture.Host.TryHandleClipboardKey(MauiClipboardKey.None));
            Assert.Equal(0, h.Clipboard.WriteCount);
            Assert.Equal("一号泵", h.Model.Name);
        }

        [Fact]
        public void CtrlV那一档_选中态把剪贴板写回模型()
        {
            using var h = Open(new DeviceModel(), "Name");
            h.Clipboard.Seed("二号泵");

            Assert.False(h.Grid.IsEditing);
            Assert.True(h.Fixture.Host.TryHandleClipboardKey(MauiClipboardKey.Paste));

            // 旧路径把文本塞进 ImeText，非编辑态会被网格直接丢掉（表现就是"Ctrl+V 没反应"）。
            Assert.Equal("二号泵", h.Model.Name);
        }

        [Fact]
        public void CtrlV那一档_编辑态只进编辑器缓冲区()
        {
            using var h = Open(new DeviceModel(), "Name");
            h.Clipboard.Seed("Z");

            Assert.True(h.Grid.BeginEdit(), "这一行开不了编辑态，这条用例没有区分度");
            var channel = h.Grid.GetEditor(h.Grid.ActiveRowIndex) as IUiValueChannel;
            Assert.NotNull(channel);

            Assert.True(h.Fixture.Host.TryHandleClipboardKey(MauiClipboardKey.Paste));

            // 与逐字输入同口径：进缓冲区不等于提交，模型要等 Enter。
            Assert.Equal("一号泵", h.Model.Name);
            Assert.True(channel!.DisplayText.IndexOf("Z", StringComparison.Ordinal) >= 0);
        }

        [Fact]
        public void CtrlV那一档_非法文本挡住_模型不动()
        {
            using var h = Open(new DeviceModel(), "IntervalMs");

            // 负对照：采样间隔是 int，非法文本必须被挡住。
            h.Clipboard.Seed("not-a-number");
            Assert.False(h.Fixture.Host.TryHandleClipboardKey(MauiClipboardKey.Paste));
            Assert.Equal(1000, h.Model.IntervalMs);

            // 正对照：同一条路径换成合法数字就写得进去。
            h.Clipboard.Seed("2000");
            Assert.True(h.Fixture.Host.TryHandleClipboardKey(MauiClipboardKey.Paste));
            Assert.Equal(2000, h.Model.IntervalMs);
        }

        [Fact]
        public void CtrlX那一档_先复制再把属性复位成默认值()
        {
            using var h = Open(new DeviceModel(), "Name");

            Assert.True(h.Fixture.Host.TryHandleClipboardKey(MauiClipboardKey.Cut));

            // 一次按键两件事：文本进剪贴板，属性写回该类型的默认值（string 是空串）。
            Assert.Equal("一号泵", h.Clipboard.Text);
            Assert.Equal(string.Empty, h.Model.Name);
        }

        [Fact]
        public void 三档键位互不相同_None就是那一个0()
        {
            // 壳层的翻译表就是照这四档写的：三档动作各占一个网格 API，None 占 0。
            Assert.Equal(0, (int)MauiClipboardKey.None);
            Assert.NotEqual(MauiClipboardKey.Copy, MauiClipboardKey.Cut);
            Assert.NotEqual(MauiClipboardKey.Cut, MauiClipboardKey.Paste);
            Assert.NotEqual(MauiClipboardKey.Paste, MauiClipboardKey.Copy);
        }
    }
}
