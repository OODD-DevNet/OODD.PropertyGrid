// 真机缺陷「多个文本框同时获取焦点」的复现与回归。
//
// 0.19 修的是值格↔值格（SetActiveRow 提交旧格）。但网格里编辑态是三套互不知情的状态机：
// 值格走 _editingRow、搜索框走 _searchPaneActive + 自己的 _editing、字典键名框走 _keyEditor。
// 编辑器一律 Focusable=false，UiRoot 的单焦点永远落在网格上，管不到任何一个 _editing；
// 而光标门控只看各控件自己的 _editing —— 于是两套同时为真就是屏幕上两个插入符。
//
// 本组用例不盯某一条路径，而是遍历整棵控件树数 IsEditing，钉住「至多一个编辑态」这个不变量。
// 每条机制用例都配正对照；收口时还要实测「摘掉收口机制必 FAIL」。

using System.Collections.Generic;
using OODD.Ui.Core;
using OODD.Ui.Editors;
using SkiaSharp;
using Xunit;

namespace OODD.PropertyGrid.Tests
{
    /// <summary>网格内编辑态唯一性。</summary>
    public sealed class EditingSingularityTests
    {
        private static int EditingCount(GridHarness harness)
        {
            var editors = new List<IUiInlineEditor>();
            Collect(harness.Grid, editors);
            int count = 0;
            for (int i = 0; i < editors.Count; i++)
            {
                if (editors[i].IsEditing) count++;
            }

            return count;
        }

        private static void Collect(UiWidget node, List<IUiInlineEditor> into)
        {
            var inline = node as IUiInlineEditor;
            if (inline != null) into.Add(inline);
            foreach (UiWidget child in node.Children) Collect(child, into);
        }

        private static int RowOf(GridHarness harness, string displayName)
        {
            for (int i = 0; i < harness.Grid.Rows.Count; i++)
            {
                if (!harness.Grid.Rows[i].IsGroupHeader && harness.Grid.Rows[i].DisplayName == displayName) return i;
            }

            return -1;
        }

        private static void ClickValue(GridHarness harness, int row)
        {
            var widget = harness.Grid.RowWidgetAt(row);
            Assert.NotNull(widget);
            var editor = widget!.Editor;
            Assert.NotNull(editor);
            SKRect rect = editor!.Bounds;
            harness.Click(rect.Right - 1f, rect.MidY - harness.Grid.ScrollOffset);
            harness.Render();
        }

        private static void ClickSearch(GridHarness harness)
        {
            SKRect rect = harness.Grid.SearchEditor.Bounds;
            harness.Click(rect.MidX, rect.MidY);
            harness.Render();
        }

        [Fact]
        public void 编辑值格后点搜索框_只剩一个编辑态且旧值已提交()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model, height: 900);
            harness.Render();

            int row = RowOf(harness, "名称");
            Assert.True(row >= 0, "名称行没投影出来，这条用例没有区分度");
            ClickValue(harness, row);
            var editor = (TextEditor)harness.Grid.GetEditor(row)!;
            Assert.True(editor.IsEditing, "取证前提：值格已在编辑态");
            editor.Cell.SelectAll();
            harness.Type("abc");

            ClickSearch(harness);

            Assert.True(harness.Grid.SearchEditor.IsEditing, "取证前提：搜索框接手编辑");
            Assert.False(editor.IsEditing, "点搜索框后旧值格必须退出编辑态");
            Assert.Equal("abc", model.Name);
            Assert.True(EditingCount(harness) <= 1, "整棵控件树里至多一个编辑态");
        }

        [Fact]
        public void 编辑搜索框后点值格_搜索框退出编辑态()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model, height: 900);
            harness.Render();

            int row = RowOf(harness, "名称");
            Assert.True(row >= 0);
            ClickSearch(harness);
            Assert.True(harness.Grid.SearchEditor.IsEditing, "取证前提：搜索框已在编辑态");

            ClickValue(harness, row);

            Assert.False(harness.Grid.SearchEditor.IsEditing, "点回值格后搜索框不能留着第二个插入符");
            Assert.True(EditingCount(harness) <= 1, "整棵控件树里至多一个编辑态");
        }

        [Fact]
        public void 搜索框与值格反复切换_编辑态不累积()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model, height: 900);
            harness.Render();

            int row = RowOf(harness, "名称");
            Assert.True(row >= 0);
            for (int i = 0; i < 3; i++)
            {
                ClickSearch(harness);
                ClickValue(harness, row);
                Assert.True(EditingCount(harness) <= 1,
                    "第 " + (i + 1) + " 轮切换后出现了多个编辑态");
            }
        }

        [Fact]
        public void 值格之间切换_仍然只有一个编辑态_正对照()
        {
            // 0.19 已修好的路径必须照绿：这次收口不能把它改坏。
            var model = new SampleModel();
            using var harness = new GridHarness(model, height: 900);
            harness.Render();

            int name = RowOf(harness, "名称");
            int count = RowOf(harness, "数量");
            Assert.True(name >= 0 && count >= 0);

            ClickValue(harness, name);
            ClickValue(harness, count);

            Assert.True(EditingCount(harness) <= 1);
            Assert.True(harness.Grid.IsEditing, "取证前提：新值格确实接手了编辑");
        }
    }
}
