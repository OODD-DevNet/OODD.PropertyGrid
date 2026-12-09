// 脏区合并的测试。
//
// 行带的定义：纵向互不相交、带内横向互不相交。
// 这条定义可以用断言直接查，不需要靠眼睛看图：
// 任意两条带要么纵向不接触，要么横向不重叠。

using System;
using System.Collections.Generic;
using SkiaSharp;
using Xunit;
using OODD.Ui.Frame;

namespace OODD.Ui.Tests
{
    /// <summary>脏区合并测试。</summary>
    public sealed class UiDirtyRegionTests
    {
        /// <summary>纵向接触的两块合并成一条带。</summary>
        [Fact]
        public void TouchingRects_MergeIntoOneBand()
        {
            UiDirtyRegion region = new UiDirtyRegion();
            region.Add(new SKRectI(0, 0, 10, 5));
            region.Add(new SKRectI(0, 5, 20, 10));

            IReadOnlyList<SKRectI> bands = region.Bands;
            Assert.Single(bands);
            Assert.Equal(new SKRectI(0, 0, 20, 10), bands[0]);
        }

        /// <summary>纵向分离的两块保持两条带。</summary>
        [Fact]
        public void SeparatedRects_StaySeparateBands()
        {
            UiDirtyRegion region = new UiDirtyRegion();
            region.Add(new SKRectI(0, 0, 10, 5));
            region.Add(new SKRectI(0, 20, 10, 25));

            IReadOnlyList<SKRectI> bands = region.Bands;
            Assert.Equal(2, bands.Count);
            Assert.Equal(new SKRectI(0, 0, 10, 5), bands[0]);
            Assert.Equal(new SKRectI(0, 20, 10, 25), bands[1]);
        }

        /// <summary>同一条带里横向分离的两块不并成一条。</summary>
        [Fact]
        public void HorizontallySeparatedRects_SplitWithinBand()
        {
            UiDirtyRegion region = new UiDirtyRegion();
            region.Add(new SKRectI(0, 0, 10, 10));
            region.Add(new SKRectI(20, 0, 30, 10));

            IReadOnlyList<SKRectI> bands = region.Bands;
            Assert.Equal(2, bands.Count);
            Assert.Equal(new SKRectI(0, 0, 10, 10), bands[0]);
            Assert.Equal(new SKRectI(20, 0, 30, 10), bands[1]);
        }

        /// <summary>
        /// 任意两条带不重叠（面积不相交）。
        /// 这一条是行带分解的定义本身，合并算法写错了它就会露馅。
        /// </summary>
        [Fact]
        public void Bands_NeverOverlapInArea()
        {
            UiDirtyRegion region = new UiDirtyRegion();
            region.Add(new SKRectI(0, 0, 10, 6));
            region.Add(new SKRectI(30, 6, 40, 12));
            region.Add(new SKRectI(5, 11, 15, 18));
            region.Add(new SKRectI(50, 40, 60, 44));
            region.Add(new SKRectI(0, 44, 10, 50));

            IReadOnlyList<SKRectI> bands = region.Bands;
            Assert.True(bands.Count >= 3, "这组脏区应当至少分解成三块，实际 " + bands.Count);
            for (int i = 0; i < bands.Count; i++)
            {
                for (int j = i + 1; j < bands.Count; j++)
                {
                    bool overlap = bands[i].Left < bands[j].Right
                                   && bands[j].Left < bands[i].Right
                                   && bands[i].Top < bands[j].Bottom
                                   && bands[j].Top < bands[i].Bottom;
                    Assert.False(overlap,
                        "带 " + i + " 与带 " + j + " 重叠了：" + bands[i] + " / " + bands[j]);
                }
            }
        }

        /// <summary>外接矩形是所有脏区的并。</summary>
        [Fact]
        public void Bounds_IsTheUnionOfAllDirtyRects()
        {
            UiDirtyRegion region = new UiDirtyRegion();
            Assert.True(region.IsEmpty);
            Assert.Equal(SKRectI.Empty, region.Bounds);

            region.Add(new SKRectI(5, 6, 10, 8));
            region.Add(new SKRectI(20, 30, 40, 35));
            region.Add(new SKRectI(-3, 12, 1, 14));

            Assert.Equal(new SKRectI(-3, 6, 40, 35), region.Bounds);
            Assert.Equal(3, region.PendingCount);
        }

        /// <summary>空矩形被忽略，不占位带。</summary>
        [Fact]
        public void EmptyRects_AreIgnored()
        {
            UiDirtyRegion region = new UiDirtyRegion();
            region.Add(SKRectI.Empty);
            region.Add(new SKRectI(0, 0, 0, 10));
            region.Add(new SKRectI(0, 0, 10, 0));

            Assert.True(region.IsEmpty);
            Assert.Equal(0, region.PendingCount);
            Assert.Empty(region.Bands);
        }

        /// <summary>清空之后一切归零。</summary>
        [Fact]
        public void Clear_ResetsEverything()
        {
            UiDirtyRegion region = new UiDirtyRegion();
            region.Add(new SKRectI(0, 0, 10, 10));
            Assert.False(region.IsEmpty);

            region.Clear();
            Assert.True(region.IsEmpty);
            Assert.Equal(0, region.PendingCount);
            Assert.Empty(region.Bands);
            Assert.Equal(SKRectI.Empty, region.Bounds);
        }
    }
}
