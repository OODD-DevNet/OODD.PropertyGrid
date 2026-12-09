using System;
using System.Collections.Generic;
using System.Threading;
using Xunit;

namespace OODD.PropertyModel.Tests
{
    /// <summary>验收用例九：后台线程的连续修改被合并进渲染帧。</summary>
    public sealed class BackgroundNotificationTests
    {
        [Fact]
        public void 后台线程的连续修改合并成一条渲染帧通知()
        {
            var leaf = new ObservableLeaf("初始");
            var root = new IdentityRoot { First = leaf, Second = leaf, Third = leaf };
            using var tree = new PropertyNodeTree(root);

            // 现场量取：共享实例在树里出现的次数。合并按路径去重，
            // 所以待处理通知数是"出现次数"，不是"修改次数"，也不是 1。
            int occurrences = 0;
            foreach (PropertyNode child in tree.Root.Children)
            {
                if (ReferenceEquals(child.Value, leaf))
                {
                    occurrences++;
                }
            }

            Assert.True(occurrences > 1);

            int renderThread = Thread.CurrentThread.ManagedThreadId;
            var notifyThreads = new List<int>();
            int notified = 0;
            tree.PathChanged += (sender, args) =>
            {
                notifyThreads.Add(Thread.CurrentThread.ManagedThreadId);
                notified++;
            };

            int changes = 50;
            var worker = new Thread(() =>
            {
                for (int i = 0; i < changes; i++)
                {
                    leaf.Value = "第" + i + "次";
                }
            });

            worker.Start();
            worker.Join();

            // 源确实发了这么多次。
            Assert.Equal(changes, leaf.RaisedCount);

            // 后台线程上不得直接把事件抛给 UI：此时还没有任何通知发出。
            Assert.Equal(0, notified);
            Assert.Empty(notifyThreads);

            // 合并按路径去重：50 次修改收敛成"出现次数"条待处理通知。
            int pending = tree.PendingNotificationCount;
            Assert.Equal(occurrences, pending);
            Assert.True(pending < changes, "50 次修改没有收敛成 " + pending + " 条待处理通知");

            // 排空发生在渲染线程上。
            int drained = tree.DrainNotifications();
            Assert.Equal(pending, drained);
            Assert.Equal(pending, notified);
            Assert.Equal(pending, notifyThreads.Count);
            for (int i = 0; i < notifyThreads.Count; i++)
            {
                Assert.Equal(renderThread, notifyThreads[i]);
            }

            // 排空之后没有残留。
            Assert.Equal(0, tree.PendingNotificationCount);
            Assert.Equal(0, tree.DrainNotifications());
        }

        [Fact]
        public void 不同路径的修改各自保留一条()
        {
            var leaf = new ObservableLeaf("初始");
            var root = new IdentityRoot { First = leaf, Second = leaf, Third = leaf };
            using var tree = new PropertyNodeTree(root);

            // 现场量取：共享实例在树里出现的次数。
            int occurrences = 0;
            foreach (PropertyNode child in tree.Root.Children)
            {
                if (ReferenceEquals(child.Value, leaf))
                {
                    occurrences++;
                }
            }

            Assert.True(occurrences > 1);

            leaf.Value = "改过";

            // 一次源变化在每个出现位置各产生一条待处理通知。
            Assert.Equal(occurrences, tree.PendingNotificationCount);

            var paths = new List<PropertyPath>();
            tree.PathChanged += (sender, args) => paths.Add(args.Path);
            tree.DrainNotifications();

            Assert.Equal(occurrences, paths.Count);
        }

        [Fact]
        public void 通知到达后重算仍保留展开状态与正在编辑的节点()
        {
            var leaf = new ObservableLeaf("初始");
            var root = new IdentityRoot { First = leaf, Second = leaf };
            var session = new PropertyModelSession(root);

            PropertyPath firstPath = PropertyPath.Root.AppendName("First");
            session.Tree.SetExpanded(firstPath, true);

            // 现场量取：编辑中的节点在行投影里的位置。
            int indexBefore = IndexOfRow(session, firstPath);
            Assert.True(indexBefore >= 0);
            int rowCountBefore = session.Rows.Rows.Count;

            leaf.Value = "后台改的";
            session.Tree.DrainNotifications();

            int indexAfter = IndexOfRow(session, firstPath);
            Assert.Equal(indexBefore, indexAfter);
            Assert.Equal(rowCountBefore, session.Rows.Rows.Count);
            Assert.True(session.Tree.IsExpanded(firstPath));
        }

        private static int IndexOfRow(PropertyModelSession session, PropertyPath path)
        {
            IReadOnlyList<PropertyRow> rows = session.Rows.Rows;
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].Path.Equals(path))
                {
                    return i;
                }
            }

            return -1;
        }
    }
}
