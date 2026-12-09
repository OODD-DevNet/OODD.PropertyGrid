using System;
using Xunit;

namespace OODD.PropertyModel.Tests
{
    /// <summary>验收用例一：五层嵌套 POCO 的读写，且写入是原位变更。</summary>
    public sealed class NestedReadWriteTests
    {
        private static Level1 CreateChain()
        {
            return new Level1
            {
                Level2 = new Level2
                {
                    Level3 = new Level3
                    {
                        Level4 = new Level4
                        {
                            Level5 = new Level5 { Value = "旧值" },
                        },
                    },
                },
            };
        }

        [Fact]
        public void 五层嵌套可以逐层寻址读写()
        {
            Level1 root = CreateChain();
            var session = new PropertyModelSession(root);

            PropertyPath path = PropertyPath.Root
                .AppendName("Level2")
                .AppendName("Level3")
                .AppendName("Level4")
                .AppendName("Level5")
                .AppendName("Value");

            // 现场量取：路径层数就是模型的嵌套层数。
            int depth = 0;
            for (PropertyPath probe = path; !probe.IsRoot; probe = probe.Parent)
            {
                depth++;
            }

            Assert.Equal(5, depth);
            Assert.Equal("旧值", Assert.IsType<string>(session.Accessor.GetValue(path)));

            // 现场量取：写入前各层的实例身份。
            Level2 level2 = root.Level2!;
            Level3 level3 = level2.Level3!;
            Level4 level4 = level3.Level4!;
            Level5 level5 = level4.Level5!;

            Assert.True(session.SetValue(path, "新值"));
            Assert.Equal("新值", level5.Value);

            // 原位变更：父对象没有被克隆，引用身份保持不变。
            Assert.Same(level2, root.Level2);
            Assert.Same(level3, level2.Level3);
            Assert.Same(level4, level3.Level4);
            Assert.Same(level5, level4.Level5);
            Assert.Same(root, session.Accessor.Root);

            Assert.Equal(1, session.History.UndoCount);
            Assert.True(session.Undo());
            Assert.Equal("旧值", level5.Value);
        }

        [Fact]
        public void 路径不存在时读写都失败且不污染撤销栈()
        {
            Level1 root = CreateChain();
            var session = new PropertyModelSession(root);

            PropertyPath missing = PropertyPath.Root
                .AppendName("Level2")
                .AppendName("Level3")
                .AppendName("Level4")
                .AppendName("Level5")
                .AppendName("没有这个属性");

            Assert.Throws<PropertyAccessException>(() => session.Accessor.GetValue(missing));

            int undoBefore = session.History.UndoCount;
            Assert.False(session.SetValue(missing, "x"));
            Assert.Equal(undoBefore, session.History.UndoCount);
            Assert.NotNull(session.LastError);
            Assert.Equal("旧值", root.Level2!.Level3!.Level4!.Level5!.Value);
        }

        [Fact]
        public void 中间节点为null时寻址失败而不是返回null()
        {
            var root = new Level1();
            var session = new PropertyModelSession(root);

            PropertyPath path = PropertyPath.Root
                .AppendName("Level2")
                .AppendName("Level3")
                .AppendName("Level4");

            Assert.Throws<PropertyAccessException>(() => session.Accessor.GetValue(path));
            Assert.Null(session.Accessor.GetValue(PropertyPath.Root.AppendName("Level2")));
        }
    }
}
