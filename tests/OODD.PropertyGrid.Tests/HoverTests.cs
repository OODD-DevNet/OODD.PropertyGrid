// 悬停高亮在指针离开网格后必须清掉：这是真实控件 MouseLeave 的语义。
//
// 复现并锁死之前的一个视觉残留——指针移出网格（移到控件外，HitTest 返回 null）后，
// 最后悬停那一行的高亮卡住不消。根因是内核没有"指针离开"原生事件，旧代码只在不悬停时
// 由行区空白处清悬停，控件外完全没机会清。

using System.Reflection;
using OODD.PropertyModel;
using OODD.Ui;
using OODD.Ui.Input;
using Xunit;

namespace OODD.PropertyGrid.Tests
{
    public sealed class HoverTests
    {
        private static int ReadHoverRowIndex(PropertyGridWidget grid)
        {
            PropertyInfo? prop = typeof(PropertyGridWidget).GetProperty(
                "HoverRowIndex", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.NotNull(prop);
            return (int)prop!.GetValue(grid)!;
        }

        [Fact]
        public void 悬停某行后移出网格_高亮被清除()
        {
            using var h = new GridHarness(new SampleModel());

            // 在可见行区域里悬停（避开顶部搜索框与底部描述面板）。
            h.Root.OnPointerMove(new PointerPoint(210f, 200f, 96d, PointerButton.None));
            int hovered = ReadHoverRowIndex(h.Grid);
            Assert.True(hovered >= 0, "悬停在行上时应有有效行下标");

            // 指针移到控件之外：HitTest 返回 null，旧代码不会清悬停。
            h.Root.OnPointerMove(new PointerPoint(-10f, -10f, 96d, PointerButton.None));
            Assert.Equal(-1, ReadHoverRowIndex(h.Grid));
        }

        [Fact]
        public void 悬停在分隔条后移出网格_分隔条悬停被清除()
        {
            using var h = new GridHarness(new SampleModel());

            // 分隔条在 LabelColumnWidth=150 处，悬停它。
            h.Root.OnPointerMove(new PointerPoint(150f, 200f, 96d, PointerButton.None));

            // 移出网格。
            h.Root.OnPointerMove(new PointerPoint(-10f, -10f, 96d, PointerButton.None));

            PropertyInfo? prop = typeof(PropertyGridWidget).GetProperty(
                "IsSplitterHovered", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.NotNull(prop);
            Assert.False((bool)prop!.GetValue(h.Grid)!);
        }

        [Fact]
        public void 在同一行内移动_不重复触发离开()
        {
            using var h = new GridHarness(new SampleModel());

            h.Root.OnPointerMove(new PointerPoint(210f, 200f, 96d, PointerButton.None));
            int first = ReadHoverRowIndex(h.Grid);
            // 同一行内再移动一次：不应清掉再重设造成闪烁（这里只断言仍命中同一行）。
            h.Root.OnPointerMove(new PointerPoint(320f, 200f, 96d, PointerButton.None));
            Assert.Equal(first, ReadHoverRowIndex(h.Grid));
        }
    }
}
