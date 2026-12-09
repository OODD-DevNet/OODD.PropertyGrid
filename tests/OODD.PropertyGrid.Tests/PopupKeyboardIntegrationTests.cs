// 弹层键盘导航的端到端验收：网格输入路径 → 弹层 → 根对象。
//
// 内核腿（PopupKeyboardTests）量过编辑器+管理器自己的机制；这一腿量的是
// **网格自己接线 + 网格输入路径**那条路：
//   · 弹层开着时按方向键：键先到弹层（挪高亮）再到网格——网格焦点不抢键盘；
//   · 回车确认经网格写回管线落到根对象上的 FontSpec，字号样式原样保留；
//   · 窗口跨缘：方向键把高亮挪出窗口下缘，窗口滚一格，回车挑中的仍是全量下标上的那个族；
//   · 枚举下拉（DropdownEditor）：Down 挪高亮、Enter 写回模型、Esc 不写。
//
// 坐标口径与字体弹层腿同一套：本腿模型行少，ScrollOffset 恒 0，
// 开层点与窗口行矩形都从编辑器/弹层内容上现场量。

using System;
using SkiaSharp;
using OODD.PropertyModel;
using OODD.Ui;
using OODD.Ui.Editors;
using OODD.Ui.Layer;
using Xunit;

namespace OODD.PropertyGrid.Tests
{
    /// <summary>弹层键盘导航的端到端验收用例。</summary>
    public sealed class PopupKeyboardIntegrationTests
    {
        private static FontEditor EditorOf(GridHarness harness, string name)
        {
            var editor = harness.Grid.GetEditor(PropertyPath.Root.AppendName(name)) as FontEditor;
            Assert.NotNull(editor);
            return editor!;
        }

        private static void ClickButton(GridHarness harness, FontEditor editor)
        {
            SKRect button = editor.FamilyButtonBounds;
            Assert.True(button.Width > 0f, "取证前提：下拉按钮几何可得，Width=" + button.Width);
            harness.Click(button.MidX, button.MidY - harness.Grid.ScrollOffset);
            harness.Render();
            Assert.True(harness.Events.Popups.IsOpen, "取证前提：点族名按钮开出弹层");
        }

        [Fact]
        public void 键盘经网格输入路径挪高亮_回车写回根对象字号样式保留()
        {
            var model = new FontModel();
            using var harness = new GridHarness(model, height: 900);
            harness.Render();

            FontEditor editor = EditorOf(harness, "Caption");
            Assert.Equal("Arial", model.Caption.Family);

            ClickButton(harness, editor);
            var windowed = (IPopupWindowedListContent)harness.Events.Popups.Content!;
            var kb = (IPopupKeyboardContent)windowed;

            harness.Events.OnKeyDown(new KeyInfo(KeyAction.Down));
            harness.Events.OnKeyDown(new KeyInfo(KeyAction.Down));
            Assert.True(harness.Events.Popups.IsOpen, "挪高亮不收层");
            string expected = windowed.Items[kb.HighlightedIndex];
            Assert.NotEqual("Arial", expected);

            harness.Events.OnKeyDown(new KeyInfo(KeyAction.Enter));
            harness.Render();

            Assert.Equal(expected, model.Caption.Family);
            Assert.Equal(14.0, model.Caption.Size);
            Assert.False(model.Caption.Bold);
            Assert.False(model.Caption.Italic);
            Assert.False(harness.Events.Popups.IsOpen, "确认即收层");
            Assert.False(harness.Grid.HasError);
        }

        [Fact]
        public void Esc取消不写根对象()
        {
            var model = new FontModel();
            using var harness = new GridHarness(model, height: 900);
            harness.Render();

            FontEditor editor = EditorOf(harness, "Caption");
            ClickButton(harness, editor);

            harness.Events.OnKeyDown(new KeyInfo(KeyAction.Down));
            harness.Events.OnKeyDown(new KeyInfo(KeyAction.Down));
            var kb = (IPopupKeyboardContent)harness.Events.Popups.Content!;
            Assert.True(harness.Events.Popups.Content!.SelectedIndex != kb.HighlightedIndex,
                "取证前提：高亮已挪离已提交行（selected=" + harness.Events.Popups.Content.SelectedIndex + " highlight=" + kb.HighlightedIndex + "），Esc 才有「取消」可证");

            harness.Events.OnKeyDown(new KeyInfo(KeyAction.Escape));

            Assert.False(harness.Events.Popups.IsOpen);
            Assert.True(model.Caption.Family == "Arial", "Esc 不写值，实际 " + model.Caption.Family);
            Assert.Equal(14.0, model.Caption.Size);
        }

        [Fact]
        public void 方向键跨窗口_窗口滚一格_回车挑中滚后的高亮()
        {
            var model = new FontModel();
            using var harness = new GridHarness(model, height: 900);
            harness.Render();

            FontEditor editor = EditorOf(harness, "Caption");
            ClickButton(harness, editor);
            var windowed = (IPopupWindowedListContent)harness.Events.Popups.Content!;
            var kb = (IPopupKeyboardContent)windowed;
            int first0 = windowed.FirstVisibleIndex;
            int highlight0 = kb.HighlightedIndex;
            Assert.True(highlight0 + FontEditor.VisibleItemCount <= windowed.Items.Count - 1,
                "取证前提：高亮下方还有一整窗的族名（highlight=" + highlight0 + " count=" + windowed.Items.Count + "）");

            for (int i = 0; i < FontEditor.VisibleItemCount; i++)
            {
                harness.Events.OnKeyDown(new KeyInfo(KeyAction.Down));
            }

            Assert.Equal(highlight0 + FontEditor.VisibleItemCount, kb.HighlightedIndex);
            Assert.Equal(highlight0 + 1, windowed.FirstVisibleIndex);
            string expected = windowed.Items[kb.HighlightedIndex];
            Assert.NotEqual("Arial", expected);

            harness.Events.OnKeyDown(new KeyInfo(KeyAction.Enter));

            Assert.True(model.Caption.Family == expected, "回车挑中的是全量下标上的高亮族（期望 " + expected + " 实际 " + model.Caption.Family + "），不是窗口首行");
            Assert.Equal(14.0, model.Caption.Size);
            Assert.False(harness.Events.Popups.IsOpen);
        }

        [Fact]
        public void 枚举下拉键盘回车写回模型_Esc不写()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model, height: 900);
            harness.Render();

            var dropdown = harness.Grid.GetEditor(PropertyPath.Root.AppendName("Mode")) as DropdownEditor;
            Assert.NotNull(dropdown);
            harness.Click(dropdown!.Bounds.Left + 20f, dropdown.Bounds.MidY - harness.Grid.ScrollOffset);
            harness.Render();
            Assert.True(harness.Events.Popups.IsOpen, "取证前提：点枚举值格开出下拉");

            harness.Events.OnKeyDown(new KeyInfo(KeyAction.Down));
            harness.Events.OnKeyDown(new KeyInfo(KeyAction.Down));
            Assert.True(model.Mode == Mode.Normal, "方向键只挪高亮，模型不动，实际 " + model.Mode);
            Assert.True(harness.Events.Popups.IsOpen);

            harness.Events.OnKeyDown(new KeyInfo(KeyAction.Enter));

            Assert.Equal(Mode.Precise, model.Mode);
            Assert.False(harness.Events.Popups.IsOpen);

            // Esc 路径：再开一层，挪高亮，Esc 收层不写。
            harness.Click(dropdown.Bounds.Left + 20f, dropdown.Bounds.MidY - harness.Grid.ScrollOffset);
            harness.Render();
            Assert.True(harness.Events.Popups.IsOpen);
            harness.Events.OnKeyDown(new KeyInfo(KeyAction.Up));
            harness.Events.OnKeyDown(new KeyInfo(KeyAction.Up));
            harness.Events.OnKeyDown(new KeyInfo(KeyAction.Escape));

            Assert.False(harness.Events.Popups.IsOpen);
            Assert.True(model.Mode == Mode.Precise, "Esc 不写值，实际 " + model.Mode);
        }

        /// <summary>字体模型：一个 FontSpec 属性。</summary>
        public sealed class FontModel
        {
            /// <summary>标题字体（族名带下拉候选，字号与样式不在下拉里）。</summary>
            [System.ComponentModel.DisplayName("标题字体")]
            [System.ComponentModel.Description("族名字段右缘有下拉按钮，候选是系统字体族。")]
            public FontSpec Caption { get; set; } = new FontSpec("Arial", 14, false, false);
        }
    }
}
