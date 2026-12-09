using System;
using System.Collections.Generic;
using Xunit;

namespace OODD.PropertyModel.Tests
{
    /// <summary>
    /// 验收领域五：深度与路径上限（文档 6.1 公理 4）。
    /// 展开一定终止：超限的节点只留标记，不再往下递归。
    /// </summary>
    public sealed class GapDepthTests
    {
        [Fact]
        public void 深度超限时节点被标记为深度受限且子树被截断()
        {
            // 现场量取：深度上限是多少，不写死。
            var options = new PropertyModelOptions();
            int maxDepth = options.MaxDepth;
            Assert.True(maxDepth > 0, "深度上限应当是正数。");

            var root = BuildChain(maxDepth + 5);
            using var tree = new PropertyNodeTree(root, options);

            // 这一步必须能跑完：栈溢出是接不住的处理器，跑完本身就是证据。
            tree.MaterializeDescendants();

            PropertyPath limitedPath = ChainPath(maxDepth);
            PropertyNode? limited = tree.Find(limitedPath);
            Assert.NotNull(limited);
            Assert.True(limited!.IsDepthLimited);

            // 截断而不是无限展开：到上限这一层就没有子节点了。
            Assert.Empty(limited.Children);

            // 上层节点的子节点列表也被截断：只有一个子节点，就是那个被限深的。
            PropertyNode? parent = tree.Find(ChainPath(maxDepth - 1));
            Assert.NotNull(parent);
            Assert.Single(parent!.Children);
            Assert.Equal(limitedPath, parent.Children[0].Path);

            // 整棵树的节点数是有界的。
            Assert.True(CountNodes(tree.Root) <= maxDepth + 3);
        }

        [Fact]
        public void 路径段数超限时节点被标记为路径受限()
        {
            // 关掉深度上限，只留路径段数上限，这样两个上限不会互相盖住。
            const int pathLimit = 8;
            var options = new PropertyModelOptions { MaxDepth = 0, MaxPathLength = pathLimit };

            var root = BuildChain(pathLimit + 4);
            using var tree = new PropertyNodeTree(root, options);
            tree.MaterializeDescendants();

            PropertyPath limitedPath = ChainPath(pathLimit);
            PropertyNode? limited = tree.Find(limitedPath);
            Assert.NotNull(limited);
            Assert.True(limited!.IsPathLimited);
            Assert.Empty(limited.Children);

            PropertyNode? parent = tree.Find(ChainPath(pathLimit - 1));
            Assert.NotNull(parent);
            Assert.Single(parent!.Children);
            Assert.Equal(limitedPath, parent.Children[0].Path);
        }

        [Fact]
        public void 上限之内的节点不带截断标记()
        {
            var options = new PropertyModelOptions();
            int maxDepth = options.MaxDepth;
            Assert.True(maxDepth > 2);

            var root = BuildChain(3);
            using var tree = new PropertyNodeTree(root, options);
            tree.MaterializeDescendants();

            // 明显在上限之内的节点：既没有深度标记，也没有路径标记，子节点也没被截断。
            PropertyNode? node = tree.Find(ChainPath(1));
            Assert.NotNull(node);
            Assert.False(node!.IsDepthLimited);
            Assert.False(node.IsPathLimited);
            Assert.False(node.IsTruncated);

            // 对照：值非空的节点确实有子节点，说明上面的"没有标记"不是因为没物化。
            Assert.NotEmpty(node.Children);

            // 刚好卡在上限之内的那一层同样不带标记（再深一层才会带上深度标记）。
            var longRoot = BuildChain(maxDepth + 5);
            using var longTree = new PropertyNodeTree(longRoot, options);
            longTree.MaterializeDescendants();

            PropertyNode? inside = longTree.Find(ChainPath(maxDepth - 1));
            Assert.NotNull(inside);
            Assert.False(inside!.IsDepthLimited);
            Assert.False(inside.IsPathLimited);
            Assert.False(inside.IsTruncated);
        }

        [Fact]
        public void 子节点数量超限时节点被标记为截断()
        {
            const int childLimit = 3;
            var options = new PropertyModelOptions { MaxChildrenPerNode = childLimit };

            // 现场量取：这个模型一共有多少个属性。
            int total = new DescriptorBuilder().GetDescriptors(new GapWideModel()).Count;
            Assert.True(total > childLimit);

            using var tree = new PropertyNodeTree(new GapWideModel(), options);

            Assert.True(tree.Root.IsTruncated);
            Assert.Equal(childLimit, tree.Root.Children.Count);
        }

        [Fact]
        public void 子节点数量没超限时节点不带截断标记()
        {
            var options = new PropertyModelOptions();

            // 现场量取：属性总数与默认上限。
            int total = new DescriptorBuilder().GetDescriptors(new GapWideModel()).Count;
            Assert.True(total <= options.MaxChildrenPerNode);

            using var tree = new PropertyNodeTree(new GapWideModel(), options);

            Assert.False(tree.Root.IsTruncated);
            Assert.Equal(total, tree.Root.Children.Count);
        }

        private static GapChain BuildChain(int levels)
        {
            var root = new GapChain();
            GapChain current = root;
            for (int i = 1; i < levels; i++)
            {
                current.Next = new GapChain();
                current = current.Next;
            }

            return root;
        }

        private static PropertyPath ChainPath(int hops)
        {
            PropertyPath path = PropertyPath.Root;
            for (int i = 0; i < hops; i++)
            {
                path = path.AppendName("Next");
            }

            return path;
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
    }
}
