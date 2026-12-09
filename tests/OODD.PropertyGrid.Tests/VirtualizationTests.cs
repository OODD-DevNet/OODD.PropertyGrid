// G 腿：虚拟化。
//
// 这份用例守的是"一万行也只造几十个控件"这条纪律。
// 期望值全部现场量取：可见行数、预取带行数、物化行数都在断言当下从网格上读，
// 断言的是"物化区间 = 可见区间 ± 预取带"这条关系，而不是某个写死的行数。

using System;
using OODD.PropertyModel;
using Xunit;

namespace OODD.PropertyGrid.Tests
{
    public sealed class VirtualizationTests
    {
        private const int ItemCount = 10000;

        /// <summary>不截断子节点数量的边界参数：一万条要全部成为行。</summary>
        private static PropertyModelOptions UnlimitedChildren()
        {
            return new PropertyModelOptions { MaxChildrenPerNode = 0 };
        }

        private static GridHarness MakeBigHarness()
        {
            var harness = new GridHarness(new BigModel(ItemCount), UnlimitedChildren());
            harness.Grid.SetExpanded(PropertyPath.Root.AppendName("Items"), true);
            harness.Render();
            return harness;
        }

        [Fact]
        public void 一万行只物化可见窗口加两侧预取带()
        {
            using GridHarness harness = MakeBigHarness();

            int total = harness.Grid.Rows.Count;
            int visible = harness.Grid.Window.VisibleRowCount;
            int overscan = harness.Grid.Options.OverscanRows;
            int materialized = harness.Grid.MaterializedRowCount;

            // 行数：一万条 + 集合本身 + 标题。
            Assert.Equal(ItemCount + 2, total);

            // 物化行数不能等于总行数——那就没有虚拟化。
            Assert.True(materialized < total,
                "物化行数 " + materialized + " 不该等于总行数 " + total);

            // 物化区间 = 可见区间向两侧各扩预取带。
            Assert.True(materialized >= visible,
                "物化行数 " + materialized + " 不该少于可见行数 " + visible);
            Assert.True(materialized <= visible + 2 * overscan + 1,
                "物化行数 " + materialized + " 超过可见行数 " + visible + " 加两侧预取带 " + overscan);

            // 物化区间的边界上确实有行控件（区间两端不是空的）。
            Assert.NotNull(harness.Grid.RowWidgetAt(harness.Grid.Window.FirstMaterializedRow));
            Assert.NotNull(harness.Grid.RowWidgetAt(harness.Grid.Window.LastMaterializedRow));
        }

        [Fact]
        public void 滚到中间物化区间跟着走()
        {
            using GridHarness harness = MakeBigHarness();

            int total = harness.Grid.Rows.Count;
            float rowHeight = harness.Grid.Options.RowHeight;
            int overscan = harness.Grid.Options.OverscanRows;

            harness.Grid.ScrollTo(total * rowHeight * 0.5f);
            harness.Render();

            int visible = harness.Grid.Window.VisibleRowCount;
            int materialized = harness.Grid.MaterializedRowCount;
            int expectedFirstVisible = (int)(harness.Grid.ScrollOffset / rowHeight);

            Assert.Equal(expectedFirstVisible, harness.Grid.Window.FirstVisibleRow);
            Assert.Equal(Math.Max(0, expectedFirstVisible - overscan), harness.Grid.Window.FirstMaterializedRow);
            Assert.True(materialized <= visible + 2 * overscan + 1,
                "滚到中间后物化行数 " + materialized + " 超过了可见行数加预取带");

            // 中间的行确实被物化了，而且第一行不是第 0 行。
            Assert.NotNull(harness.Grid.RowWidgetAt(expectedFirstVisible));
            Assert.True(harness.Grid.Window.FirstMaterializedRow > 0);
        }

        [Fact]
        public void 滚回顶部物化区间恢复原位()
        {
            using GridHarness harness = MakeBigHarness();

            harness.Grid.ScrollTo(5000f * harness.Grid.Options.RowHeight);
            harness.Render();
            int middle = harness.Grid.Window.FirstMaterializedRow;

            harness.Grid.ScrollTo(0f);
            harness.Render();

            Assert.Equal(0, harness.Grid.Window.FirstMaterializedRow);
            Assert.True(middle > 0, "中途的物化起点本该不在 0");
            Assert.NotNull(harness.Grid.RowWidgetAt(0));
        }

        [Fact]
        public void 物化区间不越过首尾()
        {
            using GridHarness harness = MakeBigHarness();

            // 顶部：预取带被首行夹住。
            Assert.Equal(0, harness.Grid.Window.FirstMaterializedRow);
            Assert.True(harness.Grid.Window.LastMaterializedRow < harness.Grid.Rows.Count);

            // 底部：同样被末行夹住。
            harness.Grid.ScrollTo(float.MaxValue);
            harness.Render();

            Assert.Equal(harness.Grid.Rows.Count - 1, harness.Grid.Window.LastMaterializedRow);
            Assert.True(harness.Grid.Window.FirstMaterializedRow >= 0);
        }
    }
}
