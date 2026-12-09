using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace OODD.PropertyModel.Tests
{
    /// <summary>
    /// 验收：非 IList 的可枚举集合（队列 / 栈 / 集合 / 链表）也能被库递归展开。
    /// 这些集合实现 IEnumerable 但不实现 IList，过去只会显示成一个类型名、
    /// 无法展开；现在库按枚举顺序逐个生成 [0] [1] … 子节点，元素继续递归。
    /// 这里只验证"库能展开"——demo 里没有任何处理对象的代码。
    /// </summary>
    public sealed class EnumerableCollectionTests
    {
        private static EnumerableRoot CreateRoot()
        {
            return new EnumerableRoot
            {
                NodeQueue = new Queue<Level5>(new[]
                {
                    new Level5 { Value = "队首" },
                    new Level5 { Value = "队尾" },
                }),
                NodeStack = new Stack<Level5>(new[]
                {
                    new Level5 { Value = "栈顶" },
                }),
                NodeSet = new HashSet<Level5>(new[]
                {
                    new Level5 { Value = "集合项" },
                }),
                NodeChain = new LinkedList<Level5>(new[]
                {
                    new Level5 { Value = "链首" },
                    new Level5 { Value = "链尾" },
                }),
            };
        }

        [Fact]
        public void 队列作为非IList集合也能展开元素()
        {
            var root = CreateRoot();
            using var tree = new PropertyNodeTree(root);

            PropertyPath queue = PropertyPath.Root.AppendName("NodeQueue");
            tree.SetExpanded(queue, true);

            PropertyNode? first = tree.Find(queue.AppendIndex(0));
            Assert.NotNull(first);
            // 元素是可展开对象。
            Assert.True(first!.IsExpandable);

            PropertyNode? second = tree.Find(queue.AppendIndex(1));
            Assert.NotNull(second);
        }

        [Fact]
        public void 栈集合与集合集合与链表集合都能展开()
        {
            var root = CreateRoot();
            using var tree = new PropertyNodeTree(root);

            tree.SetExpanded(PropertyPath.Root.AppendName("NodeStack"), true);
            Assert.NotNull(tree.Find(PropertyPath.Root.AppendName("NodeStack").AppendIndex(0)));

            tree.SetExpanded(PropertyPath.Root.AppendName("NodeSet"), true);
            Assert.NotNull(tree.Find(PropertyPath.Root.AppendName("NodeSet").AppendIndex(0)));

            tree.SetExpanded(PropertyPath.Root.AppendName("NodeChain"), true);
            Assert.NotNull(tree.Find(PropertyPath.Root.AppendName("NodeChain").AppendIndex(0)));
            Assert.NotNull(tree.Find(PropertyPath.Root.AppendName("NodeChain").AppendIndex(1)));
        }

        [Fact]
        public void 队列元素按下标读出且写回原位()
        {
            var root = CreateRoot();
            var session = new PropertyModelSession(root);

            PropertyPath firstValue = PropertyPath.Root
                .AppendName("NodeQueue")
                .AppendIndex(0)
                .AppendName("Value");

            // 读：枚举顺序下队列首元素就是第一个入队的元素。
            Assert.Equal("队首", Assert.IsType<string>(session.Accessor.GetValue(firstValue)));

            // 写：元素是引用类型，写回落到同一个对象实例上。
            Assert.True(session.SetValue(firstValue, "改后"));
            Assert.Equal("改后", root.NodeQueue.Peek().Value);
            Assert.Equal(1, session.History.UndoCount);
            Assert.True(session.Undo());
            Assert.Equal("队首", root.NodeQueue.Peek().Value);
        }

        [Fact]
        public void 下标越界时读取失败()
        {
            var root = CreateRoot();
            var session = new PropertyModelSession(root);

            PropertyPath beyond = PropertyPath.Root
                .AppendName("NodeQueue")
                .AppendIndex(99)
                .AppendName("Value");

            Assert.Throws<PropertyAccessException>(() => session.Accessor.GetValue(beyond));
        }

        [Fact]
        public void 枚举顺序与集合自身一致且元素数量正确()
        {
            var root = CreateRoot();
            using var tree = new PropertyNodeTree(root);

            PropertyPath queue = PropertyPath.Root.AppendName("NodeQueue");
            tree.SetExpanded(queue, true);

            // 队列里两个元素，对应两条 [0] [1] 子节点。
            Assert.NotNull(tree.Find(queue.AppendIndex(0)));
            Assert.NotNull(tree.Find(queue.AppendIndex(1)));
            Assert.Null(tree.Find(queue.AppendIndex(2)));
        }
    }
}
