using System;
using Xunit;

namespace OODD.PropertyModel.Tests
{
    /// <summary>验收用例五：循环引用必须被识别，展开到此为止。</summary>
    public sealed class CircularReferenceTests
    {
        [Fact]
        public void 自引用被识别为回环节点且不再往下建子树()
        {
            var root = new CycleRoot();
            root.Self = root;
            root.Child = new CycleChild { GrandChild = new CycleGrandChild { Text = "叶子" } };

            using var tree = new PropertyNodeTree(root);

            PropertyPath selfPath = PropertyPath.Root.AppendName("Self");
            tree.SetExpanded(selfPath, true);

            PropertyNode? self = tree.Find(selfPath);
            Assert.NotNull(self);
            Assert.True(self!.IsCycle);
            Assert.Equal(PropertyPath.Root, self.CycleTargetPath);

            // 回环节点到此为止：不再往下建子树，所以不会无限递归。
            Assert.Empty(self.Children);

            // 对照：不是回环的节点确实有子节点，说明上面的空子树不是因为没物化。
            PropertyPath childPath = PropertyPath.Root.AppendName("Child");
            tree.SetExpanded(childPath, true);
            PropertyNode? child = tree.Find(childPath);
            Assert.NotNull(child);
            Assert.False(child!.IsCycle);
            Assert.NotEmpty(child.Children);

            PropertyPath grandPath = childPath.AppendName("GrandChild");
            tree.SetExpanded(grandPath, true);
            PropertyNode? grand = tree.Find(grandPath);
            Assert.NotNull(grand);
            Assert.False(grand!.IsCycle);
            Assert.NotEmpty(grand.Children);
        }

        [Fact]
        public void 整体物化在回环处终止()
        {
            var root = new CycleRoot();
            root.Self = root;
            root.Child = new CycleChild { GrandChild = new CycleGrandChild { Text = "叶子" } };

            using var tree = new PropertyNodeTree(root);

            // 这一步在回环存在时必须能返回，否则展开就没有终止保证。
            tree.MaterializeDescendants();

            int nodes = CountNodes(tree.Root);
            Assert.True(nodes > 0);

            // 现场量取：回环节点没有子树，所以整棵树的节点数是有界的。
            PropertyNode? self = tree.Find(PropertyPath.Root.AppendName("Self"));
            Assert.NotNull(self);
            Assert.Empty(self!.Children);
        }

        [Fact]
        public void 集合自引用也不会无限展开()
        {
            var list = new SelfList();
            list.Items.Add(list);

            using var tree = new PropertyNodeTree(list);

            tree.MaterializeDescendants();

            PropertyNode? item = tree.Find(PropertyPath.Root.AppendName("Items").AppendIndex(0));
            Assert.NotNull(item);
            Assert.True(item!.IsCycle);
            Assert.Empty(item.Children);
        }

        private static int CountNodes(PropertyNode node)
        {
            int count = 1;
            for (int i = 0; i < node.Children.Count; i++)
            {
                count += CountNodes(node.Children[i]);
            }

            return count;
        }

        /// <summary>自引用的列表。</summary>
        public sealed class SelfList
        {
            /// <summary>列表自身出现在列表里。</summary>
            public System.Collections.Generic.List<SelfList> Items { get; } = new System.Collections.Generic.List<SelfList>();
        }
    }
}
