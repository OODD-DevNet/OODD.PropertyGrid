// 真机缺陷「下拉框有时候无法展开」的复现与回归。
//
// 输入总闸 UiEventHandler.OnPointerDown 在弹层 IsOpen 时有一条契约：
// 点在弹层外面就「收层 + 吃掉这一击」（防止点空白误触底层控件，见
// UiEventHandlerContractTests.PointerDownOutsideAnOpenPopup_ClosesIt_AndEatsTheClick）。
// 但它没区分「点空白」和「点另一个下拉格」——后者同样算落在弹层矩形外，
// 于是用户从 A 下拉直接点 B 下拉，第一下永远只是把 A 关掉、什么都没打开，
// 得再点一次 B 才开。真机观感就是「下拉框有时候点不开」。
//
// 本组用例钉住：落点是另一个能开弹层的格时，这一击要接着派发过去（一次点击切换）；
// 落点是普通文本格/空白时仍按既有契约吞掉（正对照，不许把契约改坏）。

using System.ComponentModel;
using OODD.Ui.Editors;
using SkiaSharp;
using Xunit;

namespace OODD.PropertyGrid.Tests
{
    /// <summary>弹层开着时切到另一个下拉格。</summary>
    public sealed class DropdownExpandTests
    {
        /// <summary>
        /// 两个下拉格隔得足够远：A 的候选项弹层挂在 A 下方，
        /// 不能盖住 B —— 否则点 B 等于点弹层选项，测的就不是"点外面"了。
        /// </summary>
        public sealed class TwoDropsModel
        {
            /// <summary>前一个下拉。</summary>
            [DisplayName("前下拉")]
            public Mode First { get; set; } = Mode.Normal;

            /// <summary>间隔行一。</summary>
            [DisplayName("间隔一")]
            public string Gap1 { get; set; } = "1";

            /// <summary>间隔行二。</summary>
            [DisplayName("间隔二")]
            public string Gap2 { get; set; } = "2";

            /// <summary>间隔行三。</summary>
            [DisplayName("间隔三")]
            public string Gap3 { get; set; } = "3";

            /// <summary>间隔行四。</summary>
            [DisplayName("间隔四")]
            public string Gap4 { get; set; } = "4";

            /// <summary>间隔行五。</summary>
            [DisplayName("间隔五")]
            public string Gap5 { get; set; } = "5";

            /// <summary>间隔行六。</summary>
            [DisplayName("间隔六")]
            public string Gap6 { get; set; } = "6";

            /// <summary>后一个下拉。</summary>
            [DisplayName("后下拉")]
            public Mode Second { get; set; } = Mode.Fast;
        }

        private static int RowOf(GridHarness harness, string displayName)
        {
            for (int i = 0; i < harness.Grid.Rows.Count; i++)
            {
                if (!harness.Grid.Rows[i].IsGroupHeader && harness.Grid.Rows[i].DisplayName == displayName) return i;
            }

            return -1;
        }

        private static SKPoint ValuePoint(GridHarness harness, int row)
        {
            var widget = harness.Grid.RowWidgetAt(row);
            Assert.NotNull(widget);
            var editor = widget!.Editor;
            Assert.NotNull(editor);
            SKRect rect = editor!.Bounds;
            return new SKPoint(rect.Right - 1f, rect.MidY - harness.Grid.ScrollOffset);
        }

        private static void ClickValue(GridHarness harness, int row)
        {
            SKPoint point = ValuePoint(harness, row);
            harness.Click(point.X, point.Y);
            harness.Render();
        }

        [Fact]
        public void 弹层开着时点另一个下拉格_一次点击就打开新层()
        {
            var model = new TwoDropsModel();
            using var harness = new GridHarness(model, height: 900);
            harness.Render();

            int first = RowOf(harness, "前下拉");
            int second = RowOf(harness, "后下拉");
            Assert.True(first >= 0 && second >= 0, "两条下拉行没投影出来，这条用例没有区分度");
            SKPoint secondPoint = ValuePoint(harness, second);

            ClickValue(harness, first);
            Assert.True(harness.Events.Popups.IsOpen, "取证前提：A 下拉已开");
            var firstContent = harness.Events.Popups.Content;
            Assert.NotNull(firstContent);
            Assert.False(firstContent!.SurfaceBounds.Contains(secondPoint),
                "取证前提：B 不在 A 的候选项弹层内，这一击才算「点外面」");

            ClickValue(harness, second);

            Assert.True(harness.Events.Popups.IsOpen, "从 A 直接点 B，这一击不该被吃掉");
            Assert.NotSame(firstContent, harness.Events.Popups.Content);
        }

        [Fact]
        public void 弹层开着时点普通文本格_这一击照常被吃掉_正对照()
        {
            // 修法只该放行「另一个能开弹层的格」，不许把「点外面吞点击」的契约一起改掉。
            var model = new SampleModel();
            using var harness = new GridHarness(model, height: 900);
            harness.Render();

            int mode = RowOf(harness, "模式");
            int name = RowOf(harness, "名称");
            Assert.True(mode >= 0 && name >= 0);

            ClickValue(harness, mode);
            Assert.True(harness.Events.Popups.IsOpen, "取证前提：下拉已开");

            ClickValue(harness, name);

            Assert.False(harness.Events.Popups.IsOpen);
            var nameEditor = (TextEditor)harness.Grid.GetEditor(name)!;
            Assert.False(nameEditor.IsEditing, "被吃掉的这一击不该顺便把文本格点进编辑态");
        }

        [Fact]
        public void 弹层关着时点下拉_照常打开_正对照()
        {
            // 正对照：无残留弹层时，第一次点击本来就能开；不能为了修切换把这条弄坏。
            var model = new SampleModel();
            using var harness = new GridHarness(model, height: 900);
            harness.Render();

            int mode = RowOf(harness, "模式");
            Assert.True(mode >= 0);

            ClickValue(harness, mode);

            Assert.True(harness.Events.Popups.IsOpen);
            Assert.NotNull(harness.Events.Popups.Content);
        }

        [Fact]
        public void 编辑文本格后直接点下拉_弹层照常打开()
        {
            // 编辑态切换会触发 SetActiveRow → 提交 → ReProject；锚点行控件不能被重建弄失效。
            var model = new SampleModel();
            using var harness = new GridHarness(model, height: 900);
            harness.Render();

            int name = RowOf(harness, "名称");
            int mode = RowOf(harness, "模式");
            Assert.True(name >= 0 && mode >= 0);

            ClickValue(harness, name);
            var editor = (TextEditor)harness.Grid.GetEditor(name)!;
            editor.Cell.SelectAll();
            harness.Type("new-name");

            ClickValue(harness, mode);

            Assert.Equal("new-name", model.Name);
            Assert.True(harness.Events.Popups.IsOpen, "从编辑态直接点下拉也要一次就开");
        }
    }
}
