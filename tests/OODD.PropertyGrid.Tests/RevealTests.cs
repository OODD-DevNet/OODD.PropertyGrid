// G 腿：Reveal——外部定位器要用的"把深层属性翻出来摆到眼前"。
//
// 这条 API 消费 PropertyNodeTree.ExpandTo（此前零网格消费者），
// 把"逐级展开祖先 → 重算投影 → 选中 → 滚进视口"收成一次调用。
// 判据全部现场量取：投影行数、选中下标、滚动偏移、物化窗口。

using System;
using System.Collections.Generic;
using OODD.PropertyModel;
using Xunit;

namespace OODD.PropertyGrid.Tests
{
    public sealed class RevealTests
    {
        private sealed class LeafModel
        {
            public string Value { get; set; } = "leaf";
        }

        private sealed class MiddleModel
        {
            public LeafModel Leaf { get; } = new LeafModel();
        }

        private sealed class DeepModel
        {
            // 先铺一屏放不下的行，再放深层对象——"滚进视口"才有可观察的位移。
            public string Filler0 { get; set; } = "";
            public string Filler1 { get; set; } = "";
            public string Filler2 { get; set; } = "";
            public string Filler3 { get; set; } = "";
            public string Filler4 { get; set; } = "";
            public string Filler5 { get; set; } = "";
            public string Filler6 { get; set; } = "";
            public string Filler7 { get; set; } = "";
            public string Filler8 { get; set; } = "";
            public string Filler9 { get; set; } = "";
            public string Filler10 { get; set; } = "";
            public string Filler11 { get; set; } = "";
            public string Filler12 { get; set; } = "";
            public string Filler13 { get; set; } = "";
            public string Filler14 { get; set; } = "";
            public string Filler15 { get; set; } = "";
            public string Filler16 { get; set; } = "";
            public string Filler17 { get; set; } = "";
            public string Filler18 { get; set; } = "";
            public string Filler19 { get; set; } = "";
            public MiddleModel Inner { get; } = new MiddleModel();
        }

        private static int IndexOf(GridHarness harness, PropertyPath path)
        {
            for (int i = 0; i < harness.Grid.Rows.Count; i++)
            {
                if (!harness.Grid.Rows[i].IsGroupHeader && harness.Grid.Rows[i].Path.Equals(path)) return i;
            }

            return -1;
        }

        private static PropertyPath LeafPath()
        {
            return PropertyPath.Root.AppendName("Inner").AppendName("Leaf").AppendName("Value");
        }

        [Fact]
        public void 揭示深层路径_逐级展开_选中并滚进视口()
        {
            var model = new DeepModel();
            using var harness = new GridHarness(model);
            harness.Render();

            // 正对照：揭示前，深层行根本不在投影里——等下的"出现在投影里"才有区分度。
            Assert.Equal(-1, IndexOf(harness, LeafPath()));

            bool revealed = harness.Grid.Reveal(LeafPath());
            Assert.True(revealed, "存在的路径必须揭示成功");

            int index = IndexOf(harness, LeafPath());
            Assert.True(index > 0, "展开祖先之后该行必须在投影里，实际下标=" + index);
            Assert.Equal(index, harness.Grid.ActiveRowIndex);

            // 滚进视口：视口必须真的挪过（行数远超一屏），且该行被物化出来。
            Assert.True(harness.Grid.ScrollOffset > 0f,
                        "深层行在折叠行之外，视口必须滚过，实际偏移=" + harness.Grid.ScrollOffset);
            harness.Render();
            Assert.NotNull(harness.Grid.RowWidgetAt(index));
        }

        [Fact]
        public void 揭示不存在的路径_返回false且界面原样不动()
        {
            using var harness = new GridHarness(new DeepModel());
            harness.Render();

            PropertyPath ghost = PropertyPath.Root.AppendName("Inner").AppendName("Nope");
            Assert.False(harness.Grid.Reveal(ghost));
            Assert.Equal(-1, harness.Grid.ActiveRowIndex);
            Assert.Equal(0f, harness.Grid.ScrollOffset);
        }
    }
}
