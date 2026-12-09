// 千分位分组接到网格上的端到端验收（第二十一批）。
//
// 这一腿验的是"整条管线"：特性 → 描述符 → 编辑器开关 → 显示分组 → 带逗号输入 →
// 分组写回 → 转换器剥逗号 → 模型里真的是新值。编辑器自身的显示/步进语义在
// OODD.Ui.Tests 里验，描述符透传在 OODD.PropertyModel.Tests 里验，这里只钉接线。
//
// 区分度：写回文本与屏幕同源（都是 "2,345,678"）。转换器若不剥组分隔符，
// int 的 Convert.ChangeType 不认逗号，模型会停在旧值——端到端那条立刻炸。

using System;
using System.ComponentModel;
using SkiaSharp;
using Xunit;
using OODD.PropertyModel;
using OODD.PropertyGrid.Editors;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Editors;
using OODD.Ui.Input;

namespace OODD.PropertyGrid.Tests
{
    /// <summary>千分位分组的网格接线验收用例。</summary>
    public sealed class ThousandsSeparatorIntegrationTests
    {
        /// <summary>带分组与不带分组的数值属性各一，外加一个浮点分组属性。</summary>
        public sealed class GroupedModel
        {
            /// <summary>字节数（整数，开分组）。</summary>
            [DisplayName("字节数")]
            [ThousandsSeparator]
            public int Bytes { get; set; } = 1234567;

            /// <summary>普通数（整数，没标特性，当负对照）。</summary>
            [DisplayName("普通数")]
            public int Plain { get; set; } = 1234567;

            /// <summary>金额（浮点，开分组）。</summary>
            [DisplayName("金额")]
            [ThousandsSeparator]
            public double Amount { get; set; } = 1234567.5;
        }

        private static int IndexOfDisplayName(GridHarness harness, string displayName)
        {
            for (int i = 0; i < harness.Grid.Rows.Count; i++)
            {
                if (!harness.Grid.Rows[i].IsGroupHeader && harness.Grid.Rows[i].DisplayName == displayName) return i;
            }

            return -1;
        }

        /// <summary>点某一行的值格（内容坐标换算到表面坐标再点）。</summary>
        private static void ClickValueCell(GridHarness harness, int rowIndex)
        {
            PropertyGridRowWidget? widget = harness.Grid.RowWidgetAt(rowIndex);
            Assert.NotNull(widget);
            UiWidget? editor = widget!.Editor;
            Assert.NotNull(editor);

            SKRect rect = editor!.Bounds;
            float offset = harness.Grid.ScrollOffset;
            harness.Click(rect.Right - 1f, rect.Top + rect.Height * 0.5f - offset);
        }

        /// <summary>选中某一行的值格并进入编辑态，缓冲区全选。</summary>
        private static TextEditor BeginReplace(GridHarness harness, int rowIndex)
        {
            ClickValueCell(harness, rowIndex);
            var editor = harness.Grid.GetEditor(rowIndex) as TextEditor;
            Assert.NotNull(editor);
            editor!.Cell.SelectAll();
            return editor;
        }

        [Fact]
        public void 千分位特性透到编辑器_没标的默认关()
        {
            using var harness = new GridHarness(new GroupedModel());
            harness.Render();

            int bytes = IndexOfDisplayName(harness, "字节数");
            int plain = IndexOfDisplayName(harness, "普通数");
            Assert.True(bytes >= 0);
            Assert.True(plain >= 0);

            var grouped = harness.Grid.RowWidgetAt(bytes)!.Editor as NumericEditor;
            var ungrouped = harness.Grid.RowWidgetAt(plain)!.Editor as NumericEditor;
            Assert.NotNull(grouped);
            Assert.NotNull(ungrouped);

            Assert.True(grouped!.UseThousandsSeparators);
            // 负对照：同一模型里没标特性的数值属性，开关必须是关——
            // 接线若是"一律开"，这条立刻炸。
            Assert.False(ungrouped!.UseThousandsSeparators);
        }

        [Fact]
        public void 网格上显示按千分位分组_没标的原样()
        {
            using var harness = new GridHarness(new GroupedModel());
            harness.Render();

            int bytes = IndexOfDisplayName(harness, "字节数");
            int plain = IndexOfDisplayName(harness, "普通数");
            int amount = IndexOfDisplayName(harness, "金额");
            Assert.True(bytes >= 0 && plain >= 0 && amount >= 0);

            var bytesEditor = harness.Grid.GetEditor(bytes) as TextEditor;
            var plainEditor = harness.Grid.GetEditor(plain) as TextEditor;
            var amountEditor = harness.Grid.GetEditor(amount) as TextEditor;
            Assert.NotNull(bytesEditor);
            Assert.NotNull(plainEditor);
            Assert.NotNull(amountEditor);

            // 同一个数值 1234567：标了的分组、没标的原样——区分度就在这对对照上。
            Assert.Equal("1,234,567", bytesEditor!.Text);
            Assert.Equal("1234567", plainEditor!.Text);
            Assert.Equal("1,234,567.5", amountEditor!.Text);
        }

        [Fact]
        public void 带逗号的输入端到端写回成数值()
        {
            var model = new GroupedModel();
            using var harness = new GridHarness(model);
            harness.Render();

            int bytes = IndexOfDisplayName(harness, "字节数");
            Assert.True(bytes >= 0);

            TextEditor editor = BeginReplace(harness, bytes);
            harness.Type("2,345,678");
            harness.Key(new KeyInfo(KeyAction.Enter));

            // 区分度：写回文本是带分组的 "2,345,678"，转换器不剥逗号就翻不成 int，
            // 模型会停在旧值 1234567——这条立刻炸。
            Assert.Equal(2345678, model.Bytes);
            Assert.Equal("2,345,678", editor.Text);
        }

        [Fact]
        public void 浮点属性分组写回端到端()
        {
            var model = new GroupedModel();
            using var harness = new GridHarness(model);
            harness.Render();

            int amount = IndexOfDisplayName(harness, "金额");
            Assert.True(amount >= 0);

            TextEditor editor = BeginReplace(harness, amount);
            harness.Type("2,345,678.5");
            harness.Key(new KeyInfo(KeyAction.Enter));

            Assert.Equal(2345678.5, model.Amount);
            Assert.Equal("2,345,678.5", editor.Text);
        }

        [Fact]
        public void 网格上步进也分组并写回()
        {
            var model = new GroupedModel();
            using var harness = new GridHarness(model);
            harness.Render();

            int bytes = IndexOfDisplayName(harness, "字节数");
            Assert.True(bytes >= 0);

            TextEditor editor = BeginReplace(harness, bytes);
            harness.Key(new KeyInfo(KeyAction.Up));

            // 步进即改即见：1234567 加一步到 1234568，屏幕与模型都是分组后的新值。
            Assert.Equal(1234568, model.Bytes);
            Assert.Equal("1,234,568", editor.Text);
        }
    }
}