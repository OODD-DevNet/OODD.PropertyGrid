// G 腿：编辑焦点转移。
//
// 网格内的焦点自始至终在网格上（编辑器 Focusable=false），编辑器自己的失焦回调
// 永远不会因为"点了另一格 / 方向键移到另一行"而触发。所以"换行即失焦"必须由
// 网格替它收——不收的表现：点过几格就叠几层插入符与焦点框（真机截图实锤），
// 键盘正文还在往看不见的旧格子里打。
//
// 三条用例分别钉住三条换行路：点另一格、点到非编辑行、方向键换行。

using System;
using OODD.Ui;
using OODD.Ui.Editors;
using OODD.Ui.Input;
using Xunit;

namespace OODD.PropertyGrid.Tests
{
    public sealed class FocusTransferTests
    {
        private static int IndexOfDisplayName(GridHarness harness, string displayName)
        {
            for (int i = 0; i < harness.Grid.Rows.Count; i++)
            {
                if (!harness.Grid.Rows[i].IsGroupHeader && harness.Grid.Rows[i].DisplayName == displayName) return i;
            }

            return -1;
        }

        private static void ClickRow(GridHarness harness, int rowIndex)
        {
            PropertyGridRowWidget? row = harness.Grid.RowWidgetAt(rowIndex);
            Assert.NotNull(row);
            harness.Click(row!.Bounds.MidX, row.Bounds.MidY);
            harness.Render();
        }

        [Fact]
        public void 编辑甲格时点乙格_甲格失焦提交_乙格接手编辑()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model);
            harness.Render();

            int countIndex = IndexOfDisplayName(harness, "数量");
            harness.Grid.ActiveRowIndex = countIndex;
            harness.Render();
            harness.Key(new KeyInfo(KeyAction.Enter));
            var countEditor = (TextEditor)harness.Grid.GetEditor(countIndex)!;
            countEditor.Cell.SelectAll();
            harness.Type("99");
            Assert.True(countEditor.IsEditing, "取证前提：甲格已在编辑态");

            // 点另一个文本格：甲格必须失焦（提交，不是取消），乙格接手
            int nameIndex = IndexOfDisplayName(harness, "名称");
            ClickRow(harness, nameIndex);

            Assert.False(countEditor.IsEditing, "点走之后甲格必须退出编辑态——这是真机上满屏光标的根");
            Assert.Equal(99, model.Count);
            Assert.True(harness.Grid.IsEditing, "乙格应接手编辑");

            var nameEditor = (TextEditor)harness.Grid.GetEditor(nameIndex)!;
            Assert.True(nameEditor.IsEditing);
        }

        [Fact]
        public void 编辑甲格点到非编辑行_甲格退出且键盘不再打进旧格()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model);
            harness.Render();

            int countIndex = IndexOfDisplayName(harness, "数量");
            harness.Grid.ActiveRowIndex = countIndex;
            harness.Render();
            harness.Key(new KeyInfo(KeyAction.Enter));
            var countEditor = (TextEditor)harness.Grid.GetEditor(countIndex)!;
            countEditor.Cell.SelectAll();
            harness.Type("55");

            // 点到复选行：旧格退出并提交
            int enabledIndex = IndexOfDisplayName(harness, "启用");
            ClickRow(harness, enabledIndex);

            Assert.False(countEditor.IsEditing);
            Assert.Equal(55, model.Count);
            Assert.False(harness.Grid.IsEditing, "复选行没有编辑态，网格不该认领任何编辑行");

            // 键盘正文不许再落进看不见的旧格
            harness.Type("x");
            Assert.Equal("55", countEditor.Text);
        }

        [Fact]
        public void 编辑中按方向键换行_旧格失焦提交()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model);
            harness.Render();

            // 用文本格：数值格在编辑态消费 ↑↓ 做步进（设计如此），不换行；
            // 文本格不消费方向键，键落到行导航上——"编辑中移走"必须同样失焦提交。
            int nameIndex = IndexOfDisplayName(harness, "名称");
            harness.Grid.ActiveRowIndex = nameIndex;
            harness.Render();
            harness.Key(new KeyInfo(KeyAction.Enter));
            var nameEditor = (TextEditor)harness.Grid.GetEditor(nameIndex)!;
            nameEditor.Cell.SelectAll();
            harness.Type("hello");
            Assert.True(nameEditor.IsEditing);

            harness.Key(new KeyInfo(KeyAction.Down));
            harness.Render();

            Assert.False(nameEditor.IsEditing, "键盘换行后旧格必须退出编辑态");
            Assert.Equal("hello", model.Name);
            Assert.NotEqual(nameIndex, harness.Grid.ActiveRowIndex);
        }
    }
}
