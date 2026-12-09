using System;
using System.Collections.Generic;
using Xunit;

namespace OODD.PropertyModel.Tests
{
    /// <summary>
    /// 验收领域三：行投影（文档 6.3）。
    /// 折叠、搜索、分组是同一份 flatten 的不同投影。
    /// </summary>
    public sealed class GapRowProjectionTests
    {
        [Fact]
        public void 未展开的节点不出现在行里展开后出现且缩进递增()
        {
            var session = new PropertyModelSession(CreateRoot());

            PropertyPath child = PropertyPath.Root.AppendName("Child");
            PropertyPath leaf = child.AppendName("Leaf");
            PropertyPath other = child.AppendName("Other");

            var flattener = new RowFlattener(session.Tree);
            IReadOnlyList<PropertyRow> collapsed = flattener.Flatten();

            // 未展开的子节点不占行。
            Assert.False(HasRow(collapsed, leaf));
            Assert.False(HasRow(collapsed, other));
            Assert.True(HasRow(collapsed, child));

            int collapsedCount = collapsed.Count;

            session.Tree.SetExpanded(child, true);
            IReadOnlyList<PropertyRow> expanded = flattener.Flatten();

            // 展开后出现，且缩进比父行深一层。
            Assert.True(HasRow(expanded, leaf));
            Assert.True(HasRow(expanded, other));
            Assert.True(expanded.Count > collapsedCount);

            int childDepth = DepthOf(expanded, child);
            int leafDepth = DepthOf(expanded, leaf);
            Assert.Equal(childDepth + 1, leafDepth);
        }

        [Fact]
        public void 回缩后行数复原()
        {
            var session = new PropertyModelSession(CreateRoot());
            PropertyPath child = PropertyPath.Root.AppendName("Child");

            var flattener = new RowFlattener(session.Tree);
            int before = flattener.Flatten().Count;

            session.Tree.SetExpanded(child, true);
            int expanded = flattener.Flatten().Count;
            Assert.True(expanded > before);

            session.Tree.SetExpanded(child, false);
            int after = flattener.Flatten().Count;

            Assert.Equal(before, after);
        }

        [Fact]
        public void 搜索命中路径这一路()
        {
            IReadOnlyList<PropertyRow> rows = Search("PathNeedle");

            // 显示名、分类、描述都不含这个词，能命中只可能靠路径。
            Assert.Single(rows);
            Assert.Equal(PropertyPath.Root.AppendName("PathNeedle"), rows[0].Path);
        }

        [Fact]
        public void 搜索命中显示名这一路()
        {
            IReadOnlyList<PropertyRow> rows = Search("ZephyrDisplay");

            Assert.Single(rows);
            Assert.Equal(PropertyPath.Root.AppendName("DisplayNeedle"), rows[0].Path);
        }

        [Fact]
        public void 搜索命中分类这一路()
        {
            IReadOnlyList<PropertyRow> rows = Search("ZephyrCategory");

            Assert.Single(rows);
            Assert.Equal(PropertyPath.Root.AppendName("CategoryNeedle"), rows[0].Path);
        }

        [Fact]
        public void 搜索命中描述这一路()
        {
            IReadOnlyList<PropertyRow> rows = Search("ZephyrDescription");

            Assert.Single(rows);
            Assert.Equal(PropertyPath.Root.AppendName("DescriptionNeedle"), rows[0].Path);
        }

        [Fact]
        public void 多词搜索是并且关系()
        {
            // 两个词都命中。
            IReadOnlyList<PropertyRow> both = Search("ZephyrTag AlphaWord");
            Assert.Single(both);
            Assert.Equal(PropertyPath.Root.AppendName("BothNeedle"), both[0].Path);

            // 只命中一个词的不算命中。
            IReadOnlyList<PropertyRow> one = Search("ZephyrTag");
            Assert.Equal(2, one.Count);
            Assert.Contains(one, row => row.Path.Equals(PropertyPath.Root.AppendName("BothNeedle")));
            Assert.Contains(one, row => row.Path.Equals(PropertyPath.Root.AppendName("OneNeedle")));
        }

        [Fact]
        public void 搜索命中会自动展开祖先()
        {
            var session = new PropertyModelSession(CreateRoot());

            PropertyPath child = PropertyPath.Root.AppendName("Child");
            PropertyPath leaf = child.AppendName("Leaf");

            // 前提：叶子在没展开的子树里。
            Assert.False(session.Tree.IsExpanded(child));
            Assert.Null(session.Tree.Find(leaf));

            var flattener = new RowFlattener(session.Tree, new RowFlattenOptions { SearchText = "DeepHit" });
            IReadOnlyList<PropertyRow> rows = flattener.Flatten();

            // 祖先与命中项都在行里，隐藏的子树被物化了。
            Assert.True(HasRow(rows, child));
            Assert.True(HasRow(rows, leaf));
            Assert.NotNull(session.Tree.Find(leaf));
        }

        [Fact]
        public void 不物化隐藏子树时搜索看不到深处的命中项()
        {
            var session = new PropertyModelSession(CreateRoot());

            var flattener = new RowFlattener(session.Tree, new RowFlattenOptions
            {
                SearchText = "DeepHit",
                SearchMaterializesHidden = false,
            });

            IReadOnlyList<PropertyRow> rows = flattener.Flatten();

            // 对照上面那条：物化与否是"能不能搜到深处"的开关。
            Assert.Empty(rows);
        }

        [Fact]
        public void 分类投影在组前插入分类标题行()
        {
            var session = new PropertyModelSession(new GapCustomComponent());

            var flattener = new RowFlattener(session.Tree, new RowFlattenOptions { Mode = RowFlattenMode.Category });
            IReadOnlyList<PropertyRow> rows = flattener.Flatten();

            // 两个属性，一个有分类一个没有分类，所以只有一条标题行。
            Assert.Equal(3, rows.Count);

            PropertyRow header = rows[0];
            Assert.True(header.IsGroupHeader);
            Assert.Equal("契约分类", header.GroupName);

            PropertyRow member = rows[1];
            Assert.False(member.IsGroupHeader);
            Assert.Equal("契约分类", member.GroupName);
            Assert.Equal(PropertyPath.Root.AppendName("Title"), member.Path);
        }

        [Fact]
        public void 无分类的属性归到无名组不插标题行()
        {
            var session = new PropertyModelSession(new GapCustomComponent());

            var flattener = new RowFlattener(session.Tree, new RowFlattenOptions { Mode = RowFlattenMode.Category });
            IReadOnlyList<PropertyRow> rows = flattener.Flatten();

            PropertyRow unnamed = rows[2];
            Assert.False(unnamed.IsGroupHeader);
            Assert.True(string.IsNullOrEmpty(unnamed.GroupName));
            Assert.Equal(PropertyPath.Root.AppendName("Note"), unnamed.Path);
        }

        [Fact]
        public void 搜索为空时行集合等于自然顺序的完整集合()
        {
            var session = new PropertyModelSession(CreateRoot());
            ExpandAll(session.Tree);

            var flattener = new RowFlattener(session.Tree);
            IReadOnlyList<PropertyRow> rows = flattener.Flatten();

            // 现场量取：整棵树按自然顺序走一遍，得到的就是行集合。
            List<PropertyPath> expected = new List<PropertyPath>();
            Walk(session.Tree.Root, expected);

            Assert.Equal(expected.Count, rows.Count);
            for (int i = 0; i < expected.Count; i++)
            {
                Assert.Equal(expected[i], rows[i].Path);
            }

            // 阳性对照：搜索词为空（只有空白）与不搜索等价。
            var blank = new RowFlattener(session.Tree, new RowFlattenOptions { SearchText = "   " });
            IReadOnlyList<PropertyRow> blankRows = blank.Flatten();
            Assert.Equal(rows.Count, blankRows.Count);
            for (int i = 0; i < rows.Count; i++)
            {
                Assert.Equal(rows[i].Path, blankRows[i].Path);
            }
        }

        private static GapRowRoot CreateRoot()
        {
            return new GapRowRoot
            {
                Child = new GapRowChild { Leaf = "叶子", Other = "其它" },
            };
        }

        private static IReadOnlyList<PropertyRow> Search(string text)
        {
            var session = new PropertyModelSession(CreateRoot());
            var flattener = new RowFlattener(session.Tree, new RowFlattenOptions { SearchText = text });
            return flattener.Flatten();
        }

        private static bool HasRow(IReadOnlyList<PropertyRow> rows, PropertyPath path)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].Path.Equals(path))
                {
                    return true;
                }
            }

            return false;
        }

        private static int DepthOf(IReadOnlyList<PropertyRow> rows, PropertyPath path)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].Path.Equals(path))
                {
                    return rows[i].Depth;
                }
            }

            throw new Xunit.Sdk.XunitException("行集合里没有路径 " + path + " 对应的行。");
        }

        private static void ExpandAll(PropertyNodeTree tree)
        {
            tree.MaterializeDescendants();

            var pending = new Stack<PropertyNode>();
            pending.Push(tree.Root);
            while (pending.Count > 0)
            {
                PropertyNode node = pending.Pop();
                if (node.Children.Count > 0)
                {
                    tree.SetExpanded(node.Path, true);
                }

                for (int i = 0; i < node.Children.Count; i++)
                {
                    pending.Push(node.Children[i]);
                }
            }
        }

        private static void Walk(PropertyNode node, List<PropertyPath> result)
        {
            for (int i = 0; i < node.Children.Count; i++)
            {
                result.Add(node.Children[i].Path);
                Walk(node.Children[i], result);
            }
        }
    }
}
