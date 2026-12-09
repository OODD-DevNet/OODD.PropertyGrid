// 帧调度与脏区的验收（E 腿契约用例）。
//
// 覆盖源文件顶部的三条纪律：
//   1. 一帧只调一次宿主 Invalidate；几十处变化合并成一条行带集合；
//   2. 空闲停表——没有待办动画也没有脏区时不请求帧、不调 Invalidate；
//   3. 帧请求与宿主重绘是两件事；坐标口径：脏区是设备像素，逻辑换算只做一次。
//
// 脏区的行带定义：分解结果两两不重叠；纵向接触（底边 == 顶边）算同一条带。

using System;
using System.Collections.Generic;
using SkiaSharp;
using Xunit;
using OODD.Ui.Core;
using OODD.Ui.Frame;
using OODD.Ui.Tests.LegE;

namespace OODD.Ui.Tests.Frame
{
    /// <summary>帧调度与脏区的契约测试。</summary>
    public sealed class UiFrameSchedulerContractTests
    {
        /// <summary>
        /// 空闲停表：没有请求时帧请求数不增长，宿主也收不到任何重绘通知。
        /// 正对照：请求一帧之后宿主立刻收到通知。
        /// </summary>
        [Fact]
        public void Idle_KeepsTheSchedulerQuiet_AndARequestReachesTheHost()
        {
            using (LegEHost host = new LegEHost())
            {
                UiFrameScheduler scheduler = new UiFrameScheduler(host);
                int requests = scheduler.FrameRequestCount;
                for (int i = 0; i < 16; i++)
                {
                    scheduler.BeginFrame();
                    scheduler.EndFrame();
                }
                Assert.Equal(requests, scheduler.FrameRequestCount);
                Assert.Equal(0, scheduler.InvalidateCallCount);
                Assert.Empty(host.Invalidations);

                // 正对照：请求一帧之后，宿主收到一次整面重绘
                scheduler.RequestFrame();
                Assert.True(scheduler.FramePending);
                scheduler.BeginFrame();
                scheduler.EndFrame();
                Assert.Single(host.Invalidations);
                Assert.Equal(SKRectI.Empty, host.Invalidations[0]);
                Assert.False(scheduler.FramePending);
            }
        }

        /// <summary>
        /// 交互后必须"立刻"请宿主安排一次重绘（kick），否则宿主永远等不到那次绘制、
        /// 画面停在旧帧（D2 死锁）。这一请与帧尾的脏区报告是两条独立通道。
        /// 负对照：空闲（只有帧起止、没有请求）时，宿主既不被请重绘，也收不到脏区报告。
        /// </summary>
        [Fact]
        public void Interaction_RequestsRepaintImmediately_WhileIdleStaysQuiet()
        {
            using (LegEHost host = new LegEHost())
            {
                UiFrameScheduler scheduler = new UiFrameScheduler(host);

                // 负对照：没有请求，只有帧的起止——宿主既不被请重绘，也没有脏区报告。
                for (int i = 0; i < 16; i++)
                {
                    scheduler.BeginFrame();
                    scheduler.EndFrame();
                }
                Assert.Equal(0, host.RepaintRequests);
                Assert.Equal(0, scheduler.InvalidateCallCount);
                Assert.Empty(host.Invalidations);

                // 正对照：一次交互（请求帧）立刻请宿主安排重绘，且一帧只请一次。
                scheduler.RequestFrame();
                Assert.Equal(1, host.RepaintRequests);
                scheduler.RequestFrame();
                Assert.Equal(1, host.RepaintRequests);
                Assert.True(scheduler.FramePending);

                // 帧真的绘制后，脏区在帧尾合并报告一次（这是帧尾的报告，不是"立刻"的那一下）。
                scheduler.BeginFrame();
                scheduler.EndFrame();
                Assert.Equal(1, scheduler.InvalidateCallCount);
                Assert.Single(host.Invalidations);
                Assert.Equal(SKRectI.Empty, host.Invalidations[0]);
                Assert.False(scheduler.FramePending);

                // 新一轮交互再次请重绘。
                scheduler.Invalidate(new SKRectI(10, 10, 20, 20));
                Assert.Equal(2, host.RepaintRequests);
            }
        }

        /// <summary>
        /// 多处损伤合并成一条交给宿主：一帧只调一次 Invalidate，报的是外接矩形。
        /// </summary>
        [Fact]
        public void ManyDirtyRects_AreMergedIntoOneHostCall()
        {
            using (LegEHost host = new LegEHost())
            {
                UiFrameScheduler scheduler = new UiFrameScheduler(host);
                scheduler.Invalidate(new SKRectI(10, 10, 20, 20));
                scheduler.Invalidate(new SKRectI(60, 40, 70, 50));
                scheduler.Invalidate(new SKRectI(30, 25, 35, 28));
                Assert.Equal(3, scheduler.Dirty.PendingCount);

                scheduler.BeginFrame();
                scheduler.EndFrame();

                Assert.Single(host.Invalidations);
                Assert.Equal(new SKRectI(10, 10, 70, 50), host.Invalidations[0]);
                Assert.Equal(1, scheduler.InvalidateCallCount);

                // 报出去之后才清：下一帧不重复报告同一块
                scheduler.BeginFrame();
                scheduler.EndFrame();
                Assert.Single(host.Invalidations);
                Assert.Equal(1, scheduler.InvalidateCallCount);
            }
        }

        /// <summary>
        /// 逻辑矩形 → 设备矩形只乘一次缩放系数。
        /// 反证：已经换算过的矩形再换算一次必然对不上——"换算两次打不中位置"就是这么来的。
        /// </summary>
        [Fact]
        public void LogicalToDevice_ConversionHappensExactlyOnce()
        {
            using (LegEHost host = new LegEHost(200, 200, 2f))
            using (UiRoot root = new UiRoot(host))
            {
                SKRect logical = new SKRect(10f, 20f, 30f, 40f);

                SKRectI device = root.ToDeviceRect(logical);
                Assert.Equal(new SKRectI(20, 40, 60, 80), device);

                root.Invalidate(device);
                root.Frames.BeginFrame();
                root.Frames.EndFrame();

                Assert.Single(host.Invalidations);
                Assert.Equal(new SKRectI(20, 40, 60, 80), host.Invalidations[0]);

                // 反证：再换算一次，位置就跑到别处去了
                SKRectI twice = root.ToDeviceRect(new SKRect(device.Left, device.Top, device.Right, device.Bottom));
                Assert.NotEqual(device.Left, twice.Left);
                Assert.NotEqual(device.Top, twice.Top);
                Assert.NotEqual(device.Right, twice.Right);
                Assert.NotEqual(device.Bottom, twice.Bottom);
            }
        }

        /// <summary>
        /// 空集不产生脏区：没有脏区就没有外接矩形，也没有行带。
        /// </summary>
        [Fact]
        public void EmptyDirtySet_ProducesNoDirtyRegion()
        {
            UiDirtyRegion region = new UiDirtyRegion();

            Assert.True(region.IsEmpty);
            Assert.Equal(0, region.PendingCount);
            Assert.Equal(SKRectI.Empty, region.Bounds);
            Assert.Empty(region.Bands);

            // 空矩形本身也不算脏区
            region.Add(SKRectI.Empty);
            region.Add(new SKRectI(5, 5, 5, 9));
            Assert.True(region.IsEmpty);
            Assert.Equal(SKRectI.Empty, region.Bounds);
        }

        /// <summary>
        /// 多个脏矩形合并成外接矩形（Bounds），并且行带分解后两两不重叠。
        /// 纵向接触算同一条带：网格线正好画在行边界上，上下两行各脏半条线时，
        /// 按接触即合并算出来是一条带。
        /// </summary>
        [Fact]
        public void DirtyRects_MergeIntoBounds_AndBandsNeverOverlap()
        {
            UiDirtyRegion region = new UiDirtyRegion();
            region.Add(new SKRectI(0, 0, 10, 5));
            region.Add(new SKRectI(0, 5, 20, 10));       // 纵向接触 → 同一条带
            region.Add(new SKRectI(40, 30, 50, 40));     // 分离 → 另一条带

            Assert.Equal(new SKRectI(0, 0, 50, 40), region.Bounds);

            IReadOnlyList<SKRectI> bands = region.Bands;
            Assert.Equal(2, bands.Count);
            Assert.Equal(new SKRectI(0, 0, 20, 10), bands[0]);
            Assert.Equal(new SKRectI(40, 30, 50, 40), bands[1]);

            for (int i = 0; i < bands.Count; i++)
            {
                for (int j = i + 1; j < bands.Count; j++)
                {
                    bool overlap = bands[i].Left < bands[j].Right
                                   && bands[j].Left < bands[i].Right
                                   && bands[i].Top < bands[j].Bottom
                                   && bands[j].Top < bands[i].Bottom;
                    Assert.False(overlap, "带 " + i + " 与带 " + j + " 重叠了");
                }
            }
        }

        /// <summary>
        /// 带内横向分离的两块切两段，不并成一条——否则宿主会把同一处画两遍。
        /// </summary>
        [Fact]
        public void HorizontallySeparatedRects_SplitWithinTheSameBand()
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
        /// 动画的脏区原样到达宿主，不被放大成整面重绘；
        /// 反之，动画没有给出确切范围时按整面处理（宿主契约里空矩形就是整面）。
        /// </summary>
        [Fact]
        public void AnimationDirtyRect_ReachesTheHost_Verbatim()
        {
            using (LegEHost host = new LegEHost())
            {
                UiFrameScheduler scheduler = new UiFrameScheduler(host);
                WholeFrameAnimation whole = new WholeFrameAnimation();
                scheduler.Clock.Attach(whole);

                scheduler.Advance(16d);
                scheduler.BeginFrame();
                scheduler.EndFrame();
                Assert.Single(host.Invalidations);
                Assert.Equal(SKRectI.Empty, host.Invalidations[0]);
            }
        }

        /// <summary>每次推进都算可见变化、且不给确切范围的动画（空矩形即整面重绘）。</summary>
        private sealed class WholeFrameAnimation : IUiAnimation
        {
            /// <inheritdoc />
            public bool Tick(double elapsedMs)
            {
                return true;
            }

            /// <inheritdoc />
            public SKRectI DirtyRect
            {
                get { return SKRectI.Empty; }
            }
        }
    }
}
