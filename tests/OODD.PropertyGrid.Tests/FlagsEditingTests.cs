// flags（位组合）枚举的端到端验收：网格 → 会话 → 根对象。
//
// 断言的是**根对象上的属性值**，不是编辑器的显示——
// 显示对了但没写回，是这一类缺陷最常见的藏身处。
//
// 每条都带负对照：
//   · 位运算 → 对照普通枚举仍然走下拉（没被 flags 分支误伤）；
//   · 组合值显示 → 对照组合值不是空白（Enum.GetName 对组合值返回 null）；
//   · 写回口径 → 对照显示文本与模型层的格式化口径一致。
//
// 被测的位组合枚举 Access 定义在 ConverterTests.cs 里（None/Read/Write/Exec），
// 成员下标按 Enum.GetNames 的顺序（按位值升序）：None(0) Read(1) Write(2) Exec(3)。

using System;
using OODD.PropertyModel;
using OODD.Ui;
using OODD.Ui.Editors;
using OODD.Ui.Input;
using Xunit;

namespace OODD.PropertyGrid.Tests
{
    /// <summary>flags 枚举的端到端验收用例。</summary>
    public sealed class FlagsEditingTests
    {
        private const int ReadIndex = 1;
        private const int WriteIndex = 2;
        private const int ExecIndex = 3;

        private static PropertyPath PathOf(string name)
        {
            return PropertyPath.Root.AppendName(name);
        }

        [Fact]
        public void flags属性用复选编辑器_普通枚举仍然用下拉()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model);
            harness.Render();

            var flags = harness.Grid.GetEditor(PathOf("Rights"));
            Assert.IsType<FlagsEnumEditor>(flags);

            // 负对照：普通枚举没有被 flags 分支误伤——下拉的语义是整值替换，
            // 用在 flags 上正是要修的那个缺陷。
            var dropdown = harness.Grid.GetEditor(PathOf("Mode"));
            Assert.IsType<DropdownEditor>(dropdown);
        }

        [Fact]
        public void 勾一位只加那一位_别的位原样保留()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model);
            harness.Render();

            var editor = (FlagsEnumEditor)harness.Grid.GetEditor(PathOf("Rights"))!;
            Assert.Equal(Access.Read | Access.Exec, model.Rights);

            // 勾上"写"。
            Assert.True(editor.Toggle(WriteIndex));

            // 断言的是根对象上的属性值。
            Assert.Equal(Access.Read | Access.Write | Access.Exec, model.Rights);
            Assert.False(harness.Grid.HasError);

            // 负对照：整值替换的写法会把值变成只有 Write，这一条必 FAIL。
            Assert.True(editor.IsChecked(ReadIndex));
            Assert.True(editor.IsChecked(ExecIndex));
        }

        [Fact]
        public void 取消勾选只去掉那一位()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model);
            harness.Render();

            var editor = (FlagsEnumEditor)harness.Grid.GetEditor(PathOf("Rights"))!;
            Assert.True(editor.Toggle(WriteIndex));   // 先加上"写"

            Assert.True(editor.Toggle(WriteIndex));   // 再取消"写"

            // 负对照：清零的写法会让 Read 与 Exec 一起没掉。
            Assert.Equal(Access.Read | Access.Exec, model.Rights);
        }

        [Fact]
        public void 组合值的显示不是空白()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model);
            harness.Render();

            var editor = (FlagsEnumEditor)harness.Grid.GetEditor(PathOf("Rights"))!;

            // 组合值不是任何已定义的成员名：Enum.GetName 对它返回 null，
            // 原来的实现落成空串——那一格看上去什么都没有。
            Assert.NotEqual(string.Empty, editor.DisplayText);
            Assert.Equal("Read, Exec", editor.DisplayText);

            // 显示口径必须与模型层一致（模型层走 IFormattable），
            // 否则复制出来的文本与格子里的显示对不上。
            Assert.Equal(PropertyValueConverter.Format(model.Rights), editor.DisplayText);
        }

        [Fact]
        public void 全不勾等于零()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model);
            harness.Render();

            var editor = (FlagsEnumEditor)harness.Grid.GetEditor(PathOf("Rights"))!;
            Assert.True(editor.Toggle(ReadIndex));
            Assert.True(editor.Toggle(ExecIndex));

            Assert.Equal((long)Access.None, editor.Bits);
            Assert.Equal((long)Access.None, (long)model.Rights);
        }

        [Fact]
        public void 写回失败时值不变且界面报错()
        {
            var model = new ThrowingFlagsModel();
            using var harness = new GridHarness(model);
            harness.Render();

            var editor = (FlagsEnumEditor)harness.Grid.GetEditor(PathOf("Rights"))!;

            Assert.True(editor.Toggle(WriteIndex));

            // 对象值没变。
            Assert.Equal(Access.Read, model.Rights);

            // 会话记住了失败原因，界面把这件事说出来了。
            Assert.NotNull(harness.Session.LastError);
            Assert.True(harness.Grid.HasError);

            // 显示回滚成模型里的真值：勾上去的那一位被撤掉了。
            Assert.Equal((long)Access.Read, editor.Bits);
        }
    }

    /// <summary>setter 会抛异常的 flags 模型。</summary>
    public sealed class ThrowingFlagsModel
    {
        /// <summary>setter 一定抛异常的位组合属性。</summary>
        public Access Rights
        {
            get { return _rights; }
            set { throw new InvalidOperationException("setter 拒绝了写入：" + value); }
        }

        private readonly Access _rights = Access.Read;
    }
}
