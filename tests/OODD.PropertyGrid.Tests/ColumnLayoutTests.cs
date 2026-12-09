// G 腿：两列布局的让步规则。
//
// 守的是这一句承诺：PropertyGridOptions.MinimumValueColumnWidth 的文档写着
// 「总宽不够时标签列让步，值列不被压没」。这条承诺原先只存在文档里——
// 布局代码从不读那个字段，窄面板上标签列照旧占满整行，值列宽度为零。
// 所以下面每条判据量的都是**排布之后**的真实矩形，不是选项的回显。
//
// 三条纪律与全仓一致：
//   1. 期望值现场量取：下限取 Options.MinimumValueColumnWidth，宽度取宿主表面宽，不写死数字；
//   2. 零/窄结果断言配正对照：说"标签列让了"的同批里，必须有一条"宽面板上标签列没让"；
//   3. 不启动任何 GUI：GridHarness 全程离屏。

using SkiaSharp;
using OODD.PropertyModel;
using Xunit;

namespace OODD.PropertyGrid.Tests
{
    public sealed class ColumnLayoutTests
    {
        /// <summary>取第一格已经物化出编辑器的行。</summary>
        private static PropertyGridRowWidget FirstRowWithEditor(PropertyGridWidget grid)
        {
            for (int i = 0; i < grid.Rows.Count; i++)
            {
                PropertyGridRowWidget? row = grid.RowWidgetAt(i);
                if (row != null && row.Editor != null && !row.Row.IsGroupHeader) return row;
            }

            throw new Xunit.Sdk.XunitException("投影里没有物化出编辑器的行，取样前提不成立");
        }

        /// <summary>
        /// 窄到放不下时，值列仍拿到它的下限宽，标签列吃掉剩下的让步。
        /// </summary>
        [Fact]
        public void 窄面板下值列保住下限_标签列让步()
        {
            const int SurfaceWidth = 140;
            using GridHarness harness = new GridHarness(new SampleModel(), null, SurfaceWidth, 320);
            PropertyGridWidget grid = harness.Grid;
            harness.Render();

            PropertyGridRowWidget row = FirstRowWithEditor(grid);
            float minimumValue = grid.Options.MinimumValueColumnWidth;
            float labelWanted = grid.Options.LabelColumnWidth;

            // 前提：这台取样上"想要的标签列宽 + 值列下限"确实放不下，否则这条判据什么都没测。
            Assert.True(labelWanted + minimumValue > SurfaceWidth,
                $"前提不成立：{labelWanted}+{minimumValue} 在 {SurfaceWidth} 宽的面板上本来就放得下");

            SKRect value = row.Editor!.Bounds;
            SKRect label = row.Label.Bounds;

            Assert.True(value.Width >= minimumValue - 0.5f,
                $"值列被压没了：宽={value.Width} 下限={minimumValue} rect={value}");
            Assert.True(label.Width < labelWanted,
                $"标签列没让步：宽={label.Width} 想要={labelWanted}");
            Assert.True(label.Width > 0f, $"标签列让步过头压成了零宽：{label}");
            Assert.Equal(0f, label.Left, 3);
            Assert.Equal(SurfaceWidth, value.Right, 1);
        }

        /// <summary>上面那条的正对照：宽面板上一切照旧，标签列按设定值占位、不让步。</summary>
        [Fact]
        public void 宽面板下标签列按设定值生效_没有让步()
        {
            const int SurfaceWidth = 420;
            using GridHarness harness = new GridHarness(new SampleModel(), null, SurfaceWidth, 320);
            PropertyGridWidget grid = harness.Grid;
            harness.Render();

            PropertyGridRowWidget row = FirstRowWithEditor(grid);

            Assert.Equal(grid.Options.LabelColumnWidth, row.Label.Bounds.Width, 3);
            Assert.True(row.Editor!.Bounds.Width > grid.Options.MinimumValueColumnWidth,
                $"正对照塌了：宽面板上值列只有 {row.Editor!.Bounds.Width}");
        }

        /// <summary>
        /// 下限不是写死的 48：调用方改成更宽的下限，布局跟着改。
        /// 这条专门堵"字段读了但用的是常量"这一类假接线。
        /// </summary>
        [Fact]
        public void 自定义的值列下限同样被尊重()
        {
            const int SurfaceWidth = 200;
            const float CustomMinimum = 100f;
            using GridHarness harness = new GridHarness(new SampleModel(), null, SurfaceWidth, 320);
            PropertyGridWidget grid = harness.Grid;
            grid.Options.MinimumValueColumnWidth = CustomMinimum;
            harness.Render();

            PropertyGridRowWidget row = FirstRowWithEditor(grid);

            Assert.True(row.Editor!.Bounds.Width >= CustomMinimum - 0.5f,
                $"自定义下限没生效：值列宽={row.Editor!.Bounds.Width} 下限={CustomMinimum}");
            Assert.True(row.Label.Bounds.Width < SurfaceWidth - CustomMinimum + 0.5f,
                $"标签列没为自定义下限让步：{row.Label.Bounds.Width}");
        }

        /// <summary>
        /// 分隔条必须画在真实的两列分界上。
        /// 布局让步之后 Options.LabelColumnWidth 只是"想要多宽"，分界是实际排出来的那条线；
        /// 两者不一致时用户拖的就是空气。
        /// </summary>
        [Fact]
        public void 窄面板下分隔条落在真实分界上()
        {
            const int SurfaceWidth = 140;
            using GridHarness harness = new GridHarness(new SampleModel(), null, SurfaceWidth, 320);
            PropertyGridWidget grid = harness.Grid;
            harness.Render();

            PropertyGridRowWidget row = FirstRowWithEditor(grid);
            float boundary = row.Label.Bounds.Right;

            Assert.True(boundary < grid.Options.LabelColumnWidth,
                $"取样前提塌了：这一行没发生让步，分界={boundary} 想要={grid.Options.LabelColumnWidth}");
            Assert.Equal(boundary, grid.Splitter.Bounds.MidX, 1);
        }

        /// <summary>正对照：宽面板上分界就等于设定宽度，分隔条也落在那里。</summary>
        [Fact]
        public void 宽面板下分隔条落在设定宽度上()
        {
            const int SurfaceWidth = 420;
            using GridHarness harness = new GridHarness(new SampleModel(), null, SurfaceWidth, 320);
            PropertyGridWidget grid = harness.Grid;
            harness.Render();

            Assert.Equal(grid.Options.LabelColumnWidth, grid.Splitter.Bounds.MidX, 1);
        }
    }
}
