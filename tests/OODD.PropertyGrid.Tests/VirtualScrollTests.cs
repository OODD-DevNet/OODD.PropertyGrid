// 虚拟滚动的窗口计算：边界逐条钉死。
//
// 这一层是纯算术，所以测试不需要任何图形设备。

using Xunit;

namespace OODD.PropertyGrid.Tests
{
    public class VirtualScrollTests
    {
        [Fact]
        public void 总行数为零时窗口为空()
        {
            VirtualWindow window = VirtualScroll.Compute(0, 24f, 480f, 0f, 8);

            Assert.Equal(0, window.TotalRows);
            Assert.Equal(0, window.VisibleRowCount);
            Assert.Equal(0, window.MaterializedRowCount);
            Assert.True(window.IsEmpty);
        }

        [Fact]
        public void 可见行数按视口高度算()
        {
            VirtualWindow window = VirtualScroll.Compute(100, 24f, 480f, 0f, 0);

            Assert.Equal(0, window.FirstVisibleRow);
            Assert.Equal(20, window.VisibleRowCount);
            Assert.Equal(19, window.LastVisibleRow);
        }

        [Fact]
        public void 预取带把物化区间向两侧扩()
        {
            VirtualWindow window = VirtualScroll.Compute(1000, 24f, 480f, 2400f, 5);

            Assert.Equal(100, window.FirstVisibleRow);
            Assert.Equal(20, window.VisibleRowCount);
            Assert.Equal(95, window.FirstMaterializedRow);
            Assert.Equal(30, window.MaterializedRowCount);
        }

        [Fact]
        public void 物化区间不会越过首尾()
        {
            VirtualWindow window = VirtualScroll.Compute(10, 24f, 480f, 0f, 8);

            Assert.Equal(0, window.FirstMaterializedRow);
            Assert.Equal(10, window.MaterializedRowCount);
            Assert.Equal(9, window.LastMaterializedRow);
        }

        [Fact]
        public void 偏移越界被钳制()
        {
            VirtualWindow window = VirtualScroll.Compute(100, 24f, 480f, 999999f, 0);

            Assert.Equal(1920f, window.MaxScrollOffset);
            Assert.Equal(1920f, window.ScrollOffset);
            Assert.Equal(80, window.FirstVisibleRow);
        }

        [Fact]
        public void 负偏移被钳制到零()
        {
            VirtualWindow window = VirtualScroll.Compute(100, 24f, 480f, -50f, 0);

            Assert.Equal(0f, window.ScrollOffset);
            Assert.Equal(0, window.FirstVisibleRow);
        }

        [Fact]
        public void 视口比内容还高时全部可见()
        {
            VirtualWindow window = VirtualScroll.Compute(10, 24f, 480f, 0f, 0);

            Assert.Equal(10, window.VisibleRowCount);
            Assert.Equal(0f, window.MaxScrollOffset);
        }

        [Fact]
        public void 行高为零时不做除法()
        {
            VirtualWindow window = VirtualScroll.Compute(100, 0f, 480f, 0f, 8);

            Assert.Equal(0, window.VisibleRowCount);
            Assert.Equal(0, window.MaterializedRowCount);
            Assert.Equal(0f, window.RowTop(5));
        }

        [Fact]
        public void 视口高度为零时没有可见行()
        {
            VirtualWindow window = VirtualScroll.Compute(100, 24f, 0f, 0f, 8);

            Assert.Equal(0, window.VisibleRowCount);
            Assert.Equal(0, window.MaterializedRowCount);
        }

        [Fact]
        public void 行顶坐标按行高乘下标()
        {
            VirtualWindow window = VirtualScroll.Compute(100, 24f, 480f, 0f, 0);

            Assert.Equal(0f, window.RowTop(0));
            Assert.Equal(240f, window.RowTop(10));
            Assert.Equal(10, window.IndexAtY(245f));
        }
    }
}
