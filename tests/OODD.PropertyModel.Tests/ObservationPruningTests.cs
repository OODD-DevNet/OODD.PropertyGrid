// A 腿：子树剪掉时，观察登记必须跟着撤销。
//
// 守的是这一对配平：Observe/RegisterOccurrence 在物化时登记，
// RemoveSubtree / RemoveDescendantsFromIndex 在剪枝时必须注销。
// 原先只有登记没有注销，代价是两条真实的：
//   1. 换掉整值之后，被换掉的旧实例一变化，桥仍按旧路径 Post，
//      树里已经没有那个节点了，刷新打在空气上；
//   2. 集合下标错位之后，同一个实例在桥上挂着新旧两条路径，
//      一次变化发两条通知，且随重建次数单调增长。
//
// 判据量的是**树自己报出来的待处理通知数与排出来的路径**，不是桥的内部计数：
// 内部计数只能证明"字典里少了一条"，证明不了"用户少收一次刷新"。
//
// 三条纪律与全仓一致：期望值现场量取；零结果断言配同批正对照；不起任何 GUI。

using System.Collections.Generic;
using System.ComponentModel;
using Xunit;

namespace OODD.PropertyModel.Tests
{
    public sealed class ObservationPruningTests
    {
        /// <summary>可观察的子对象：有可写属性，所以树会把它当可展开节点观察。</summary>
        private sealed class ObservableChild : INotifyPropertyChanged
        {
            private string _value = "原值";

            /// <summary>写进去就发通知。</summary>
            public string Value
            {
                get => _value;
                set
                {
                    _value = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value)));
                }
            }

            /// <inheritdoc />
            public event PropertyChangedEventHandler? PropertyChanged;
        }

        /// <summary>被测宿主：集合属性可写，整值能被换掉。</summary>
        private sealed class ListHost
        {
            /// <summary>条目集合。</summary>
            public List<ObservableChild> Items { get; set; } = new List<ObservableChild>();
        }

        private static PropertyPath ItemsPath => PropertyPath.Root.AppendName(nameof(ListHost.Items));

        /// <summary>
        /// 把集合展开、并把每个下标都真的访问一遍。
        /// 惰性集合只按访问过的下标造节点（<c>PropertyNodeTree.Find</c> 会补造），
        /// 光 SetExpanded 不会登记任何观察——不访问这一步，下面的前提断言全是假的。
        /// </summary>
        private static PropertyNodeTree Materialized(ListHost host)
        {
            var tree = new PropertyNodeTree(host);
            tree.SetExpanded(ItemsPath, true);
            for (int i = 0; i < host.Items.Count; i++)
            {
                Assert.NotNull(tree.Find(ItemsPath.AppendIndex(i)));
            }

            return tree;
        }

        [Fact]
        public void 换掉整值之后_旧实例的变化不再打进树里()
        {
            var old = new ObservableChild();
            var host = new ListHost { Items = new List<ObservableChild> { old } };
            using PropertyNodeTree tree = Materialized(host);

            // 取证前提：旧实例确实登记上了，改它树里就有通知。
            old.Value = "先证明登记过";
            Assert.Equal(1, tree.PendingNotificationCount);
            tree.DrainNotifications();

            var fresh = new ObservableChild();
            host.Items = new List<ObservableChild> { fresh };
            tree.Refresh(ItemsPath);
            Assert.NotNull(tree.Find(ItemsPath.AppendIndex(0)));

            // 关键判据：旧实例已经不在树上，它再变化不该产生任何待处理通知。
            old.Value = "换掉之后还改";
            Assert.Equal(0, tree.PendingNotificationCount);

            // 正对照（同一批、同一棵树）：新实例的变化照样进来。
            // 这条塌了就说明上一条的 0 是"整个观察都停了"，不是"旧路径被摘了"。
            fresh.Value = "新实例改";
            Assert.Equal(1, tree.PendingNotificationCount);

            var paths = new List<PropertyPath>();
            tree.PathChanged += (sender, args) => paths.Add(args.Path);
            tree.DrainNotifications();
            Assert.Single(paths);
            Assert.Equal(ItemsPath.AppendIndex(0).AppendName(nameof(ObservableChild.Value)), paths[0]);
        }

        [Fact]
        public void 下标错位之后_同一实例只按当前那一条路径发通知()
        {
            var first = new ObservableChild();
            var survivor = new ObservableChild();
            var host = new ListHost { Items = new List<ObservableChild> { first, survivor } };
            using PropertyNodeTree tree = Materialized(host);

            // 取证前提：错位之前，幸存实例在下标 1 上，改它发一条。
            var observed = new List<PropertyPath>();
            tree.PathChanged += (sender, args) => observed.Add(args.Path);
            survivor.Value = "错位前";
            Assert.Equal(1, tree.PendingNotificationCount);
            tree.DrainNotifications();
            Assert.Single(observed);
            Assert.Equal(ItemsPath.AppendIndex(1).AppendName(nameof(ObservableChild.Value)), observed[0]);
            observed.Clear();

            // 删掉首项：幸存实例从下标 1 挪到下标 0。
            host.Items.RemoveAt(0);
            tree.Refresh(ItemsPath);
            Assert.NotNull(tree.Find(ItemsPath.AppendIndex(0)));

            survivor.Value = "错位后";
            Assert.Equal(1, tree.PendingNotificationCount);
            tree.DrainNotifications();

            // 旧的下标 1 那条必须已经注销，否则这里会是 2 条（新旧各一）。
            Assert.Single(observed);
            Assert.Equal(ItemsPath.AppendIndex(0).AppendName(nameof(ObservableChild.Value)), observed[0]);
        }

        [Fact]
        public void 反复重建之后_登记不随次数增长()
        {
            var survivor = new ObservableChild();
            var host = new ListHost { Items = new List<ObservableChild> { survivor } };
            using PropertyNodeTree tree = Materialized(host);

            // 每轮在幸存实例前面插一项，把它往后挤一位，再重建一次。
            // 不注销的话桥上会攒下 5 条历史下标，一次变化发 6 条通知。
            const int Rounds = 5;
            for (int i = 0; i < Rounds; i++)
            {
                host.Items.Insert(0, new ObservableChild());
                tree.Refresh(ItemsPath);
                // 惰性集合：不访问下标就不会造节点、不会登记，这一轮就等于没发生。
                Assert.NotNull(tree.Find(ItemsPath.AppendIndex(i + 1)));
            }

            survivor.Value = "挤到最后";
            Assert.Equal(1, tree.PendingNotificationCount);

            var paths = new List<PropertyPath>();
            tree.PathChanged += (sender, args) => paths.Add(args.Path);
            tree.DrainNotifications();
            Assert.Single(paths);
            Assert.Equal(ItemsPath.AppendIndex(Rounds).AppendName(nameof(ObservableChild.Value)), paths[0]);
        }
    }
}
