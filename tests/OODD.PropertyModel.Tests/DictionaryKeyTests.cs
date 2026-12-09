using System;
using Xunit;

namespace OODD.PropertyModel.Tests
{
    /// <summary>验收用例四：字典按键（Key 段）寻址，读写增删。</summary>
    public sealed class DictionaryKeyTests
    {
        [Fact]
        public void 字典按键寻址可读写可增删()
        {
            var root = new ContainerRoot();
            var session = new PropertyModelSession(root);

            PropertyPath map = PropertyPath.Root.AppendName("Map");
            PropertyPath first = map.AppendKey("k1");

            Assert.Equal(1.5m, Assert.IsType<decimal>(session.Accessor.GetValue(first)));

            Assert.True(session.SetValue(first, 2.5m));
            Assert.Equal(2.5m, root.Map["k1"]);

            int before = root.Map.Count;
            Assert.True(session.PutEntry(map, "k2", 3m));
            Assert.Equal(before + 1, root.Map.Count);
            Assert.Equal(3m, root.Map["k2"]);

            Assert.True(session.RemoveKey(map, "k1"));
            Assert.Equal(before, root.Map.Count);
            Assert.False(root.Map.ContainsKey("k1"));

            // 撤销要把键值对原样放回。
            Assert.True(session.Undo());
            Assert.True(root.Map.ContainsKey("k1"));
            Assert.Equal(2.5m, root.Map["k1"]);
        }

        [Fact]
        public void 键段与下标段不是一回事()
        {
            var root = new ContainerRoot();
            var session = new PropertyModelSession(root);
            PropertyPath map = PropertyPath.Root.AppendName("Map");

            // 键段读不到就是 null，不抛异常。
            Assert.Null(session.Accessor.GetValue(map.AppendKey("没有这个键")));

            // 下标段在字典上不成立。
            Assert.Throws<PropertyAccessException>(() => session.Accessor.GetValue(map.AppendIndex(0)));

            var router = new StructureMutatorRouter(session.Accessor);
            Assert.IsType<DictionaryStructureMutator>(router.Resolve(map));
        }

        [Fact]
        public void 树的字典子节点也走键段()
        {
            var root = new ContainerRoot();
            using var tree = new PropertyNodeTree(root);

            PropertyPath map = PropertyPath.Root.AppendName("Map");
            tree.SetExpanded(map, true);

            PropertyNode? node = tree.Find(map.AppendKey("k1"));
            Assert.NotNull(node);
            Assert.True(node!.Path.LastSegment.IsKey);
            Assert.Equal("k1", node.DisplayName);

            // 键段能定位，下标段定位不到东西。
            Assert.Null(tree.Find(map.AppendIndex(0)));
        }

        [Fact]
        public void 字典项的增删可撤销()
        {
            var root = new ContainerRoot();
            var session = new PropertyModelSession(root);
            PropertyPath map = PropertyPath.Root.AppendName("Map");

            int before = root.Map.Count;
            Assert.True(session.PutEntry(map, "新增", 9m));
            Assert.Equal(before + 1, root.Map.Count);

            Assert.True(session.Undo());
            Assert.Equal(before, root.Map.Count);
            Assert.False(root.Map.ContainsKey("新增"));
        }
    }
}
