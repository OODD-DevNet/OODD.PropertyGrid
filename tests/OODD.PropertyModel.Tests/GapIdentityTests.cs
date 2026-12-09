using System;
using System.Collections.Generic;
using Xunit;

namespace OODD.PropertyModel.Tests
{
    /// <summary>
    /// 验收领域一：身份图（文档 6.1 公理 3）。
    /// 同一实例在树里出现多处时，编辑必须处处同步，而且只能有一个通知订阅。
    /// </summary>
    public sealed class GapIdentityTests
    {
        [Fact]
        public void 同一实例出现三处时改一处三处同步()
        {
            var leaf = new GapObservableLeaf("初始");
            var root = new GapIdentityRoot { First = leaf, Second = leaf, Third = leaf };
            var session = new PropertyModelSession(root);

            PropertyPath first = PropertyPath.Root.AppendName("First").AppendName("Value");
            PropertyPath second = PropertyPath.Root.AppendName("Second").AppendName("Value");
            PropertyPath third = PropertyPath.Root.AppendName("Third").AppendName("Value");

            // 现场量取：三个位置确实是同一个实例。
            Assert.Same(leaf, session.Accessor.GetValue(PropertyPath.Root.AppendName("First")));
            Assert.Same(leaf, session.Accessor.GetValue(PropertyPath.Root.AppendName("Second")));
            Assert.Same(leaf, session.Accessor.GetValue(PropertyPath.Root.AppendName("Third")));

            Assert.True(session.SetValue(second, "新值"));

            // 写的是对象本身，不是某个位置的副本：三处读出来都是新值。
            Assert.Equal("新值", leaf.Value);
            Assert.Equal("新值", session.Accessor.GetValue(first));
            Assert.Equal("新值", session.Accessor.GetValue(second));
            Assert.Equal("新值", session.Accessor.GetValue(third));
        }

        [Fact]
        public void 同一实例只有一个通知订阅但每个出现位置各有一条待处理通知()
        {
            var leaf = new GapObservableLeaf("初始");
            var root = new GapIdentityRoot { First = leaf, Second = leaf, Third = leaf };
            using var tree = new PropertyNodeTree(root);

            // 现场量取：共享实例在树里出现了几次。
            int occurrences = 0;
            foreach (PropertyNode child in tree.Root.Children)
            {
                if (ReferenceEquals(child.Value, leaf))
                {
                    occurrences++;
                }
            }

            Assert.True(occurrences > 1, "共享实例在树里只出现了一次，用例的前提不成立。");

            // 关键断言：源对象上只有"桥"这一个订阅者。
            // 若每次出现都新建桥，这里就会是 occurrences 个订阅者。
            Assert.Equal(1, leaf.SubscriberCount);

            leaf.Value = "改过";

            // 合并按路径去重，所以待处理通知是"出现次数"条，不是 1 条。
            Assert.Equal(occurrences, tree.PendingNotificationCount);

            var paths = new List<PropertyPath>();
            tree.PathChanged += (sender, args) => paths.Add(args.Path);
            tree.DrainNotifications();

            Assert.Equal(occurrences, paths.Count);
        }

        [Fact]
        public void 身份表对同一实例复用同一个桥()
        {
            var leaf = new GapObservableLeaf("初始");
            var table = new IdentityTable();

            ObservableObjectBridge first = table.GetOrCreate(leaf);
            ObservableObjectBridge second = table.GetOrCreate(leaf);

            // 同一实例必须复用同一个桥，否则"只能有一个通知订阅"就无从谈起。
            Assert.Same(first, second);
            Assert.Equal(1, leaf.SubscriberCount);
            Assert.Equal(1, table.Count);

            // 桥上登记了三条出现位置。
            first.RegisterOccurrence(PropertyPath.Root.AppendName("First"));
            first.RegisterOccurrence(PropertyPath.Root.AppendName("Second"));
            first.RegisterOccurrence(PropertyPath.Root.AppendName("Third"));

            Assert.Equal(3, first.Occurrences.Count);
        }

        [Fact]
        public void 三个不同实例各自独立通知不会被合并成一条()
        {
            var left = new GapObservableLeaf("左");
            var middle = new GapObservableLeaf("中");
            var right = new GapObservableLeaf("右");
            var root = new GapIdentityRoot { First = left, Second = middle, Third = right };
            using var tree = new PropertyNodeTree(root);

            // 每个实例各订阅一次，谁也不共享桥。
            Assert.Equal(1, left.SubscriberCount);
            Assert.Equal(1, middle.SubscriberCount);
            Assert.Equal(1, right.SubscriberCount);

            // 只改其中一个：只有它那个位置有通知。
            left.Value = "只改左";
            Assert.Equal(1, tree.PendingNotificationCount);

            var paths = new List<PropertyPath>();
            tree.PathChanged += (sender, args) => paths.Add(args.Path);
            tree.DrainNotifications();

            Assert.Single(paths);
            Assert.Equal(PropertyPath.Root.AppendName("First").AppendName("Value"), paths[0]);

            // 三个都改：三条通知，三条不同路径，不会被合并成一条。
            middle.Value = "改中";
            right.Value = "改右";
            Assert.Equal(2, tree.PendingNotificationCount);

            paths.Clear();
            tree.DrainNotifications();
            Assert.Equal(2, paths.Count);
            Assert.NotEqual(paths[0], paths[1]);
        }

        [Fact]
        public void Equals相等但引用不同的实例是两条独立记录()
        {
            var left = new GapEqualNode { Value = "同" };
            var right = new GapEqualNode { Value = "同" };

            // 前提：Equals 相等，但引用不同。
            Assert.True(left.Equals(right));
            Assert.NotSame(left, right);
            Assert.False(ReferenceEqualityComparer.Instance.Equals(left, right));

            // 身份表按引用相等归并：两条独立记录，两个桥。
            var table = new IdentityTable();
            ObservableObjectBridge leftBridge = table.GetOrCreate(left);
            ObservableObjectBridge rightBridge = table.GetOrCreate(right);

            Assert.NotSame(leftBridge, rightBridge);
            Assert.Equal(2, table.Count);

            // 树上也是两条独立记录：改一个不影响另一个。
            var container = new GapEqualRoot { Left = left, Right = right };
            var session = new PropertyModelSession(container);

            Assert.True(session.SetValue(PropertyPath.Root.AppendName("Left").AppendName("Value"), "新值"));

            Assert.Equal("新值", left.Value);
            Assert.Equal("同", right.Value);
            Assert.Equal("同", session.Accessor.GetValue(PropertyPath.Root.AppendName("Right").AppendName("Value")));
        }
    }
}
