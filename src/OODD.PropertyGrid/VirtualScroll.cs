// 虚拟滚动的窗口计算：纯算术，不碰 Skia、不碰控件树。
//
// 这一层刻意独立于任何控件，理由有两条：
//   1. "哪几行需要被物化"是窗口化唯一需要回答的问题，把它写成纯函数，
//      边界（0 行、越界偏移、视口比内容还高、行高为 0）才能在单元测试里逐条钉死；
//   2. 虚拟化这件事在代码里只能有一份口径。网格本体按这份口径裁剪物化区间，
//      滚动条、命中测试、滚动到可见区都取同一份数字，不会各算各的。
//
// 口径：
//   可见区间  = 视口矩形与内容矩形相交的那几行；
//   物化区间  = 可见区间向两侧各扩 overscan 行（预取带）——扩的是"提前造好"，
//               不是"多画"，画出去的部分被视口裁掉。

using System;

namespace OODD.PropertyGrid
{
    /// <summary>虚拟化的窗口结果。一次计算的结果是不可变的。</summary>
    public sealed class VirtualWindow
    {
        internal VirtualWindow(
            int totalRows,
            float rowHeight,
            float viewportHeight,
            float scrollOffset,
            float maxScrollOffset,
            float contentHeight,
            int overscanRows,
            int firstVisibleRow,
            int visibleRowCount,
            int firstMaterializedRow,
            int materializedRowCount)
        {
            TotalRows = totalRows;
            RowHeight = rowHeight;
            ViewportHeight = viewportHeight;
            ScrollOffset = scrollOffset;
            MaxScrollOffset = maxScrollOffset;
            ContentHeight = contentHeight;
            OverscanRows = overscanRows;
            FirstVisibleRow = firstVisibleRow;
            VisibleRowCount = visibleRowCount;
            FirstMaterializedRow = firstMaterializedRow;
            MaterializedRowCount = materializedRowCount;
        }

        /// <summary>总行数。</summary>
        public int TotalRows { get; }

        /// <summary>生效行高。行高非法时为 0。</summary>
        public float RowHeight { get; }

        /// <summary>视口高度。</summary>
        public float ViewportHeight { get; }

        /// <summary>钳制后的滚动偏移。</summary>
        public float ScrollOffset { get; }

        /// <summary>最大滚动偏移（内容比视口高多少）。</summary>
        public float MaxScrollOffset { get; }

        /// <summary>内容总高度。</summary>
        public float ContentHeight { get; }

        /// <summary>预取带行数（每侧）。</summary>
        public int OverscanRows { get; }

        /// <summary>首个可见行下标。</summary>
        public int FirstVisibleRow { get; }

        /// <summary>可见行数。</summary>
        public int VisibleRowCount { get; }

        /// <summary>首个物化行下标（含预取带）。</summary>
        public int FirstMaterializedRow { get; }

        /// <summary>物化行数（含预取带）。</summary>
        public int MaterializedRowCount { get; }

        /// <summary>末个可见行下标（含）。没有可见行时为 -1。</summary>
        public int LastVisibleRow { get { return FirstVisibleRow + VisibleRowCount - 1; } }

        /// <summary>末个物化行下标（含）。没有物化行时为 -1。</summary>
        public int LastMaterializedRow { get { return FirstMaterializedRow + MaterializedRowCount - 1; } }

        /// <summary>窗口里没有行。</summary>
        public bool IsEmpty { get { return MaterializedRowCount == 0; } }

        /// <summary>某行在内容坐标里的顶边 y。</summary>
        /// <param name="index">行下标。</param>
        public float RowTop(int index)
        {
            if (RowHeight <= 0f) return 0f;
            return index * RowHeight;
        }

        /// <summary>内容坐标 y 落在哪一行。</summary>
        /// <param name="y">内容坐标下的 y。</param>
        public int IndexAtY(float y)
        {
            if (TotalRows <= 0 || RowHeight <= 0f) return 0;
            if (y <= 0f) return 0;
            int index = (int)(y / RowHeight);
            if (index >= TotalRows) index = TotalRows - 1;
            return index;
        }

        /// <summary>某个下标是否落在物化区间里。</summary>
        /// <param name="index">行下标。</param>
        public bool Contains(int index)
        {
            if (MaterializedRowCount == 0) return false;
            return index >= FirstMaterializedRow && index <= LastMaterializedRow;
        }
    }

    /// <summary>虚拟滚动的窗口计算。</summary>
    public static class VirtualScroll
    {
        /// <summary>
        /// 计算窗口。参数越界一律钳制，不抛异常——
        /// 滚动偏移来自指针与滚轮，行数来自投影，两者都可能在同一帧里对不上。
        /// </summary>
        /// <param name="totalRows">总行数。负数按 0 处理。</param>
        /// <param name="rowHeight">行高。非正数表示行高非法，窗口按空处理（不做除法）。</param>
        /// <param name="viewportHeight">视口高度。非正数表示没有可视区域。</param>
        /// <param name="scrollOffset">滚动偏移，越界会被钳制。</param>
        /// <param name="overscanRows">预取带行数（每侧）。负数按 0 处理。</param>
        public static VirtualWindow Compute(
            int totalRows,
            float rowHeight,
            float viewportHeight,
            float scrollOffset,
            int overscanRows)
        {
            if (totalRows < 0) totalRows = 0;
            if (overscanRows < 0) overscanRows = 0;

            // 行高为 0 时"第几行"这件事没有定义，除法会炸。
            // 这里按空窗口处理：宁可什么都不画，也不要画出一屏垃圾。
            if (rowHeight <= 0f || viewportHeight <= 0f)
            {
                return new VirtualWindow(
                    totalRows,
                    rowHeight > 0f ? rowHeight : 0f,
                    viewportHeight > 0f ? viewportHeight : 0f,
                    0f,
                    0f,
                    0f,
                    overscanRows,
                    0,
                    0,
                    0,
                    0);
            }

            float contentHeight = totalRows * rowHeight;
            float maxScroll = contentHeight - viewportHeight;
            if (maxScroll < 0f) maxScroll = 0f;

            float offset = scrollOffset;
            if (offset < 0f) offset = 0f;
            if (offset > maxScroll) offset = maxScroll;

            int firstVisible = (int)(offset / rowHeight);
            if (firstVisible > totalRows - 1) firstVisible = totalRows - 1;
            if (firstVisible < 0) firstVisible = 0;

            // 可见区末端向上取整：半行也要算进去，否则滚动到一半会看到一条空白。
            int visibleEnd = (int)Math.Ceiling((offset + viewportHeight) / rowHeight);
            if (visibleEnd > totalRows) visibleEnd = totalRows;
            if (visibleEnd < firstVisible) visibleEnd = firstVisible;

            int visibleCount = visibleEnd - firstVisible;

            int firstMaterialized = firstVisible - overscanRows;
            if (firstMaterialized < 0) firstMaterialized = 0;

            int lastMaterialized = visibleEnd + overscanRows - 1;
            if (lastMaterialized > totalRows - 1) lastMaterialized = totalRows - 1;

            int materializedCount = lastMaterialized - firstMaterialized + 1;
            if (materializedCount < 0) materializedCount = 0;

            return new VirtualWindow(
                totalRows,
                rowHeight,
                viewportHeight,
                offset,
                maxScroll,
                contentHeight,
                overscanRows,
                firstVisible,
                visibleCount,
                firstMaterialized,
                materializedCount);
        }
    }
}
