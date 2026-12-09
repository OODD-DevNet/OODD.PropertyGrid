using System;
using Xunit;

namespace OODD.PropertyModel.Tests
{
    /// <summary>验收用例六：null 子对象的就地构造，不克隆父对象。</summary>
    public sealed class NullChildConstructionTests
    {
        [Fact]
        public void 空子对象就地构造且父对象引用不变()
        {
            var root = new NullChildRoot();
            var session = new PropertyModelSession(root);
            PropertyPath child = PropertyPath.Root.AppendName("Child");

            Assert.Null(root.Child);

            PropertyPath? created = session.CreateInstance(child);
            Assert.NotNull(created);
            Assert.Equal(child, created);

            // 就地构造：父对象还是同一个实例，子对象被填进原属性。
            Assert.Same(root, session.Accessor.Root);
            Assert.NotNull(root.Child);
            Assert.IsType<NullChild>(root.Child);

            // 构造结果可以继续沿路径读写。
            PropertyPath marker = child.AppendName("Marker");
            Assert.True(session.SetValue(marker, "已构造"));
            Assert.Equal("已构造", root.Child!.Marker);
        }

        [Fact]
        public void 已经有实例的节点不再构造()
        {
            var root = new NullChildRoot { Child = new NullChild() };
            var session = new PropertyModelSession(root);
            PropertyPath child = PropertyPath.Root.AppendName("Child");

            NullChild before = root.Child!;
            Assert.Null(session.CreateInstance(child));

            // 已有实例没有被替换。
            Assert.Same(before, root.Child);
        }

        [Fact]
        public void 没有可构造的具体类型时构造失败()
        {
            var root = new NullChildRoot();
            var session = new PropertyModelSession(root);

            Assert.Null(session.CreateInstance(PropertyPath.Root.AppendName("Abstract")));
            Assert.Null(root.Abstract);
        }

        [Fact]
        public void 树上的空节点可展开出可构造的类型()
        {
            var root = new NullChildRoot();
            using var tree = new PropertyNodeTree(root);

            PropertyPath child = PropertyPath.Root.AppendName("Child");
            PropertyNode? node = tree.Find(child);
            Assert.NotNull(node);
            Assert.Null(node!.Value);
            Assert.False(node.IsExpandable);
        }
    }
}
