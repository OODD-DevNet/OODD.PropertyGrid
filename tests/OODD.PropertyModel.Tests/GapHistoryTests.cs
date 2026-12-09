using System;
using System.Collections.Generic;
using Xunit;

namespace OODD.PropertyModel.Tests
{
    /// <summary>
    /// 验收领域四：撤销重做（文档 6.1 公理 5）。
    /// 一切写回都产出命令，撤销栈因此是免费的。
    /// </summary>
    public sealed class GapHistoryTests
    {
        [Fact]
        public void 一次写入进一条命令撤销后可重做()
        {
            var root = new GapHistoryRoot();
            var session = new PropertyModelSession(root);
            PropertyPath text = PropertyPath.Root.AppendName("Text");

            Assert.False(session.History.CanUndo);
            Assert.Equal(0, session.History.UndoCount);

            Assert.True(session.SetValue(text, "新值"));
            Assert.Equal("新值", root.Text);
            Assert.Equal(1, session.History.UndoCount);
            Assert.Equal(0, session.History.RedoCount);

            // 撤销：值还原，命令从撤销栈挪到重做栈。
            Assert.True(session.Undo());
            Assert.Equal(string.Empty, root.Text);
            Assert.Equal(0, session.History.UndoCount);
            Assert.Equal(1, session.History.RedoCount);

            // 重做：值再次变成新值。
            Assert.True(session.Redo());
            Assert.Equal("新值", root.Text);
            Assert.Equal(1, session.History.UndoCount);
            Assert.Equal(0, session.History.RedoCount);
        }

        [Fact]
        public void 撤销之后的新写入清空重做栈()
        {
            var root = new GapHistoryRoot();
            var session = new PropertyModelSession(root);
            PropertyPath text = PropertyPath.Root.AppendName("Text");

            Assert.True(session.SetValue(text, "第一次"));
            Assert.True(session.Undo());
            Assert.Equal(1, session.History.RedoCount);
            Assert.True(session.History.CanRedo);

            // 撤销之后又写了一次：重做栈必须被清掉，否则重做会写出过期状态。
            Assert.True(session.SetValue(text, "第二次"));
            Assert.Equal(1, session.History.UndoCount);
            Assert.Equal(0, session.History.RedoCount);
            Assert.False(session.History.CanRedo);

            Assert.True(session.Undo());
            Assert.Equal(string.Empty, root.Text);
        }

        [Fact]
        public void 多对象一次编辑合成一条批量命令()
        {
            var left = new GapHistoryRoot();
            var right = new GapHistoryRoot();
            var session = new PropertyModelSession(new object[] { left, right });
            PropertyPath text = PropertyPath.Root.AppendName("Text");

            Assert.True(session.SetValue(text, "批量"));
            Assert.Equal("批量", left.Text);
            Assert.Equal("批量", right.Text);

            // 一次编辑只进一条命令。
            Assert.Equal(1, session.History.UndoCount);
            var batch = Assert.IsType<CompositeCommand>(session.History.PeekUndo);

            // 现场量取：批量命令里的子命令数等于对象个数。
            Assert.Equal(session.Selection.Count, batch.Count);

            // 撤销一次，所有对象一起还原。
            Assert.True(session.Undo());
            Assert.Equal(string.Empty, left.Text);
            Assert.Equal(string.Empty, right.Text);
            Assert.Equal(0, session.History.UndoCount);
        }

        [Fact]
        public void 插入与删除各自入栈且可逆()
        {
            // 插入。
            var insertRoot = new GapHistoryRoot();
            var insertSession = new PropertyModelSession(insertRoot);
            PropertyPath names = PropertyPath.Root.AppendName("Names");

            Assert.True(insertSession.Insert(names, 1, "插入"));
            Assert.Equal(3, insertRoot.Names.Count);
            Assert.Equal("插入", insertRoot.Names[1]);
            Assert.Equal(1, insertSession.History.UndoCount);

            Assert.True(insertSession.Undo());
            Assert.Equal(2, insertRoot.Names.Count);
            Assert.Equal(0, insertSession.History.UndoCount);
            Assert.Equal(1, insertSession.History.RedoCount);

            // 删除。
            var removeRoot = new GapHistoryRoot();
            var removeSession = new PropertyModelSession(removeRoot);

            Assert.True(removeSession.RemoveAt(names, 0));
            Assert.Single(removeRoot.Names);
            Assert.Equal("b", removeRoot.Names[0]);
            Assert.Equal(1, removeSession.History.UndoCount);

            Assert.True(removeSession.Undo());
            Assert.Equal(2, removeRoot.Names.Count);
            Assert.Equal("a", removeRoot.Names[0]);
            Assert.Equal("b", removeRoot.Names[1]);
        }

        [Fact]
        public void 改长与移序各自入栈且可逆()
        {
            // 改长。
            var resizeRoot = new GapHistoryRoot();
            var resizeSession = new PropertyModelSession(resizeRoot);
            PropertyPath numbers = PropertyPath.Root.AppendName("Numbers");
            int[] original = resizeRoot.Numbers;

            Assert.True(resizeSession.Resize(numbers, 5));
            Assert.Equal(5, resizeRoot.Numbers.Length);
            Assert.Equal(1, resizeSession.History.UndoCount);

            Assert.True(resizeSession.Undo());
            Assert.Equal(3, resizeRoot.Numbers.Length);
            Assert.Same(original, resizeRoot.Numbers);

            // 移序。
            var moveRoot = new GapHistoryRoot();
            var moveSession = new PropertyModelSession(moveRoot);
            PropertyPath items = PropertyPath.Root.AppendName("Items");

            Assert.True(moveSession.Move(items, 0, 1));
            Assert.Equal("y", moveRoot.Items[0]);
            Assert.Equal("x", moveRoot.Items[1]);
            Assert.Equal(1, moveSession.History.UndoCount);

            Assert.True(moveSession.Undo());
            Assert.Equal("x", moveRoot.Items[0]);
            Assert.Equal("y", moveRoot.Items[1]);
        }

        [Fact]
        public void 没有可撤销命令时撤销返回false且不改变任何值()
        {
            var root = new GapHistoryRoot { Text = "原值" };
            var session = new PropertyModelSession(root);

            Assert.False(session.History.CanUndo);
            Assert.False(session.Undo());
            Assert.Equal("原值", root.Text);
            Assert.Equal(0, session.History.UndoCount);
            Assert.Equal(0, session.History.RedoCount);

            Assert.False(session.History.CanRedo);
            Assert.False(session.Redo());
            Assert.Equal("原值", root.Text);
            Assert.Equal(0, session.History.UndoCount);
            Assert.Equal(0, session.History.RedoCount);
        }

        [Fact]
        public void 失败写入不进撤销栈()
        {
            var root = new GapHistoryRoot();
            var session = new PropertyModelSession(root);
            PropertyPath missing = PropertyPath.Root.AppendName("没有这个属性");

            Assert.False(session.SetValue(missing, "x"));
            Assert.Equal(0, session.History.UndoCount);
            Assert.NotNull(session.LastError);
        }
    }
}
