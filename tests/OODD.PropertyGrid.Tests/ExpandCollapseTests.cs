// G 腿：展开与折叠。
//
// 三条纪律：
//   1. 展开状态的事实来源是属性树（session.Tree.IsExpanded），不是网格自己另记一份——
//      断言必须打在模型上，否则"网格自己记了一份"这种假实现也能通过。
//   2. 箭头的位置由行控件在排版时算好（Label.ArrowBounds，内容坐标）；
//      点它时要换算成表面坐标（内容 y 减滚动偏移），别在命中路径上重算几何。
//   3. 键盘的左右键与点箭头是同一条路：都走 SetExpanded。

using System;
using SkiaSharp;
using OODD.PropertyModel;
using OODD.Ui;
using Xunit;

namespace OODD.PropertyGrid.Tests
{
    public sealed class ExpandCollapseTests
    {
        private static PropertyPath PathOf(string name)
        {
            return PropertyPath.Root.AppendName(name);
        }

        private static int IndexOfDisplayName(GridHarness harness, string displayName)
        {
            for (int i = 0; i < harness.Grid.Rows.Count; i++)
            {
                if (!harness.Grid.Rows[i].IsGroupHeader && harness.Grid.Rows[i].DisplayName == displayName) return i;
            }

            return -1;
        }

        /// <summary>点某一行的展开箭头（箭头在内容坐标里，换算到表面上再点）。</summary>
        private static void ClickArrow(GridHarness harness, int rowIndex)
        {
            PropertyGridRowWidget? widget = harness.Grid.RowWidgetAt(rowIndex);
            Assert.NotNull(widget);
            SKRectAssert.NotEmpty(widget!.Label.ArrowBounds);

            SKRect arrow = widget.Label.ArrowBounds;
            float offset = harness.Grid.ScrollOffset;
            float x = arrow.Left + arrow.Width * 0.5f;
            float y = arrow.Top + arrow.Height * 0.5f - offset;
            harness.Click(x, y);
        }

        [Fact]
        public void 点箭头把这一行展开()
        {
            using var harness = new GridHarness(new SampleModel());
            harness.Render();

            int index = IndexOfDisplayName(harness, "子对象");
            Assert.True(index >= 0);
            Assert.False(harness.Session.Tree.IsExpanded(PathOf("Child")));

            ClickArrow(harness, index);
            harness.Render();

            Assert.True(harness.Session.Tree.IsExpanded(PathOf("Child")));
        }

        [Fact]
        public void 再点一次箭头把它收起来()
        {
            using var harness = new GridHarness(new SampleModel());
            harness.Render();

            int index = IndexOfDisplayName(harness, "子对象");

            ClickArrow(harness, index);
            harness.Render();
            Assert.True(harness.Session.Tree.IsExpanded(PathOf("Child")));

            ClickArrow(harness, index);
            harness.Render();
            Assert.False(harness.Session.Tree.IsExpanded(PathOf("Child")));
        }

        [Fact]
        public void 展开之后子行的值格也跟着出现()
        {
            using var harness = new GridHarness(new SampleModel());
            harness.Render();

            int index = IndexOfDisplayName(harness, "子对象");
            int before = harness.Grid.Rows.Count;

            ClickArrow(harness, index);
            harness.Render();

            Assert.True(harness.Grid.Rows.Count > before,
                "展开后行数 " + harness.Grid.Rows.Count + " 本该多于 " + before);
        }

        [Fact]
        public void 右方向键展开左方向键收起()
        {
            using var harness = new GridHarness(new SampleModel());
            harness.Render();

            int index = IndexOfDisplayName(harness, "子对象");
            harness.Grid.ActiveRowIndex = index;
            harness.Render();

            harness.Key(new KeyInfo(OODD.Ui.KeyAction.Right));
            Assert.True(harness.Session.Tree.IsExpanded(PathOf("Child")));

            harness.Key(new KeyInfo(OODD.Ui.KeyAction.Left));
            Assert.False(harness.Session.Tree.IsExpanded(PathOf("Child")));
        }

        [Fact]
        public void 左方向键在收着的行上退到父行()
        {
            using var harness = new GridHarness(new SampleModel());
            harness.Render();

            harness.Grid.SetExpanded(PathOf("Child"), true);
            harness.Render();

            int childIndex = IndexOfDisplayName(harness, "Text");
            Assert.True(childIndex >= 0);

            harness.Grid.ActiveRowIndex = childIndex;
            harness.Render();

            harness.Key(new KeyInfo(OODD.Ui.KeyAction.Left));

            int parentIndex = IndexOfDisplayName(harness, "子对象");
            Assert.Equal(parentIndex, harness.Grid.ActiveRowIndex);
        }

        [Fact]
        public void 展开状态写在会话的树上()
        {
            using var harness = new GridHarness(new SampleModel());
            harness.Render();

            int index = IndexOfDisplayName(harness, "子对象");
            ClickArrow(harness, index);
            harness.Render();

            // 换一个会话读同一棵树上的状态，是一致的（网格没有自己另记一份）。
            Assert.True(harness.Session.Tree.IsExpanded(PathOf("Child")));
            Assert.True(harness.Grid.Rows[index].IsExpanded);
        }
    }

    /// <summary>像素矩形的小断言集。</summary>
    internal static class SKRectAssert
    {
        internal static void NotEmpty(SkiaSharp.SKRect rect)
        {
            Assert.True(rect.Width > 0f && rect.Height > 0f,
                "矩形不该是空的：left=" + rect.Left + " top=" + rect.Top
                + " right=" + rect.Right + " bottom=" + rect.Bottom);
        }
    }
}
