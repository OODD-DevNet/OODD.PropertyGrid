// 插入符闪烁的验收：相位翻与帧调度必须是同一口径。
//
// 源文件顶部的纪律：闪烁是"空闲停表"的判据本体——
// 有焦点时插入符在闪就一直要帧；失焦且没有别的待办动画就停表。
// 于是"相位推进"与"帧调度"必须同源：不能出现"帧不走了但光标还在闪"，
// 也不能出现"光标该闪但帧不来了"。
//
// 周期常量不写死：现场推进时钟、记翻转时刻、算间隔，量出来的值必须回到 PeriodMs。

using System;
using System.Collections.Generic;
using SkiaSharp;
using Xunit;
using OODD.Ui.Frame;
using OODD.Ui.Tests.LegE;

namespace OODD.Ui.Tests.Frame
{
    /// <summary>插入符闪烁测试。</summary>
    public sealed class UiCaretBlinkTests
    {
        /// <summary>
        /// 相位在阈值两侧翻转：不到周期不翻，过了周期翻一次。
        /// 期望值取自 blink.PeriodMs 本身，不写死常量。
        /// </summary>
        [Fact]
        public void Phase_FlipsOnTheThreshold_AndNotBeforeIt()
        {
            UiCaretBlink blink = new UiCaretBlink { PeriodMs = 100d };
            Assert.True(blink.CaretVisible, "闪烁动画起始应当是可见态");

            // 阈值左侧：相位累加但不翻转
            Assert.False(blink.Tick(99d));
            Assert.Equal(99d, blink.PhaseMs, 6);
            Assert.Equal(0, blink.ToggleCount);
            Assert.True(blink.CaretVisible);

            // 跨过阈值：翻一次
            Assert.True(blink.Tick(1d));
            Assert.Equal(1, blink.ToggleCount);
            Assert.False(blink.CaretVisible);
            Assert.Equal(0d, blink.PhaseMs, 6);

            // 再次走到阈值左侧不翻；跨过阈值再翻
            Assert.False(blink.Tick(99d));
            Assert.True(blink.ToggleCount == 1);
            Assert.True(blink.Tick(1d));
            Assert.Equal(2, blink.ToggleCount);
            Assert.True(blink.CaretVisible);
        }

        /// <summary>
        /// 一次推进跨过好几个周期也只翻一次。
        /// 源文件写明这条：否则可见态会被"推进次数"而不是"时间"决定——
        /// 宿主卡 3 秒与宿主卡 3 次不该看起来一样。
        /// </summary>
        [Fact]
        public void OneBigStep_AcrossManyPeriods_TogglesOnlyOnce()
        {
            UiCaretBlink blink = new UiCaretBlink { PeriodMs = 100d };

            Assert.True(blink.Tick(350d));
            Assert.Equal(1, blink.ToggleCount);

            // 反证：按"每 100ms 翻一次"去数，350ms 应当是 3 次——实现刻意不做成那样
            Assert.NotEqual(3, blink.ToggleCount);
        }

        /// <summary>
        /// 周期是量出来的：推进时钟、记翻转时刻、算间隔，量出来的值必须回到 PeriodMs。
        /// </summary>
        [Fact]
        public void Period_IsMeasured_NotRecalled()
        {
            UiCaretBlink blink = new UiCaretBlink();
            UiAnimationClock clock = new UiAnimationClock();
            clock.Attach(blink);

            double step = 4d;
            int steps = 800;                       // 3200ms 模拟时间，够翻好几次
            int previousToggles = 0;
            double previousToggleAt = -1d;
            List<double> intervals = new List<double>();

            for (int i = 0; i < steps; i++)
            {
                clock.Advance(step);
                if (blink.ToggleCount == previousToggles) continue;
                previousToggles = blink.ToggleCount;
                if (previousToggleAt >= 0d) intervals.Add(clock.NowMs - previousToggleAt);
                previousToggleAt = clock.NowMs;
            }

            Assert.True(intervals.Count >= 2,
                "量到的翻转间隔只有 " + intervals.Count + " 个，不足以判周期");

            // 期望值取自 blink.PeriodMs（现场读），不是记忆里的常量
            double period = blink.PeriodMs;
            double sum = 0d;
            for (int i = 0; i < intervals.Count; i++)
            {
                Assert.InRange(intervals[i], period - step, period + step);
                sum += intervals[i];
            }
            double average = sum / intervals.Count;
            Assert.InRange(average, period - step, period + step);
        }

        /// <summary>
        /// 周期设置非法时回到默认值，不接受 0 或负数。
        /// </summary>
        [Fact]
        public void PeriodMs_RejectsNonPositiveValues()
        {
            UiCaretBlink blink = new UiCaretBlink();
            double fallback = blink.PeriodMs;

            blink.PeriodMs = 0d;
            Assert.Equal(fallback, blink.PeriodMs, 6);

            blink.PeriodMs = -50d;
            Assert.Equal(fallback, blink.PeriodMs, 6);

            // 正对照：合法值即刻生效
            blink.PeriodMs = 250d;
            Assert.Equal(250d, blink.PeriodMs, 6);
        }

        /// <summary>
        /// 相位推进与帧调度同一口径：
        /// 闪烁可见态每翻一次，帧调度器就报告一次可见变化并请求一帧；
        /// 反过来，帧调度器不报告变化时，闪烁也不许自己翻。
        /// </summary>
        [Fact]
        public void PhaseAdvance_AndFrameScheduling_ShareOneClock()
        {
            using (LegEHost host = new LegEHost())
            {
                UiFrameScheduler scheduler = new UiFrameScheduler(host);
                UiCaretBlink blink = new UiCaretBlink { PeriodMs = 100d };
                scheduler.Clock.Attach(blink);

                int framesBefore = scheduler.FrameRequestCount;
                int changes = 0;
                int toggles = 0;

                for (int i = 0; i < 40; i++)
                {
                    int before = blink.ToggleCount;
                    bool changed = scheduler.Advance(10d);
                    if (changed) changes++;
                    if (blink.ToggleCount != before) toggles++;
                }

                // 两个计数必须一一对应：帧停了光标不会闪，光标翻了帧一定来
                Assert.Equal(changes, toggles);
                Assert.True(toggles > 0, "40 次推进里一次都没翻，闪烁没生效");

                // 每次可见变化都换来一次帧请求
                Assert.Equal(framesBefore + changes, scheduler.FrameRequestCount);
            }
        }

        /// <summary>
        /// 反向口径：闪烁摘掉之后，帧不再来，光标也不再翻——
        /// 不允许出现"帧不走了但光标还在闪"。
        /// </summary>
        [Fact]
        public void DetachedBlink_StopsBothTheFrames_AndTheFlips()
        {
            using (LegEHost host = new LegEHost())
            {
                UiFrameScheduler scheduler = new UiFrameScheduler(host);
                UiCaretBlink blink = new UiCaretBlink { PeriodMs = 100d };
                scheduler.Clock.Attach(blink);

                scheduler.Advance(150d);
                int togglesAfterDetach = blink.ToggleCount;
                Assert.True(togglesAfterDetach > 0);

                scheduler.Clock.Detach(blink);
                int framesAfterDetach = scheduler.FrameRequestCount;

                for (int i = 0; i < 20; i++)
                {
                    Assert.False(scheduler.Advance(10d), "没有待办动画时不该再报告可见变化");
                }

                Assert.Equal(togglesAfterDetach, blink.ToggleCount);
                Assert.Equal(framesAfterDetach, scheduler.FrameRequestCount);
            }
        }

        /// <summary>
        /// 脏区默认是空的——空即整面重绘，插入符在哪儿由控件自己知道。
        /// </summary>
        [Fact]
        public void DirtyRect_DefaultsToWholeFrame_AndCanBeNarrowed()
        {
            UiCaretBlink blink = new UiCaretBlink();
            Assert.True(blink.DirtyRect.IsEmpty);

            blink.DirtyRect = new SKRectI(3, 4, 5, 6);
            Assert.Equal(new SKRectI(3, 4, 5, 6), blink.DirtyRect);
        }

        /// <summary>负 dt 当成 0：相位不许倒退。</summary>
        [Fact]
        public void NegativeDelta_IsTreatedAsZero()
        {
            UiCaretBlink blink = new UiCaretBlink { PeriodMs = 100d };
            Assert.False(blink.Tick(-50d));
            Assert.Equal(0d, blink.PhaseMs, 6);
            Assert.Equal(0, blink.ToggleCount);
            Assert.True(blink.CaretVisible);
        }
    }
}
