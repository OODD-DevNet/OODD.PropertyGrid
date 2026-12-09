using System;
using Xunit;

namespace OODD.PropertyModel.Tests
{
    /// <summary>验收用例二：定长数组 T[] 的 Resize，靠"造新数组写回父属性"实现。</summary>
    public sealed class ArrayResizeTests
    {
        [Fact]
        public void 数组扩容写回父属性且原数组不受影响()
        {
            var root = new ContainerRoot();
            int[] original = root.Numbers;
            var session = new PropertyModelSession(root);

            PropertyPath numbers = PropertyPath.Root.AppendName("Numbers");
            var router = new StructureMutatorRouter(session.Accessor);

            // 能力判定看真实类型：数组能改长度，普通列表不能。
            Assert.IsType<ArrayStructureMutator>(router.Resolve(numbers));
            Assert.True(router.CanResize(numbers));
            Assert.False(router.CanResize(PropertyPath.Root.AppendName("Names")));

            int oldLength = original.Length;
            int newLength = oldLength + 2;

            Assert.True(session.Resize(numbers, newLength));

            // 现场量取：长度与旧元素。
            Assert.Equal(newLength, root.Numbers.Length);
            Assert.Equal(oldLength, original.Length);
            Assert.NotSame(original, root.Numbers);
            for (int i = 0; i < oldLength; i++)
            {
                Assert.Equal(original[i], root.Numbers[i]);
            }

            // 撤销要原样放回原数组，而不是重新造一个等价的。
            Assert.True(session.Undo());
            Assert.Same(original, root.Numbers);
            Assert.Equal(oldLength, root.Numbers.Length);
        }

        [Fact]
        public void 数组缩容保留前缀且父对象引用不变()
        {
            var root = new ContainerRoot();
            var session = new PropertyModelSession(root);
            PropertyPath numbers = PropertyPath.Root.AppendName("Numbers");

            int oldLength = root.Numbers.Length;
            int newLength = oldLength - 1;

            Assert.True(session.Resize(numbers, newLength));
            Assert.Equal(newLength, root.Numbers.Length);
            Assert.Equal(1, root.Numbers[0]);
            Assert.Same(root, session.Accessor.Root);
        }

        [Fact]
        public void 列表没有改变长度的能力且失败后状态不变()
        {
            var root = new ContainerRoot();
            var session = new PropertyModelSession(root);
            PropertyPath names = PropertyPath.Root.AppendName("Names");
            var router = new StructureMutatorRouter(session.Accessor);

            Assert.IsType<ListStructureMutator>(router.Resolve(names));
            Assert.False(router.CanResize(names));

            int before = root.Names.Count;
            int undoBefore = session.History.UndoCount;

            Assert.False(session.Resize(names, before + 1));
            Assert.Equal(before, root.Names.Count);
            Assert.Equal(undoBefore, session.History.UndoCount);
            Assert.NotNull(session.LastError);
        }
    }
}
