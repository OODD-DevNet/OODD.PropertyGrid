// G 腿：键盘全流程。
//
// 三条纪律：
//   1. 键盘动作走的是归一化输入通道（宿主把各平台的键翻译成 KeyAction），
//      所以用例调的是 Root.OnKeyDown / Root.OnTextInput，不是某个框架的按键对象。
//   2. 空格在归一化输入里没有独立动作（它是可打印字符），走字符输入那条路；
//      用例必须按这个口径发，否则测的是一条不存在的通道。
//   3. 断言的是"用户能走到的结果"：选中行变了、编辑态进出、值真的写回了。

using System;
using System.Collections.Generic;
using System.Drawing;
using SkiaSharp;
using OODD.PropertyModel;
using OODD.Ui;
using OODD.Ui.Editors;
using OODD.Ui.Input;
using Xunit;

namespace OODD.PropertyGrid.Tests
{
    public sealed class KeyboardTests
    {
        private static PropertyPath PathOf(string name)
        {
            return PropertyPath.Root.AppendName(name);
        }

        private static int IndexOfDisplayName(GridHarness harness, string displayName)
        {
            for (int i = 0; i < harness.Grid.Rows.Count; i++)
            {
                if (!harness.Grid.Rows[i].IsGroupHeader && harness.Grid.Rows[i].DisplayName == displayName) return i;
            }

            return -1;
        }

        [Fact]
        public void 上下键移动选中行()
        {
            using var harness = new GridHarness(new SampleModel());
            harness.Render();

            Assert.Equal(-1, harness.Grid.ActiveRowIndex);

            harness.Key(new KeyInfo(KeyAction.Down));
            Assert.Equal(0, harness.Grid.ActiveRowIndex);

            harness.Key(new KeyInfo(KeyAction.Down));
            Assert.Equal(1, harness.Grid.ActiveRowIndex);

            harness.Key(new KeyInfo(KeyAction.Up));
            Assert.Equal(0, harness.Grid.ActiveRowIndex);
        }

        [Fact]
        public void Home与End跳到首末行()
        {
            using var harness = new GridHarness(new SampleModel());
            harness.Render();

            harness.Key(new KeyInfo(KeyAction.End));
            Assert.Equal(harness.Grid.Rows.Count - 1, harness.Grid.ActiveRowIndex);

            harness.Key(new KeyInfo(KeyAction.Home));
            Assert.Equal(0, harness.Grid.ActiveRowIndex);
        }

        [Fact]
        public void 上下键走到头就停住()
        {
            using var harness = new GridHarness(new SampleModel());
            harness.Render();

            int last = harness.Grid.Rows.Count - 1;

            // 还没有选中行时按下键：从最上面那格开始。
            harness.Key(new KeyInfo(KeyAction.Up));
            Assert.Equal(last, harness.Grid.ActiveRowIndex);

            // 已经在最后一行：往下走不动。
            harness.Key(new KeyInfo(KeyAction.Down));
            Assert.Equal(last, harness.Grid.ActiveRowIndex);

            harness.Key(new KeyInfo(KeyAction.Up));
            Assert.Equal(last - 1, harness.Grid.ActiveRowIndex);
        }

        [Fact]
        public void Enter进入编辑态()
        {
            using var harness = new GridHarness(new SampleModel());
            harness.Render();

            int index = IndexOfDisplayName(harness, "数量");
            harness.Grid.ActiveRowIndex = index;
            harness.Render();

            harness.Key(new KeyInfo(KeyAction.Enter));

            Assert.True(harness.Grid.IsEditing);
            var editor = (TextEditor)harness.Grid.GetEditor(index)!;
            Assert.True(editor.IsEditing);
        }

        [Fact]
        public void 编辑中输入并回车写回根对象()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model);
            harness.Render();

            int index = IndexOfDisplayName(harness, "数量");
            harness.Grid.ActiveRowIndex = index;
            harness.Render();

            harness.Key(new KeyInfo(KeyAction.Enter));
            var editor = (TextEditor)harness.Grid.GetEditor(index)!;
            editor.Cell.SelectAll();

            harness.Type("42");
            harness.Key(new KeyInfo(KeyAction.Enter));

            Assert.Equal(42, model.Count);
            Assert.False(harness.Grid.IsEditing);
        }

        [Fact]
        public void Esc退出编辑并把缓冲区回滚()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model);
            harness.Render();

            int index = IndexOfDisplayName(harness, "数量");
            harness.Grid.ActiveRowIndex = index;
            harness.Render();

            harness.Key(new KeyInfo(KeyAction.Enter));
            var editor = (TextEditor)harness.Grid.GetEditor(index)!;
            editor.Cell.SelectAll();
            harness.Type("42");

            harness.Key(new KeyInfo(KeyAction.Escape));

            Assert.False(harness.Grid.IsEditing);
            Assert.Equal(7, model.Count);
            Assert.Equal("7", editor.Text);
        }

        [Fact]
        public void 空格切换选中行的复选框()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model);
            harness.Render();

            int index = IndexOfDisplayName(harness, "启用");
            harness.Grid.ActiveRowIndex = index;
            harness.Render();

            Assert.True(model.Enabled);

            harness.Type(" ");

            Assert.False(model.Enabled);

            harness.Type(" ");

            Assert.True(model.Enabled);
        }

        [Fact]
        public void 空格不会写进文本格()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model);
            harness.Render();

            int index = IndexOfDisplayName(harness, "名称");
            harness.Grid.ActiveRowIndex = index;
            harness.Render();

            harness.Type(" ");

            Assert.Equal("sample", model.Name);
        }

        [Fact]
        public void Tab在可编辑的格之间移动()
        {
            using var harness = new GridHarness(new SampleModel());
            harness.Render();

            harness.Grid.ActiveRowIndex = 0;
            harness.Render();

            harness.Key(new KeyInfo(KeyAction.Tab));
            int second = harness.Grid.ActiveRowIndex;
            Assert.True(second > 0, "Tab 该往下走一格");
            Assert.True(GridRows.IsEditable(harness, second), "Tab 停下的必须是可编辑的格");

            harness.Key(new KeyInfo(KeyAction.Tab));
            int third = harness.Grid.ActiveRowIndex;
            Assert.True(third > second, "Tab 该继续往下走");
            Assert.True(GridRows.IsEditable(harness, third));
        }

        [Fact]
        public void Shift加Tab往回走()
        {
            using var harness = new GridHarness(new SampleModel());
            harness.Render();

            harness.Grid.ActiveRowIndex = 0;
            harness.Render();

            harness.Key(new KeyInfo(KeyAction.Tab));
            int second = harness.Grid.ActiveRowIndex;

            harness.Key(new KeyInfo(KeyAction.Tab, shift: true));
            Assert.Equal(0, harness.Grid.ActiveRowIndex);
            Assert.True(second > 0);
        }

        [Fact]
        public void Tab跳过只读与复杂值的格()
        {
            using var harness = new GridHarness(new SampleModel());
            harness.Render();

            // "只读"（只读字符串）与"子对象"（复杂对象）都不可编辑。
            int readOnly = IndexOfDisplayName(harness, "只读");
            int complex = IndexOfDisplayName(harness, "子对象");
            Assert.True(readOnly > 0);
            Assert.True(complex > 0);

            harness.Grid.ActiveRowIndex = readOnly - 1;
            harness.Render();

            harness.Key(new KeyInfo(KeyAction.Tab));

            int landed = harness.Grid.ActiveRowIndex;
            Assert.NotEqual(readOnly, landed);
            Assert.NotEqual(complex, landed);
            Assert.True(GridRows.IsEditable(harness, landed));
        }

        [Fact]
        public void 键盘也能走到最后一行()
        {
            using var harness = new GridHarness(new SampleModel());
            harness.Render();

            harness.Key(new KeyInfo(KeyAction.End));
            harness.Render();

            PropertyGridRowWidget? widget = harness.Grid.RowWidgetAt(harness.Grid.ActiveRowIndex);
            Assert.NotNull(widget);
            Assert.NotNull(widget!.Editor);
        }

        [Fact]
        public void Ctrl加左右键调整标签列宽_裸左右键不碰列宽()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model);
            harness.Render();

            float start = harness.Grid.Options.LabelColumnWidth;   // 现场量取

            // Ctrl+→：标签列变宽——分隔条 HandleKey 一直只有测试在调，
            // 这条用例把"网格 OnKey → 分隔条"这条路接上并钉住。
            harness.Key(new KeyInfo(KeyAction.Right, control: true));
            float widened = harness.Grid.Options.LabelColumnWidth;
            Assert.True(widened > start, "Ctrl+→ 应把标签列调宽，实测 " + start + "→" + widened);

            // Ctrl+←：收回来
            harness.Key(new KeyInfo(KeyAction.Left, control: true));
            float back = harness.Grid.Options.LabelColumnWidth;
            Assert.True(back < widened, "Ctrl+← 应把标签列收窄，实测 " + widened + "→" + back);

            // 反证：裸 → 是行导航（展开/收起），列宽必须原封不动——
            // 少了这条，"接上分隔条"和"行导航"的边界就没人看着。
            harness.Key(new KeyInfo(KeyAction.Right));
            Assert.Equal(back, harness.Grid.Options.LabelColumnWidth);
        }
    }

    /// <summary>从投影上判断某一行可不可编辑（与网格内部同一条判据）。</summary>
    internal static class GridRows
    {
        internal static bool IsEditable(GridHarness harness, int index)
        {
            if (index < 0 || index >= harness.Grid.Rows.Count) return false;
            PropertyRow row = harness.Grid.Rows[index];
            if (row.IsGroupHeader) return false;
            PropertyDescriptor? descriptor = row.Node.Descriptor;
            if (descriptor != null && descriptor.IsReadOnly) return false;

            Type? type = descriptor != null ? descriptor.ValueType : row.Value?.GetType();
            if (type == null) return false;
            Type? underlying = Nullable.GetUnderlyingType(type);
            if (underlying != null) type = underlying;
            if (type.IsEnum || type == typeof(string)) return true;
            if (type == typeof(decimal) || type == typeof(DateTime) || type == typeof(DateTimeOffset)
                || type == typeof(TimeSpan) || type == typeof(Guid) || type == typeof(Uri))
            {
                return true;
            }

            // 颜色与几何值是标量：能写回去，只是要专门的编辑器。
            // 与网格本体的 IsSimpleValueType 同一套判据——两边不一样就会
            // 出现"Tab 跳过只读格"这样的测试与实际行为对不上。
            if (type == typeof(Color) || type == typeof(SKColor)
                || type == typeof(Point) || type == typeof(Size) || type == typeof(Rectangle)
                || type == typeof(PointF) || type == typeof(OODD.PropertyModel.IntRange)
                || type == typeof(OODD.PropertyModel.Vector2D)
                || type == typeof(OODD.PropertyModel.FontSpec))
            {
                return true;
            }

            return type.IsPrimitive;
        }
    }
}
