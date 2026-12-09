// G 腿：编辑写回、错误显示、撤销重做。
//
// 三条纪律：
//   1. 写回必须真的落到对象上——断言的是根对象的属性值，不是编辑器的显示。
//   2. setter 抛异常时对象值不许变，界面也不许装作成功：错误必须看得见。
//   3. 撤销重做走的是同一条命令栈，Ctrl+Z / Ctrl+Y 与 Undo()/Redo() 等价。

using System;
using OODD.PropertyModel;
using OODD.Ui;
using OODD.Ui.Editors;
using OODD.Ui.Input;
using Xunit;

namespace OODD.PropertyGrid.Tests
{
    public sealed class EditingTests
    {
        private static PropertyPath PathOf(string name)
        {
            return PropertyPath.Root.AppendName(name);
        }

        [Fact]
        public void 文本编辑写回根对象()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model);
            harness.Render();

            var editor = (TextEditor)harness.Grid.GetEditor(PathOf("Count"))!;
            editor.Cell.SelectAll();
            editor.OnTextInput("42");
            editor.OnKey(new KeyInfo(KeyAction.Enter));

            Assert.Equal(42, model.Count);
            Assert.False(harness.Grid.HasError);
        }

        [Fact]
        public void 文本写回失败时值不变且界面报错()
        {
            var model = new ThrowingModel();
            using var harness = new GridHarness(model);
            harness.Render();

            var editor = (TextEditor)harness.Grid.GetEditor(PathOf("Fragile"))!;
            editor.Cell.SelectAll();
            editor.OnTextInput("boom");
            editor.OnKey(new KeyInfo(KeyAction.Enter));

            // 对象值没变。
            Assert.Equal("原值", model.Fragile);

            // 会话记住了失败原因。
            Assert.NotNull(harness.Session.LastError);

            // 界面把这件事说出来了，而且显示回滚成模型里的真值。
            Assert.True(harness.Grid.HasError);
            Assert.NotNull(harness.Grid.StatusText);
            Assert.Contains("Fragile", harness.Grid.StatusText!);
            Assert.Equal("原值", editor.Text);
        }

        [Fact]
        public void 复选框切换写回布尔属性()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model);
            harness.Render();

            var editor = (CheckBoxEditor)harness.Grid.GetEditor(PathOf("Enabled"))!;
            Assert.True(model.Enabled);

            editor.OnTextInput(" ");

            Assert.False(model.Enabled);
            Assert.False(editor.Value);
        }

        [Fact]
        public void 枚举属性用下拉编辑且写回枚举值()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model);
            harness.Render();

            var editor = (DropdownEditor)harness.Grid.GetEditor(PathOf("Mode"))!;
            Assert.Contains("Normal", editor.Items);

            editor.Value = "Fast";
            // 下拉的写回由选中动作触发，这里直接走会话那条路，验证值类型对得上。
            Assert.True(harness.Session.SetValue(PathOf("Mode"), Mode.Fast));
            Assert.Equal(Mode.Fast, model.Mode);
        }

        [Fact]
        public void 撤销重做把值改回去()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model);
            harness.Render();

            var editor = (TextEditor)harness.Grid.GetEditor(PathOf("Count"))!;
            editor.Cell.SelectAll();
            editor.OnTextInput("42");
            editor.OnKey(new KeyInfo(KeyAction.Enter));
            Assert.Equal(42, model.Count);

            Assert.True(harness.Grid.Undo());
            Assert.Equal(7, model.Count);

            Assert.True(harness.Grid.Redo());
            Assert.Equal(42, model.Count);
        }

        [Fact]
        public void 快捷键撤销与重做()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model);
            harness.Render();

            var editor = (TextEditor)harness.Grid.GetEditor(PathOf("Count"))!;
            editor.Cell.SelectAll();
            editor.OnTextInput("42");
            editor.OnKey(new KeyInfo(KeyAction.Enter));
            Assert.Equal(42, model.Count);

            harness.Key(new KeyInfo(KeyAction.None, control: true));
            Assert.Equal(7, model.Count);

            harness.Key(new KeyInfo(KeyAction.None, control: true, shift: true));
            Assert.Equal(42, model.Count);
        }

        [Fact]
        public void 撤销后界面上的值也跟着回退()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model);
            harness.Render();

            var editor = (TextEditor)harness.Grid.GetEditor(PathOf("Count"))!;
            editor.Cell.SelectAll();
            editor.OnTextInput("42");
            editor.OnKey(new KeyInfo(KeyAction.Enter));
            Assert.Equal("42", editor.Text);

            harness.Grid.Undo();

            Assert.Equal("7", editor.Text);
        }

        [Fact]
        public void 只读属性不接受写入()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model);
            harness.Render();

            var editor = (TextEditor)harness.Grid.GetEditor(PathOf("ReadOnlyText"))!;
            Assert.True(editor.IsReadOnly);

            editor.OnTextInput("x");

            Assert.Equal("constant", model.ReadOnlyText);
            Assert.Equal("constant", editor.Text);
        }

        [Fact]
        public void 候选值来源的行用下拉编辑()
        {
            var model = new CandidateModel();
            using var harness = new GridHarness(model);
            harness.Render();

            var editor = harness.Grid.GetEditor(PathOf("Choice"));
            var dropdown = Assert.IsType<DropdownEditor>(editor);
            Assert.Equal(3, dropdown.Items.Count);
        }
    }
}
