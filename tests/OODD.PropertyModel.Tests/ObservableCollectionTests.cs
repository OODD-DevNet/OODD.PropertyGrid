using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using Xunit;

namespace OODD.PropertyModel.Tests
{
    /// <summary>验收用例三：ObservableCollection 的增删与移序。</summary>
    public sealed class ObservableCollectionTests
    {
        [Fact]
        public void 可观察集合支持插入删除与移序()
        {
            var root = new ContainerRoot();
            var session = new PropertyModelSession(root);
            PropertyPath items = PropertyPath.Root.AppendName("Items");
            var router = new StructureMutatorRouter(session.Accessor);

            // 分发器按真实类型挑算子：可观察集合走它自己的算子。
            Assert.IsType<ObservableCollectionMutator>(router.Resolve(items));
            Assert.True(router.CanInsert(items));
            Assert.True(router.CanRemove(items));
            Assert.True(router.CanReorder(items));

            var actions = new List<NotifyCollectionChangedAction>();
            root.Items.CollectionChanged += (sender, args) => actions.Add(args.Action);

            int before = root.Items.Count;
            string moved = root.Items[1];

            Assert.True(session.Insert(items, 1, "插入"));
            Assert.Equal(before + 1, root.Items.Count);
            Assert.Equal("插入", root.Items[1]);

            Assert.True(session.RemoveAt(items, 0));
            Assert.Equal(before, root.Items.Count);

            actions.Clear();
            Assert.True(session.Move(items, 0, 1));

            // 现场量取：移序之后原来的第二个元素到了第一个位置。
            Assert.Equal(before, root.Items.Count);
            Assert.Equal(moved, root.Items[0]);

            // 移序必须是一次 Move 事件，而不是"删一次再插一次"。
            Assert.Single(actions);
            Assert.Equal(NotifyCollectionChangedAction.Move, actions[0]);
        }

        [Fact]
        public void 移序可以撤销回原位()
        {
            var root = new ContainerRoot();
            var session = new PropertyModelSession(root);
            PropertyPath items = PropertyPath.Root.AppendName("Items");

            string first = root.Items[0];
            string second = root.Items[1];

            Assert.True(session.Move(items, 0, 1));
            Assert.Equal(second, root.Items[0]);

            Assert.True(session.Undo());
            Assert.Equal(first, root.Items[0]);
            Assert.Equal(second, root.Items[1]);
        }

        [Fact]
        public void 普通列表走删插两步而不是集合自身的Move()
        {
            var root = new ContainerRoot();
            var session = new PropertyModelSession(root);
            PropertyPath names = PropertyPath.Root.AppendName("Names");
            var router = new StructureMutatorRouter(session.Accessor);

            // 对照：普通列表用的是列表算子，不是可观察集合算子。
            Assert.IsType<ListStructureMutator>(router.Resolve(names));

            root.Names.Add("b");
            string first = root.Names[0];

            Assert.True(session.Move(names, 0, 1));
            Assert.Equal("b", root.Names[0]);
            Assert.Equal(first, root.Names[1]);
        }
    }
}
