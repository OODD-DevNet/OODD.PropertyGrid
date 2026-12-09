// G 腿：行投影与网格的联动。
//
// 折叠、搜索、分类三种投影都是"同一个投影器的不同参数"，
// 这份用例守的是：网格改了投影参数，行数组立刻跟着变，而且变的是该变的那部分。

using System;
using System.Collections.Generic;
using OODD.PropertyModel;
using Xunit;

namespace OODD.PropertyGrid.Tests
{
    public sealed class ProjectionTests
    {
        private static PropertyPath PathOf(string name)
        {
            return PropertyPath.Root.AppendName(name);
        }

        private static List<string> Names(GridHarness harness)
        {
            var names = new List<string>();
            for (int i = 0; i < harness.Grid.Rows.Count; i++)
            {
                PropertyRow row = harness.Grid.Rows[i];
                if (!row.IsGroupHeader) names.Add(row.DisplayName);
            }

            return names;
        }

        [Fact]
        public void 折叠子节点它的子行从投影里消失()
        {
            using var harness = new GridHarness(new SampleModel());
            harness.Render();

            // 展开后子对象的子属性（Text）才进投影；折叠的是它的子树，不是它自己。
            harness.Grid.SetExpanded(PathOf("Child"), true);
            harness.Render();

            List<string> expanded = Names(harness);
            Assert.Contains("子对象", expanded);
            Assert.Contains("Text", expanded);

            harness.Grid.SetExpanded(PathOf("Child"), false);
            harness.Render();

            List<string> after = Names(harness);
            Assert.DoesNotContain("Text", after);
            Assert.Contains("子对象", after);
            Assert.Contains("名称", after);
            Assert.False(harness.Session.Tree.IsExpanded(PathOf("Child")));
        }

        [Fact]
        public void 展开子节点它的行回到投影里()
        {
            using var harness = new GridHarness(new SampleModel());
            harness.Grid.SetExpanded(PathOf("Child"), false);
            harness.Render();

            int collapsed = harness.Grid.Rows.Count;

            harness.Grid.SetExpanded(PathOf("Child"), true);
            harness.Render();

            Assert.True(harness.Grid.Rows.Count > collapsed,
                "展开后行数 " + harness.Grid.Rows.Count + " 本该多于折叠时的 " + collapsed);
            Assert.Contains("子对象", Names(harness));
            Assert.True(harness.Session.Tree.IsExpanded(PathOf("Child")));
        }

        [Fact]
        public void 搜索只留下命中的行()
        {
            using var harness = new GridHarness(new SampleModel());
            harness.Render();

            int all = harness.Grid.Rows.Count;

            harness.Grid.SearchText = "Count";
            harness.Render();

            List<string> names = Names(harness);
            Assert.True(harness.Grid.Rows.Count < all, "搜索后行数不该还是 " + all);
            Assert.Contains("数量", names);
            Assert.DoesNotContain("名称", names);

            // 清空搜索后回到全量。
            harness.Grid.SearchText = string.Empty;
            harness.Render();
            Assert.Equal(all, harness.Grid.Rows.Count);
        }

        [Fact]
        public void 分类模式插入分类标题行()
        {
            using var harness = new GridHarness(new SampleModel());
            harness.Render();

            int flat = harness.Grid.Rows.Count;
            int flatHeaders = 0;
            for (int i = 0; i < harness.Grid.Rows.Count; i++)
            {
                if (harness.Grid.Rows[i].IsGroupHeader) flatHeaders++;
            }

            Assert.Equal(0, flatHeaders);

            harness.Grid.GroupByCategory = true;
            harness.Render();

            int headers = 0;
            var names = new List<string>();
            for (int i = 0; i < harness.Grid.Rows.Count; i++)
            {
                PropertyRow row = harness.Grid.Rows[i];
                if (row.IsGroupHeader)
                {
                    headers++;
                    names.Add(row.GroupName ?? string.Empty);
                }
            }

            Assert.True(headers > 0, "分类模式下本该出现分类标题行");
            Assert.True(harness.Grid.Rows.Count > flat, "分类模式多出标题行，行数该变多");
            Assert.Contains("常规", names);
            Assert.Contains("高级", names);
            Assert.Equal(RowFlattenMode.Category, harness.Session.Rows.Options.Mode);
        }

        [Fact]
        public void 分类标题行不占用值格()
        {
            using var harness = new GridHarness(new SampleModel());
            harness.Grid.GroupByCategory = true;
            harness.Render();

            for (int i = 0; i < harness.Grid.Rows.Count; i++)
            {
                PropertyRow row = harness.Grid.Rows[i];
                if (!row.IsGroupHeader) continue;
                PropertyGridRowWidget? widget = harness.Grid.RowWidgetAt(i);
                if (widget == null) continue;
                Assert.Null(widget.Editor);
            }
        }

        [Fact]
        public void 描述面板显示当前选中行的描述()
        {
            using var harness = new GridHarness(new SampleModel());
            harness.Render();

            int nameIndex = IndexOfDisplayName(harness, "名称");
            Assert.True(nameIndex >= 0);

            harness.Grid.ActiveRowIndex = nameIndex;
            harness.Render();

            Assert.Equal("对象的名称。", harness.Grid.DescriptionText);
        }

        private static int IndexOfDisplayName(GridHarness harness, string displayName)
        {
            for (int i = 0; i < harness.Grid.Rows.Count; i++)
            {
                if (!harness.Grid.Rows[i].IsGroupHeader && harness.Grid.Rows[i].DisplayName == displayName) return i;
            }

            return -1;
        }
    }
}
