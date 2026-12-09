// 帧调度器的验收测试。
//
// 三条验收口径，每条都带正/负对照：
//   1. 空闲停表——连续 N 帧之后帧请求数不再增长；
//      挂上待办动画之后帧请求数重新增长。只测前者分不清"停了"与"还在跑"，
//      只测后者分不清"活着"与"卡死"，两条必须都在。
//   2. 一帧至多一次 Invalidate——多处损伤合并成一条交给宿主。
//   3. 插入符闪烁周期是量出来的，不是背出来的。

using System;
using System.Collections.Generic;
using SkiaSharp;
using Xunit;
using OODD.Ui.Frame;

namespace OODD.Ui.Tests
{
    /// <summary>帧调度器测试。</summary>
    public sealed class UiFrameSchedulerTests
    {
        /// <summary>
        /// 空闲停表与动画续跑：两条必须同时成立。
        /// </summary>
        [Fact]
        public void Idle_StopsRequestingFrames_AndPendingAnimation_ResumesIt()
        {
            using (UiTestHost host = new UiTestHost())
            {
                UiFrameScheduler scheduler = new UiFrameScheduler(host);
                // 负对照：时钟上没有挂动画时，推进时钟不产生任何帧请求。
                int before = scheduler.FrameRequestCount;
                for (int i = 0; i < 5; i++)
                {
                    Assert.False(scheduler.Advance(16d), "没有挂动画时 Advance 不该报告可见变化");
                }
                Assert.Equal(before, scheduler.FrameRequestCount);
                Assert.Equal(0, scheduler.Clock.ActiveCount);
                Assert.False(scheduler.Clock.HasPendingWork);

                // 空闲段：连续 8 帧，帧请求数不增长，宿主也收不到任何重绘通知。
                for (int i = 0; i < 8; i++)
                {
                    scheduler.BeginFrame();
                    scheduler.EndFrame();
                }
                int idleRequestCount = scheduler.FrameRequestCount;
                Assert.Equal(before, idleRequestCount);
                Assert.Equal(0, scheduler.InvalidateCallCount);
                Assert.Empty(host.Invalidations);

                // 挂上待办动画：帧请求数重新增长。
                FakeAnimation animation = new FakeAnimation();
                scheduler.Clock.Attach(animation);
                Assert.True(scheduler.Clock.HasPendingWork);
                Assert.Equal(1, scheduler.Clock.ActiveCount);

                Assert.True(scheduler.Advance(16d), "挂了动画之后推进时钟应当报告可见变化");
                Assert.True(scheduler.FrameRequestCount > idleRequestCount,
                    "挂了动画之后帧请求数必须重新增长，否则" + idleRequestCount + " 与 "
                    + scheduler.FrameRequestCount + " 说明帧请求没被唤醒");

                scheduler.BeginFrame();
                scheduler.EndFrame();
                Assert.Equal(1, scheduler.InvalidateCallCount);
                Assert.Single(host.Invalidations);

                // 动画摘掉之后又回到空闲：帧请求数停止增长。
                scheduler.Clock.Detach(animation);
                int afterDetach = scheduler.FrameRequestCount;
                for (int i = 0; i < 4; i++)
                {
                    scheduler.Advance(16d);
                    scheduler.BeginFrame();
                    scheduler.EndFrame();
                }
                Assert.Equal(afterDetach, scheduler.FrameRequestCount);
                Assert.Equal(1, scheduler.InvalidateCallCount);
            }
        }

        /// <summary>
        /// 一帧里多处损伤只通知宿主一次，报的是合并后的外接矩形。
        /// </summary>
        [Fact]
        public void ManyDirtyRects_InOneFrame_ProduceExactlyOneInvalidate()
        {
            using (UiTestHost host = new UiTestHost())
            {
                UiFrameScheduler scheduler = new UiFrameScheduler(host);
                scheduler.Invalidate(new SKRectI(0, 0, 10, 5));
                scheduler.Invalidate(new SKRectI(20, 10, 30, 15));
                scheduler.Invalidate(new SKRectI(40, 20, 50, 25));
                Assert.Equal(3, scheduler.Dirty.PendingCount);

                scheduler.BeginFrame();
                scheduler.EndFrame();

                Assert.Single(host.Invalidations);
                Assert.Equal(new SKRectI(0, 0, 50, 25), host.Invalidations[0]);
                Assert.Equal(1, scheduler.InvalidateCallCount);

                // 负对照：下一帧没有任何损伤，宿主不再收到通知。
                scheduler.BeginFrame();
                scheduler.EndFrame();
                Assert.Single(host.Invalidations);
                Assert.Equal(1, scheduler.InvalidateCallCount);
            }
        }

        /// <summary>
        /// 动画的脏区原样到达宿主，不被放大成整面重绘。
        /// </summary>
        [Fact]
        public void AnimationDirtyRect_ReachesHost_WithoutBecomingWholeFrame()
        {
            using (UiTestHost host = new UiTestHost())
            {
                UiFrameScheduler scheduler = new UiFrameScheduler(host);
                FakeAnimation animation = new FakeAnimation { DirtyRect = new SKRectI(12, 34, 56, 78) };
                scheduler.Clock.Attach(animation);

                scheduler.Advance(16d);
                scheduler.BeginFrame();
                scheduler.EndFrame();

                Assert.Single(host.Invalidations);
                Assert.Equal(new SKRectI(12, 34, 56, 78), host.Invalidations[0]);
                Assert.False(host.Invalidations[0].IsEmpty, "带确切范围的动画不该被报成整面重绘");
            }
        }

        /// <summary>
        /// 动画没有给出确切范围时按整面重绘处理（宿主契约里 SKRectI.Empty 就是整面）。
        /// </summary>
        [Fact]
        public void AnimationWithoutRect_IsReportedAsWholeFrame()
        {
            using (UiTestHost host = new UiTestHost())
            {
                UiFrameScheduler scheduler = new UiFrameScheduler(host);
                FakeAnimation animation = new FakeAnimation { DirtyRect = SKRectI.Empty };
                scheduler.Clock.Attach(animation);

                scheduler.Advance(16d);
                scheduler.BeginFrame();
                scheduler.EndFrame();

                Assert.Single(host.Invalidations);
                Assert.Equal(SKRectI.Empty, host.Invalidations[0]);
            }
        }

        /// <summary>
        /// 整面请求在帧之间发出也要到达宿主：
        /// 请求帧与通知宿主是两件事，不能因为帧开始了就把请求丢掉。
        /// </summary>
        [Fact]
        public void WholeFrameRequest_BetweenFrames_ReachesHost()
        {
            using (UiTestHost host = new UiTestHost())
            {
                UiFrameScheduler scheduler = new UiFrameScheduler(host);
                scheduler.RequestFrame();
                Assert.Equal(1, scheduler.FrameRequestCount);
                Assert.True(scheduler.FramePending);

                scheduler.BeginFrame();
                scheduler.EndFrame();

                Assert.Single(host.Invalidations);
                Assert.Equal(SKRectI.Empty, host.Invalidations[0]);
                Assert.False(scheduler.FramePending);
            }
        }

        /// <summary>
        /// 插入符闪烁周期：现场量出来，不背常量。
        /// </summary>
        [Fact]
        public void CaretBlink_PeriodIsMeasured_FromTheClock()
        {
            UiCaretBlink blink = new UiCaretBlink();
            UiAnimationClock clock = new UiAnimationClock();
            clock.Attach(blink);

            const double StepMs = 5d;
            const int Steps = 1200;             // 6 秒模拟时间，够翻好几次

            int previousToggles = 0;
            double previousToggleAt = -1d;
            List<double> intervals = new List<double>();

            for (int i = 0; i < Steps; i++)
            {
                clock.Advance(StepMs);
                if (blink.ToggleCount == previousToggles) continue;
                previousToggles = blink.ToggleCount;
                if (previousToggleAt >= 0d) intervals.Add(clock.NowMs - previousToggleAt);
                previousToggleAt = clock.NowMs;
            }

            Assert.True(intervals.Count >= 2,
                "量到的翻转间隔只有 " + intervals.Count + " 个，不足以判周期");
            for (int i = 0; i < intervals.Count; i++)
            {
                Assert.InRange(intervals[i], blink.PeriodMs - StepMs, blink.PeriodMs + StepMs);
            }

            // 负对照：时钟上没有动画时，推进多少时间都不会有翻转。
            int togglesBeforeEmptyClock = blink.ToggleCount;
            UiAnimationClock empty = new UiAnimationClock();
            for (int i = 0; i < Steps; i++)
            {
                Assert.False(empty.Advance(StepMs), "没有动画时 Advance 不该报告变化");
            }
            Assert.Equal(togglesBeforeEmptyClock, blink.ToggleCount);
        }

        /// <summary>
        /// 闪烁动画挂上时钟之后，帧请求数随可见变化增长。
        /// </summary>
        [Fact]
        public void CaretBlink_AttachedToClock_KeepsFramesComing()
        {
            using (UiTestHost host = new UiTestHost())
            {
                UiFrameScheduler scheduler = new UiFrameScheduler(host);
                UiCaretBlink blink = new UiCaretBlink { PeriodMs = 100d };
                scheduler.Clock.Attach(blink);

                int before = scheduler.FrameRequestCount;
                int visibleChanges = 0;
                for (int i = 0; i < 20; i++)
                {
                    if (scheduler.Advance(10d)) visibleChanges++;
                }

                Assert.True(visibleChanges >= 1, "20 次推进里一次可见变化都没有，闪烁没有生效");
                Assert.True(scheduler.FrameRequestCount > before);
                Assert.True(blink.ToggleCount >= 1);
            }
        }

        /// <summary>可控动画：脏区与"是否变化"都能定。</summary>
        private sealed class FakeAnimation : IUiAnimation
        {
            /// <summary>脏区。空即整面重绘。</summary>
            public SKRectI DirtyRect { get; set; } = new SKRectI(0, 0, 4, 4);

            /// <summary>每次推进是否算可见变化。</summary>
            public bool Changes { get; set; } = true;

            /// <summary>被推进的次数。</summary>
            public int TickCount { get; private set; }

            public bool Tick(double elapsedMs)
            {
                TickCount++;
                return Changes;
            }
        }
    }
}
