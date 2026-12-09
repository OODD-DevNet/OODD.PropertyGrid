// U2 性能专项的独立回归：懒投影 + 搜索索引。
//
// 两份优化都必须配"关机制必 FAIL"的负对照，否则没法证明"快"是它们带来的：
//   1. 搜索索引：与"全量物化整棵树再逐节点匹配"的慢路径逐字比对，命中行集合必须一致。
//      索引写错 → 两集合不同 → 断言 FAIL。这是索引的负对照（也是它的正确性验收锚点）。
//   2. 懒投影：展开 1 万级集合后，物化节点数必须保持有界（远低于集合规模）；
//      关掉懒投影（UseLazyChildren=false）退回 eager 旧实现后，物化节点数退化为全集。
//      若有人把懒路径摘掉，第 2 条第一项断言会直接 FAIL。

using System;
using System.Collections.Generic;
using OODD.PropertyModel;
using Xunit;

namespace OODD.PropertyGrid.Tests
{
    public sealed class PerformanceRegressionTests
    {
        private static List<string> RowPaths(GridHarness harness)
        {
            var list = new List<string>();
            for (int i = 0; i < harness.Grid.Rows.Count; i++)
            {
                PropertyRow row = harness.Grid.Rows[i];
                if (!row.IsGroupHeader)
                {
                    list.Add(row.Path.ToString());
                }
            }

            list.Sort();
            return list;
        }

        // 搜索的"值"命中依赖完整集合，cap 默认 4096 会把 [9999] 截掉，
        // 这里显式关 cap，让索引与慢路径都能扫到目标条目。
        private static PropertyModelOptions Unlimited()
        {
            return new PropertyModelOptions { MaxChildrenPerNode = 0 };
        }

        [Fact]
        public void 搜索索引与全量慢路径命中行集合逐字一致()
        {
            const int count = 5000;
            const string term = "item-4999";

            using (var fast = new GridHarness(new BigModel(count), Unlimited()))
            {
                fast.Session.Rows.Options.UseSearchIndex = true;
                fast.Grid.SearchText = term;
                fast.Render();
                List<string> fastPaths = RowPaths(fast);

                using (var slow = new GridHarness(new BigModel(count), Unlimited()))
                {
                    slow.Session.Rows.Options.UseSearchIndex = false;
                    slow.Grid.SearchText = term;
                    slow.Render();
                    List<string> slowPaths = RowPaths(slow);

                    // 负对照的核心：索引若漏命中 / 误命中，两集合必不同。
                    Assert.Equal(slowPaths, fastPaths);

                    // 再锚一条已知命中，确认两份结果都不是"恰好都为空"。
                    bool hitPresent = false;
                    for (int i = 0; i < fastPaths.Count; i++)
                    {
                        if (fastPaths[i].Contains("[4999]") && fastPaths[i].EndsWith("Name"))
                        {
                            hitPresent = true;
                            break;
                        }
                    }

                    Assert.True(hitPresent,
                        "搜索 \"" + term + "\" 应当在 Items[4999].Name 上命中，实际行集合：" +
                        string.Join(", ", fastPaths));
                }
            }
        }

        [Fact]
        public void 关掉搜索索引退回慢路径结果仍一致()
        {
            // 反向：先走慢路径拿到基准，再确认关索引不影响结果（索引只是慢路径的等价加速）。
            const int count = 5000;

            using (var slow = new GridHarness(new BigModel(count), Unlimited()))
            {
                slow.Session.Rows.Options.UseSearchIndex = false;
                slow.Grid.SearchText = "item-1";
                slow.Render();
                List<string> slowPaths = RowPaths(slow);

                using (var fast = new GridHarness(new BigModel(count), Unlimited()))
                {
                    fast.Session.Rows.Options.UseSearchIndex = true;
                    fast.Grid.SearchText = "item-1";
                    fast.Render();
                    List<string> fastPaths = RowPaths(fast);

                    Assert.Equal(slowPaths, fastPaths);
                }
            }
        }

        [Fact]
        public void 懒投影_展开大集合_物化节点数保持有界()
        {
            const int count = 10000;
            using var harness = new GridHarness(new BigModel(count), Unlimited());
            harness.Render();

            PropertyPath itemsPath = PropertyPath.Root.AppendName("Items");
            harness.Grid.SetExpanded(itemsPath, true);
            harness.Render();

            int materialized = harness.Session.Tree.MaterializedNodeCount;
            Assert.True(materialized < 1000,
                "懒投影展开 " + count + " 子项后只该物化几十个节点，实际物化了 " + materialized +
                " 个——若接近集合规模说明懒投影没生效");
        }

        [Fact]
        public void 关掉懒投影_展开大集合_物化节点数退化为全集()
        {
            const int count = 10000;
            var options = Unlimited();
            options.UseLazyChildren = false;
            using var harness = new GridHarness(new BigModel(count), options);
            harness.Render();

            PropertyPath itemsPath = PropertyPath.Root.AppendName("Items");
            harness.Grid.SetExpanded(itemsPath, true);
            harness.Render();

            int materialized = harness.Session.Tree.MaterializedNodeCount;
            Assert.True(materialized >= count,
                "关掉懒投影后展开 " + count + " 子项，物化节点数应退化为全集（≥ " + count +
                "），实际 " + materialized + "——负对照失效");
        }
    }
}
