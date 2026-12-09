// Eto 腿的剪贴板快捷键验收（U7 的收尾：Eto 这条腿补上 Ctrl+C / Ctrl+V / Ctrl+X）。
//
// 断言打的是**这条腿自己的接线**，不是网格的剪贴板语义（那些在
// tests/OODD.PropertyGrid.Tests/ClipboardAndMultiValueTests.cs 里已经钉死）：
//
//   一、B 层的翻译表：Eto 的 Keys → A 层的三档剪贴板键位（含修饰位必须先抹）。
//   二、A 层的派发：那一档确实打到网格的 CopySelection / CutSelection / PasteFromClipboard。
//   三、两半合起来就是"按下 Ctrl+C ⇒ 当前格的文本进了剪贴板"。
//
// 无头：不开窗口、不起消息循环、不 new Application。
// EtoKeyMap 只是静态枚举翻译，不需要 Eto 运行时；EtoPropertyGridHost 没有框架类型，
// SkiaSharp 的离屏 SKSurface 走纯 CPU 光栅化。
//
// 关掉机制会红在哪：
//   · 注释掉 EtoKeyMap.ToClipboardKey 的 case Keys.C ⇒ 第一组断言全红；
//   · 注释掉 EtoPropertyGridHost.TryHandleClipboardKey 的 Copy 分支 ⇒ 复制类断言红；
//   · 注释掉 EtoPropertyGridControl.OnKeyDown 里那句 _host.TryHandleClipboardKey(...) ⇒
//     EtoLayerBoundaryTests.壳层的剪贴板键位交给A层派发 红（源码级，见那个文件）。

using System;
using Eto.Forms;
using OODD.PropertyGrid;
using OODD.PropertyModel;
using OODD.Ui.Editors;
using Xunit;

namespace OODD.Ui.Hosts.Eto.Tests
{
    /// <summary>Eto 腿的 Ctrl+C / Ctrl+V / Ctrl+X 接线。</summary>
    public sealed class ClipboardShortcutTests
    {
        /// <summary>
        /// 按属性名找投影里的行下标。行下标当场从被测网格上读，不写死。
        /// </summary>
        private static int RowIndexOf(PropertyGridWidget grid, string propertyName)
        {
            var rows = grid.Rows;
            for (int i = 0; i < rows.Count; i++)
            {
                PropertyPath path = rows[i].Path;
                if (path.Count == 0) continue;
                PathSegment last = path[path.Count - 1];
                if (last.Kind != PathSegmentKind.Name) continue;
                if (string.Equals(last.Name, propertyName, StringComparison.Ordinal)) return i;
            }

            return -1;
        }

        /// <summary>渲染一帧并把当前行落到指定属性上（网格要先被画过一行才物化出来）。</summary>
        private static void Select(EtoHarness harness, string propertyName)
        {
            harness.Render();
            int index = RowIndexOf(harness.Grid, propertyName);
            Assert.True(index >= 0, "投影里找不到属性行：" + propertyName);
            harness.Grid.ActiveRowIndex = index;
            Assert.Equal(index, harness.Grid.ActiveRowIndex);
        }

        [Fact]
        public void 壳层把三个字母键翻成三档剪贴板键位()
        {
            // 正对照：C/X/V 各归一档。
            Assert.Equal(EtoClipboardKey.Copy, EtoKeyMap.ToClipboardKey(Keys.C));
            Assert.Equal(EtoClipboardKey.Cut, EtoKeyMap.ToClipboardKey(Keys.X));
            Assert.Equal(EtoClipboardKey.Paste, EtoKeyMap.ToClipboardKey(Keys.V));

            // 负对照：别的字母键与功能键都不是剪贴板键。
            Assert.Equal(EtoClipboardKey.None, EtoKeyMap.ToClipboardKey(Keys.A));
            Assert.Equal(EtoClipboardKey.None, EtoKeyMap.ToClipboardKey(Keys.None));
            Assert.Equal(EtoClipboardKey.None, EtoKeyMap.ToClipboardKey(Keys.Enter));

            // Eto 的 Keys 是 [Flags]，修饰位在 0x1000 以上（KeyMask=0xFFF）。
            // 后端把 Ctrl 或进 e.Key 时，不抹位就是 (Keys.C|Keys.Control) != Keys.C，
            // 快捷键静默失效——这一条就是"抹位"这个动作的区分度。
            Assert.Equal(EtoClipboardKey.Copy, EtoKeyMap.ToClipboardKey(Keys.Control | Keys.C));
            Assert.Equal(EtoClipboardKey.Paste, EtoKeyMap.ToClipboardKey(Keys.Control | Keys.V));
        }

        [Fact]
        public void CtrlC那一档_复制的是当前格文本_与ActiveValueText逐字一致()
        {
            var model = new EtoProbeModel();
            using var harness = new EtoHarness(model);
            Select(harness, "Name");

            string expected = harness.Grid.ActiveValueText();
            Assert.False(string.IsNullOrEmpty(expected), "当前格没有可复制文本，这条用例没有区分度");

            Assert.True(harness.Host.TryHandleClipboardKey(EtoClipboardKey.Copy));
            Assert.Equal(expected, harness.Clipboard);

            // 正对照的另一半：文本就是模型真值，不是别的格子的。
            Assert.Equal(model.Name, harness.Clipboard);
        }

        [Fact]
        public void 没有选中行时_复制一格文本都不写()
        {
            using var harness = new EtoHarness(new EtoProbeModel());
            harness.Render();

            // 负对照：ActiveRowIndex 的初值是 -1（没有任何选中）。
            Assert.Equal(-1, harness.Grid.ActiveRowIndex);
            Assert.False(harness.Host.TryHandleClipboardKey(EtoClipboardKey.Copy));
            Assert.Equal(string.Empty, harness.Clipboard);

            // 正对照：同一块剪贴板、同一个测试台，选中一行之后就写得进去。
            Select(harness, "Name");
            Assert.True(harness.Host.TryHandleClipboardKey(EtoClipboardKey.Copy));
            Assert.NotEqual(string.Empty, harness.Clipboard);
        }

        [Fact]
        public void None那一档不派发任何网格动作()
        {
            using var harness = new EtoHarness(new EtoProbeModel());
            Select(harness, "Name");

            // 负对照：这一档是"这不是剪贴板键"，谁也不许被调到。
            Assert.False(harness.Host.TryHandleClipboardKey(EtoClipboardKey.None));
            Assert.Equal(string.Empty, harness.Clipboard);
            Assert.Equal("alpha", harness.Grid.ActiveValueText());
        }

        [Fact]
        public void CtrlV那一档_选中态把剪贴板写回模型()
        {
            var model = new EtoProbeModel();
            using var harness = new EtoHarness(model);
            Select(harness, "Name");
            harness.Host.ClipboardGet = () => "pasted-by-ctrl-v";

            Assert.False(harness.Grid.IsEditing);
            Assert.True(harness.Host.TryHandleClipboardKey(EtoClipboardKey.Paste));

            // 模型变了才算接上：旧路径把文本塞进 ImeText，非编辑态会被网格丢掉。
            Assert.Equal("pasted-by-ctrl-v", model.Name);
        }

        [Fact]
        public void CtrlV那一档_编辑态只进编辑器缓冲区()
        {
            var model = new EtoProbeModel();
            using var harness = new EtoHarness(model);
            Select(harness, "Name");
            harness.Host.ClipboardGet = () => "Z";

            Assert.True(harness.Grid.BeginEdit(), "这一行开不了编辑态，这条用例没有区分度");
            var channel = harness.Grid.GetEditor(harness.Grid.ActiveRowIndex) as IUiValueChannel;
            Assert.NotNull(channel);

            Assert.True(harness.Host.TryHandleClipboardKey(EtoClipboardKey.Paste));

            // 与逐字输入同口径：进了缓冲区不等于提交，模型要等 Enter。
            Assert.Equal("alpha", model.Name);
            Assert.True(channel!.DisplayText.IndexOf("Z", StringComparison.Ordinal) >= 0);
        }

        [Fact]
        public void CtrlV那一档_非法文本挡住_模型不动()
        {
            var model = new EtoProbeModel();
            using var harness = new EtoHarness(model);
            Select(harness, "Count");
            harness.Host.ClipboardGet = () => "not-a-number";

            // 负对照：Count 是 int，非法文本必须被挡住。
            Assert.False(harness.Host.TryHandleClipboardKey(EtoClipboardKey.Paste));
            Assert.Equal(3, model.Count);

            // 正对照：同一条路径换成合法数字就写得进去。
            harness.Host.ClipboardGet = () => "42";
            Assert.True(harness.Host.TryHandleClipboardKey(EtoClipboardKey.Paste));
            Assert.Equal(42, model.Count);
        }

        [Fact]
        public void CtrlX那一档_先复制再把该属性复位成默认值()
        {
            var model = new EtoProbeModel();
            using var harness = new EtoHarness(model);
            Select(harness, "Name");

            Assert.True(harness.Host.TryHandleClipboardKey(EtoClipboardKey.Cut));

            // 复制与复位是同一次按键：文本进了剪贴板，属性网格里没有"删掉一个属性"，
            // "取走"只能落成一次明确的写入（string 的默认值是空串）。
            Assert.Equal("alpha", harness.Clipboard);
            Assert.Equal(string.Empty, model.Name);
        }
    }
}
