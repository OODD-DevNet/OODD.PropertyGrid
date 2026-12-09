using System;
using Xunit;

namespace OODD.PropertyModel.Tests
{
    /// <summary>验收用例八：setter 抛异常时状态不变，撤销栈不增长。</summary>
    public sealed class FailedWriteTests
    {
        [Fact]
        public void setter抛异常时值不变且撤销栈不增长()
        {
            var root = new FailingRoot();
            var session = new PropertyModelSession(root);
            PropertyPath rejected = PropertyPath.Root.AppendName("Rejected");

            string before = root.Rejected;
            int undoBefore = session.History.UndoCount;

            Assert.False(session.SetValue(rejected, "禁止"));

            Assert.Equal(before, root.Rejected);
            Assert.Equal(undoBefore, session.History.UndoCount);
            Assert.NotNull(session.LastError);
            Assert.Equal(rejected, session.LastError!.Path);
        }

        [Fact]
        public void 失败写入不留半截状态()
        {
            var root = new FailingRoot { HalfApplied = "原值" };
            var session = new PropertyModelSession(root);

            int undoBefore = session.History.UndoCount;

            // 这里的 setter 先赋值再抛异常，失败写入必须把已改的值退回去。
            Assert.False(session.SetValue(PropertyPath.Root.AppendName("HalfApplied"), FailingRoot.RejectAfterAssign));

            Assert.Equal("原值", root.HalfApplied);
            Assert.Equal(undoBefore, session.History.UndoCount);
        }

        [Fact]
        public void 多对象写入中有一个失败则整体回退()
        {
            var left = new FailingRoot(rejectForbidden: false);
            var right = new FailingRoot(rejectForbidden: true);
            var session = new PropertyModelSession(new object[] { left, right });
            PropertyPath rejected = PropertyPath.Root.AppendName("Rejected");

            int undoBefore = session.History.UndoCount;

            Assert.False(session.SetValue(rejected, "禁止"));

            // 左边已经写成功，右边失败，左边必须被退回去。
            Assert.Equal(string.Empty, left.Rejected);
            Assert.Equal(string.Empty, right.Rejected);
            Assert.Equal(undoBefore, session.History.UndoCount);
        }

        [Fact]
        public void 成功写入确实会增长撤销栈()
        {
            var root = new FailingRoot();
            var session = new PropertyModelSession(root);

            int undoBefore = session.History.UndoCount;
            Assert.True(session.SetValue(PropertyPath.Root.AppendName("Rejected"), "可以"));

            Assert.Equal(undoBefore + 1, session.History.UndoCount);
            Assert.Equal("可以", root.Rejected);

            Assert.True(session.Undo());
            Assert.Equal(string.Empty, root.Rejected);
        }
    }
}
