// U7：剪贴板有了消费者、多值不再显示成第一根对象的值。
//
// 旧路径的病：七个宿主各自写了一份"取当前格文本 + 塞进剪贴板"，
// 粘贴则把文本塞进 ImeText——非编辑态那条路会被网格直接丢掉，表现为 Ctrl+V 没反应。
// 现在网格自己消费 IUiClipboard，七腿只负责把快捷键转过来。
//
// 断言纪律：
//   · 无选中时"没写文本"必须配一条"有选中时确实写了"的正对照；
//   · 非法文本"没写回模型"必须配一条"合法文本确实写回了"的正对照；
//   · 多值"不是第一根的值"必须配一条"写入后所有根都变"的正对照。

using System;
using OODD.PropertyModel;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Editors;
using OODD.Ui.Input;
using Xunit;

namespace OODD.PropertyGrid.Tests
{
    /// <summary>剪贴板与多值的网格层验收。</summary>
    public sealed class ClipboardAndMultiValueTests
    {
        /// <summary>被测模型。</summary>
        public sealed class Sample
        {
            /// <summary>名称。</summary>
            public string Name { get; set; } = "alpha";

            /// <summary>数量。</summary>
            public int Count { get; set; } = 3;
        }

        /// <summary>假剪贴板：不碰系统剪贴板。</summary>
        private sealed class FakeClipboard : IUiClipboard
        {
            /// <summary>当前文本。</summary>
            public string Text { get; private set; } = string.Empty;

            /// <summary>写入次数。</summary>
            public int WriteCount { get; private set; }

            /// <inheritdoc />
            public string GetClipboardText() { return Text; }

            /// <inheritdoc />
            public void SetClipboardText(string text)
            {
                Text = text ?? string.Empty;
                WriteCount++;
            }

            /// <summary>不经过 SetClipboardText 地预置一段文本（模拟别的进程放的）。</summary>
            /// <param name="text">文本。</param>
            public void Seed(string text) { Text = text; }
        }

        /// <summary>多根会话的离屏测试台。</summary>
        private sealed class MultiRootHarness : IDisposable
        {
            private bool _disposed;

            /// <summary>构造测试台。</summary>
            /// <param name="roots">多个根对象。</param>
            public MultiRootHarness(object[] roots)
            {
                Host = new GridHost(420, 320);
                Root = new UiRoot(Host);
                Events = new UiEventHandler(Root);
                Root.Events = Events;
                Session = new PropertyModelSession(roots);
                Grid = new PropertyGridWidget(Session);
                Root.Root.Add(Grid);
                Root.SetFocus(Grid);
                Root.Render();
            }

            /// <summary>离屏宿主。</summary>
            public GridHost Host { get; }

            /// <summary>内核根。</summary>
            public UiRoot Root { get; }

            /// <summary>输入处理。</summary>
            public UiEventHandler Events { get; }

            /// <summary>会话。</summary>
            public PropertyModelSession Session { get; }

            /// <summary>网格。</summary>
            public PropertyGridWidget Grid { get; }

            /// <inheritdoc />
            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                Grid.Dispose();
                Host.Dispose();
            }
        }

        private static int FirstEditableRow(PropertyGridWidget grid)
        {
            for (int i = 0; i < grid.Rows.Count; i++)
            {
                if (!grid.Rows[i].IsGroupHeader) return i;
            }
            return -1;
        }

        [Fact]
        public void 复制_把当前格显示文本写进剪贴板()
        {
            var model = new Sample();
            using var harness = new GridHarness(model);
            harness.Render();
            var clipboard = new FakeClipboard();
            harness.Grid.Clipboard = clipboard;
            int row = FirstEditableRow(harness.Grid);
            Assert.True(row >= 0, "一行都没投影出来，这条用例没有区分度");

            harness.Grid.ActiveRowIndex = row;
            string expected = harness.Grid.ActiveValueText();
            Assert.False(string.IsNullOrEmpty(expected));

            Assert.True(harness.Grid.CopySelection());
            Assert.Equal(expected, clipboard.Text);

            // 负对照：同一块剪贴板交给一个"还没选中任何行"的新网格，
            // 复制必须一次都不写（ActiveRowIndex 的初值就是 -1）。
            int writes = clipboard.WriteCount;
            using var fresh = new GridHarness(model);
            fresh.Grid.Clipboard = clipboard;
            Assert.Equal(-1, fresh.Grid.ActiveRowIndex);
            Assert.False(fresh.Grid.CopySelection());
            Assert.Equal(writes, clipboard.WriteCount);
        }

        [Fact]
        public void 粘贴_非编辑态直接写回模型_不再丢字()
        {
            var model = new Sample();
            using var harness = new GridHarness(model);
            harness.Render();
            var clipboard = new FakeClipboard();
            harness.Grid.Clipboard = clipboard;

            int row = FirstEditableRow(harness.Grid);
            harness.Grid.ActiveRowIndex = row;
            PropertyPath path = harness.Grid.Rows[row].Path;
            // 确保这一行是 Name（string），粘贴的文本能直接写回。
            Assert.Equal("Name", path.Segments[path.Segments.Count - 1].Name);

            clipboard.Seed("pasted");
            Assert.False(harness.Grid.IsEditing);
            Assert.True(harness.Grid.PasteFromClipboard(), "非编辑态粘贴被丢掉了");

            // 负对照：旧路径把文本塞进 ImeText，非编辑态网格会丢掉，模型仍是 "alpha"。
            Assert.Equal("pasted", model.Name);
        }

        [Fact]
        public void 粘贴_非法文本报错且模型不动()
        {
            var model = new Sample();
            using var harness = new GridHarness(model);
            harness.Render();
            var clipboard = new FakeClipboard();
            harness.Grid.Clipboard = clipboard;

            // 找到 Count（int）那一行。
            int row = -1;
            for (int i = 0; i < harness.Grid.Rows.Count; i++)
            {
                PropertyPath p = harness.Grid.Rows[i].Path;
                if (p.Segments[p.Segments.Count - 1].Name == "Count") { row = i; break; }
            }
            Assert.True(row >= 0);
            harness.Grid.ActiveRowIndex = row;

            // 负对照：不是数值就该被转换器挡住，并留下错误说明。
            clipboard.Seed("not-a-number");
            Assert.False(harness.Grid.PasteFromClipboard());
            Assert.Equal(3, model.Count);
            Assert.True(harness.Grid.HasError);

            // 正对照：同一条路径换成合法数值就能写回，且错误被清掉。
            clipboard.Seed("42");
            Assert.True(harness.Grid.PasteFromClipboard());
            Assert.Equal(42, model.Count);
            Assert.False(harness.Grid.HasError);
        }

        [Fact]
        public void 粘贴_编辑态只进缓冲区不立即写模型()
        {
            var model = new Sample();
            using var harness = new GridHarness(model);
            harness.Render();
            var clipboard = new FakeClipboard();
            harness.Grid.Clipboard = clipboard;
            int row = FirstEditableRow(harness.Grid);
            harness.Grid.ActiveRowIndex = row;

            Assert.True(harness.Grid.BeginEdit());
            var channel = harness.Grid.GetEditor(row) as IUiValueChannel;
            Assert.NotNull(channel);

            clipboard.Seed("Z");
            Assert.True(harness.Grid.PasteFromClipboard());
            Assert.Equal("alpha", model.Name);
            Assert.True(channel!.DisplayText.IndexOf("Z", StringComparison.Ordinal) >= 0);
        }

        [Fact]
        public void 剪切_复制后把属性复位成默认值()
        {
            var model = new Sample();
            using var harness = new GridHarness(model);
            harness.Render();
            var clipboard = new FakeClipboard();
            harness.Grid.Clipboard = clipboard;
            int row = FirstEditableRow(harness.Grid);
            harness.Grid.ActiveRowIndex = row;

            Assert.True(harness.Grid.CutSelection());
            Assert.Equal("alpha", clipboard.Text);
            Assert.Equal(string.Empty, model.Name);
        }

        [Fact]
        public void 多值_显示多值标记而不是第一根的值()
        {
            var a = new Sample { Name = "alpha", Count = 3 };
            var b = new Sample { Name = "beta", Count = 3 };
            using var harness = new MultiRootHarness(new object[] { a, b });
            harness.Root.Render();

            int row = FirstEditableRow(harness.Grid);
            Assert.True(row >= 0);
            harness.Grid.ActiveRowIndex = row;
            PropertyPath path = harness.Grid.Rows[row].Path;

            var channel = harness.Grid.GetEditor(path) as IUiValueChannel;
            Assert.NotNull(channel);

            // 负对照：多值格绝不能显示成第一根对象的 "alpha"。
            Assert.Equal("<多值>", channel!.DisplayText);
            Assert.NotEqual(a.Name, channel.DisplayText);
        }

        [Fact]
        public void 多值_写入后所有根都变()
        {
            var a = new Sample { Name = "alpha", Count = 3 };
            var b = new Sample { Name = "beta", Count = 3 };
            using var harness = new MultiRootHarness(new object[] { a, b });
            int row = FirstEditableRow(harness.Grid);
            harness.Grid.ActiveRowIndex = row;

            var clipboard = new FakeClipboard();
            harness.Grid.Clipboard = clipboard;
            clipboard.Seed("unified");

            Assert.True(harness.Grid.PasteFromClipboard());

            // 会话的 SetValue 是多根原子写：两根都得是同一个新值。
            Assert.Equal("unified", a.Name);
            Assert.Equal("unified", b.Name);
            Assert.Equal("unified", harness.Grid.ActiveValueText());
        }
    }
}
