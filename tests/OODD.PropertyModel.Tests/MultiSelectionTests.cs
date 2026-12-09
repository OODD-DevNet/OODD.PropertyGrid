using System;
using System.Collections.Generic;
using Xunit;

namespace OODD.PropertyModel.Tests
{
    /// <summary>验收用例七：多对象选择的属性交集、多值标记与批量命令。</summary>
    public sealed class MultiSelectionTests
    {
        [Fact]
        public void 交集只留各对象都有的属性()
        {
            var left = new MultiLeft { Name = "左", Level = 1 };
            var right = new MultiRight { Name = "右", Level = 2 };
            var session = new PropertyModelSession(new object[] { left, right });

            var names = new List<string>();
            foreach (PropertyDescriptor descriptor in session.Selection.Descriptors)
            {
                names.Add(descriptor.Name);
            }

            Assert.Contains("Name", names);
            Assert.Contains("Level", names);
            Assert.DoesNotContain("ExtraLeft", names);
            Assert.DoesNotContain("ExtraRight", names);

            // 现场量取：交集的条数等于两个对象共有属性的条数。
            int common = CountCommonProperties(left, right);
            Assert.Equal(common, names.Count);
        }

        [Fact]
        public void 取值不一致时给多值标记一致时不给()
        {
            var left = new MultiLeft { Name = "左" };
            var right = new MultiRight { Name = "右" };
            var session = new PropertyModelSession(new object[] { left, right });
            PropertyPath name = PropertyPath.Root.AppendName("Name");

            Assert.True(session.Selection.TryGetValue(name, out object? value, out bool isMulti));
            Assert.True(isMulti);
            Assert.Same(MultiValueToken.Instance, value);
            Assert.Equal("<多值>", value!.ToString());

            // 阳性对照：两个对象取值一致时不是多值。
            left.Name = "同一个";
            right.Name = "同一个";
            Assert.True(session.Selection.TryGetValue(name, out object? same, out bool stillMulti));
            Assert.False(stillMulti);
            Assert.Equal("同一个", same);
        }

        [Fact]
        public void 写入每个对象一条变更但合成一条命令()
        {
            var left = new MultiLeft { Name = "左", Level = 1 };
            var right = new MultiRight { Name = "右", Level = 2 };
            var session = new PropertyModelSession(new object[] { left, right });
            PropertyPath name = PropertyPath.Root.AppendName("Name");

            Assert.True(session.SetValue(name, "新值"));
            Assert.Equal("新值", left.Name);
            Assert.Equal("新值", right.Name);

            // 一次写入只进一条命令。
            Assert.Equal(1, session.History.UndoCount);
            var batch = Assert.IsType<CompositeCommand>(session.History.PeekUndo);

            // 现场量取：命令里的变更条数等于对象个数。
            Assert.Equal(session.Selection.Count, batch.Count);

            // 一次撤销回滚整批。
            Assert.True(session.Undo());
            Assert.Equal("左", left.Name);
            Assert.Equal("右", right.Name);
        }

        [Fact]
        public void 多对象会话的树建在第一个根对象上()
        {
            var left = new MultiLeft { Name = "左" };
            var right = new MultiRight { Name = "右" };
            var session = new PropertyModelSession(new object[] { left, right });

            Assert.Same(left, session.Tree.Root.Value);
            Assert.Equal(session.Selection.Count, session.Accessors.Count);
        }

        private static int CountCommonProperties(MultiBase left, MultiBase right)
        {
            var builder = new DescriptorBuilder();
            var leftNames = new List<string>();
            foreach (PropertyDescriptor descriptor in builder.GetDescriptors(left))
            {
                leftNames.Add(descriptor.Name);
            }

            int common = 0;
            foreach (PropertyDescriptor descriptor in builder.GetDescriptors(right))
            {
                if (leftNames.Contains(descriptor.Name))
                {
                    common++;
                }
            }

            return common;
        }
    }
}
