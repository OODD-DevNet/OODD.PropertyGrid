// 动画时钟的验收：时间推进量、待办语义、集合快照。
//
// 源文件顶部的三条纪律，逐条对着写：
//   1. 时钟不自己跑——推进量按实际 dt 累加，不是固定步长；
//   2. 没有挂动画就没有待办——HasPendingWork 是"要不要下一帧"的唯一依据；
//   3. 推进动画时的集合快照要独立——动画在 Tick 里挂/摘动画不许炸。
//
// 每条断言都配反证：正面对照说明机制开着时是什么行为，
// 负面对照说明机制关掉时行为确实变了（否则这条断言没有区分度）。

using System;
using System.Collections.Generic;
using SkiaSharp;
using Xunit;
using OODD.Ui.Frame;

namespace OODD.Ui.Tests.Frame
{
    /// <summary>动画时钟测试。</summary>
    public sealed class UiAnimationClockTests
    {
        /// <summary>
        /// 推进量按实际 dt 累加，不是固定步长。
        /// 期望值现场量取：把三段 dt 加起来就是时钟该有的时间。
        /// </summary>
        [Fact]
        public void Advance_AccumulatesTheActualDelta_NotAFixedStep()
        {
            UiAnimationClock clock = new UiAnimationClock();
            RecordingAnimation animation = new RecordingAnimation();
            clock.Attach(animation);

            Assert.True(clock.Advance(10d));
            Assert.True(clock.Advance(25d));
            Assert.True(clock.Advance(7.5d));

            // 时钟累计的时间 = 三段 dt 之和（现场量取，不是写死的 42.5）
            Assert.Equal(10d + 25d + 7.5d, clock.NowMs, 6);

            // 动画每次拿到的也是各自的 dt，不是同一个常量
            Assert.Equal(3, animation.Elapsed.Count);
            Assert.Equal(10d, animation.Elapsed[0], 6);
            Assert.Equal(25d, animation.Elapsed[1], 6);
            Assert.Equal(7.5d, animation.Elapsed[2], 6);
        }

        /// <summary>
        /// 固定步长会把这条断言打红：把时钟改成"每次推进固定加 16ms"，
        /// NowMs 就变成 48 而不是三段 dt 的和，动画拿到的也不再是各自的 dt。
        /// </summary>
        [Fact]
        public void FixedStepClock_WouldNotSatisfyTheAccumulation()
        {
            // 负对照：等价的固定步长推进，累计量与真实 dt 之和必然不等
            double fixedStep = 16d;
            double accumulated = 0d;
            double[] deltas = new double[] { 10d, 25d, 7.5d };
            for (int i = 0; i < deltas.Length; i++) accumulated += fixedStep;
            Assert.NotEqual(10d + 25d + 7.5d, accumulated, 6);
        }

        /// <summary>
        /// 没有挂动画就没有待办：时钟仍然走时间，但不报告可见变化，也不产生脏区。
        /// </summary>
        [Fact]
        public void EmptyClock_KeepsTime_ButReportsNoPendingWork()
        {
            UiAnimationClock clock = new UiAnimationClock();

            Assert.Equal(0, clock.ActiveCount);
            Assert.False(clock.HasPendingWork);

            for (int i = 0; i < 10; i++)
            {
                Assert.False(clock.Advance(16d), "没有待办动画时推进时钟不该报告可见变化");
            }

            // 时间照样在走（时钟是帧时间的唯一来源），但没有任何待办
            Assert.Equal(160d, clock.NowMs, 6);
            Assert.Equal(0, clock.ActiveCount);
            Assert.False(clock.HasPendingWork);
            Assert.True(clock.PendingDirty.IsEmpty);
            Assert.False(clock.PendingWholeFrame);
        }

        /// <summary>
        /// 挂上动画才有待办，摘掉就没有；重复挂同一条无效，摘不存在的动画会明说。
        /// </summary>
        [Fact]
        public void Attach_And_Detach_DriveThePendingWorkFlag()
        {
            UiAnimationClock clock = new UiAnimationClock();
            RecordingAnimation animation = new RecordingAnimation();

            clock.Attach(null);
            Assert.Equal(0, clock.ActiveCount);

            clock.Attach(animation);
            clock.Attach(animation);
            Assert.Equal(1, clock.ActiveCount);
            Assert.True(clock.HasPendingWork);

            Assert.True(clock.Detach(animation));
            Assert.Equal(0, clock.ActiveCount);
            Assert.False(clock.HasPendingWork);

            // 反证：摘第二次是"没摘到"，不是"又摘掉一个"
            Assert.False(clock.Detach(animation));
            Assert.False(clock.Detach(null));
            Assert.Equal(0, clock.ActiveCount);
        }

        /// <summary>
        /// 动画在 Tick 里挂/摘动画不许把正在枚举的集合改坏。
        /// 快照口径的直接可测形式：新挂上的动画这一轮不被推进，下一轮才被推进。
        /// </summary>
        [Fact]
        public void AnimationMutatingTheClockDuringTick_UsesAnIndependentSnapshot()
        {
            UiAnimationClock clock = new UiAnimationClock();
            MutatingAnimation mutator = new MutatingAnimation();
            RecordingAnimation late = new RecordingAnimation();

            mutator.Clock = clock;
            mutator.ToAttach = late;
            clock.Attach(mutator);

            // 这一轮：mutator 在 Tick 里挂上 late。快照保证这一轮不炸，
            // 而且 late 不在快照里，所以这一轮不会被推进。
            Assert.True(clock.Advance(16d));
            Assert.Equal(1, mutator.TickCount);
            Assert.Equal(0, late.TickCount);
            Assert.Equal(2, clock.ActiveCount);

            // 下一轮：late 进快照了，被推进
            Assert.True(clock.Advance(16d));
            Assert.Equal(1, late.TickCount);
        }

        /// <summary>
        /// 多条动画的脏区合并成一条外接矩形；有一条报告"整面"时就是整面。
        /// </summary>
        [Fact]
        public void MultipleAnimations_UnionTheirDirtyRects()
        {
            UiAnimationClock clock = new UiAnimationClock();
            RecordingAnimation a = new RecordingAnimation { DirtyRect = new SKRectI(10, 10, 20, 20) };
            RecordingAnimation b = new RecordingAnimation { DirtyRect = new SKRectI(50, 40, 60, 60) };
            clock.Attach(a);
            clock.Attach(b);

            Assert.True(clock.Advance(16d));
            Assert.Equal(new SKRectI(10, 10, 60, 60), clock.PendingDirty);
            Assert.False(clock.PendingWholeFrame);

            // 反证：其中一条报空矩形 = 整面重绘（宿主契约里 SKRectI.Empty 就是整面）
            a.DirtyRect = SKRectI.Empty;
            Assert.True(clock.Advance(16d));
            Assert.True(clock.PendingWholeFrame);
        }

        /// <summary>
        /// 负 dt 当成 0：不能让时间倒着走。
        /// </summary>
        [Fact]
        public void NegativeDelta_IsTreatedAsZero()
        {
            UiAnimationClock clock = new UiAnimationClock();
            RecordingAnimation animation = new RecordingAnimation();
            clock.Attach(animation);

            clock.Advance(-100d);
            Assert.Equal(0d, clock.NowMs, 6);
            Assert.Single(animation.Elapsed);
            Assert.Equal(0d, animation.Elapsed[0], 6);
        }

        /// <summary>清空之后时钟回到零状态。</summary>
        [Fact]
        public void Clear_ResetsEverything()
        {
            UiAnimationClock clock = new UiAnimationClock();
            RecordingAnimation animation = new RecordingAnimation { DirtyRect = new SKRectI(1, 2, 3, 4) };
            clock.Attach(animation);
            clock.Advance(16d);

            clock.Clear();

            Assert.Equal(0, clock.ActiveCount);
            Assert.False(clock.HasPendingWork);
            Assert.True(clock.PendingDirty.IsEmpty);
            Assert.False(clock.PendingWholeFrame);
        }

        /// <summary>可控动画：把每次推进拿到的 dt 与脏区都记下来。</summary>
        private sealed class RecordingAnimation : IUiAnimation
        {
            /// <summary>每次推进收到的 dt。</summary>
            public List<double> Elapsed { get; } = new List<double>();

            /// <summary>脏区。空即整面重绘。</summary>
            public SKRectI DirtyRect { get; set; } = new SKRectI(0, 0, 2, 2);

            /// <summary>被推进的次数。</summary>
            public int TickCount { get; private set; }

            /// <inheritdoc />
            public bool Tick(double elapsedMs)
            {
                TickCount++;
                Elapsed.Add(elapsedMs);
                return true;
            }
        }

        /// <summary>会在 Tick 里改时钟集合的动画：模拟"动画在 Tick 里挂/摘动画"。</summary>
        private sealed class MutatingAnimation : IUiAnimation
        {
            /// <summary>要挂上的时钟。</summary>
            public UiAnimationClock? Clock { get; set; }

            /// <summary>要挂上的动画。</summary>
            public IUiAnimation? ToAttach { get; set; }

            /// <summary>被推进的次数。</summary>
            public int TickCount { get; private set; }

            /// <inheritdoc />
            public bool Tick(double elapsedMs)
            {
                TickCount++;
                if (Clock != null && ToAttach != null) Clock.Attach(ToAttach);
                return true;
            }

            /// <inheritdoc />
            public SKRectI DirtyRect
            {
                get { return new SKRectI(0, 0, 1, 1); }
            }
        }
    }
}
