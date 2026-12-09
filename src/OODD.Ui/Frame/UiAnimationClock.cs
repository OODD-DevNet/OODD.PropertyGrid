// 动画时钟：帧时间的唯一来源。
//
// 三条纪律：
//   1. 时钟不自己跑。宿主在自己的定时器里调 Advance，时钟只做累加。
//      自跑就变成了常驻 60fps 循环，空闲时照样烧 CPU——那正是"空闲停表"要消灭的东西。
//   2. 没有挂动画就没有待办。挂着的动画数是"要不要下一帧"的唯一依据。
//   3. 推进动画时的集合快照要独立。动画在 Tick 里挂/摘动画是常见写法，
//      边枚举边改就是 Collection was modified。

using System;
using System.Collections.Generic;
using SkiaSharp;
using OODD.Ui.Core;

namespace OODD.Ui.Frame
{
    /// <summary>
    /// 动画时钟：推进挂在它上面的待办动画，并报告这一帧有没有可见变化。
    /// </summary>
    public sealed class UiAnimationClock
    {
        private readonly List<IUiAnimation> _animations = new List<IUiAnimation>();
        private readonly List<IUiAnimation> _tickBuffer = new List<IUiAnimation>();
        private double _nowMs;

        /// <summary>时钟累计的毫秒数。</summary>
        public double NowMs
        {
            get { return _nowMs; }
        }

        /// <summary>当前挂着的动画数。</summary>
        public int ActiveCount
        {
            get { return _animations.Count; }
        }

        /// <summary>是否还有待办动画。为 false 时宿主可以停表。</summary>
        public bool HasPendingWork
        {
            get { return _animations.Count > 0; }
        }

        /// <summary>上一次推进产生的脏区（设备像素）。</summary>
        public SKRectI PendingDirty { get; private set; }

        /// <summary>
        /// 上一次推进里是否有动画要求整面重绘。
        /// 约定与宿主契约一致：脏区为空即"整面重绘"——
        /// 插入符闪烁这类动画不知道自己占多大地方，它只知道"我变了"。
        /// </summary>
        public bool PendingWholeFrame { get; private set; }

        /// <summary>
        /// 挂一条待办动画。挂上之后时钟每帧都会推进它。
        /// </summary>
        /// <param name="animation">动画。为 null 时什么也不做。</param>
        public void Attach(IUiAnimation? animation)
        {
            if (animation == null) return;
            if (_animations.Contains(animation)) return;
            _animations.Add(animation);
        }

        /// <summary>
        /// 摘掉一条待办动画。摘掉之后时钟不再推进它，也不再因为它请求帧。
        /// </summary>
        /// <param name="animation">动画。</param>
        /// <returns>是否确实摘掉了。</returns>
        public bool Detach(IUiAnimation? animation)
        {
            if (animation == null) return false;
            return _animations.Remove(animation);
        }

        /// <summary>摘掉全部待办动画。</summary>
        public void Clear()
        {
            _animations.Clear();
            _tickBuffer.Clear();
            PendingDirty = SKRectI.Empty;
            PendingWholeFrame = false;
        }

        /// <summary>
        /// 推进时钟。返回 true 表示这一帧有可见变化，宿主应当重绘。
        /// </summary>
        /// <param name="elapsedMs">距上次推进经过的毫秒数。</param>
        public bool Advance(double elapsedMs)
        {
            if (elapsedMs < 0d) elapsedMs = 0d;
            _nowMs += elapsedMs;

            if (_animations.Count == 0)
            {
                PendingDirty = SKRectI.Empty;
                PendingWholeFrame = false;
                return false;
            }

            // 快照：动画在 Tick 里挂/摘动画时，正在枚举的集合不能被改。
            _tickBuffer.Clear();
            _tickBuffer.AddRange(_animations);

            bool changed = false;
            bool wholeFrame = false;
            SKRectI dirty = SKRectI.Empty;
            for (int i = 0; i < _tickBuffer.Count; i++)
            {
                IUiAnimation animation = _tickBuffer[i];
                if (!animation.Tick(elapsedMs)) continue;
                changed = true;
                SKRectI rect = animation.DirtyRect;
                if (UiRects.IsUnspecified(rect))
                {
                    // 范围未指定即整面重绘，与宿主契约里 SKRectI.Empty 的含义一致。
                    wholeFrame = true;
                    continue;
                }
                // 退化矩形（零宽或零高）没有面积，不算脏区，也不该拖成整面重绘。
                if (!UiRects.HasArea(rect)) continue;
                dirty = Union(dirty, rect);
            }

            PendingDirty = dirty;
            PendingWholeFrame = wholeFrame;
            return changed;
        }

        private static SKRectI Union(SKRectI a, SKRectI b)
        {
            if (UiRects.IsUnspecified(a)) return b;
            if (UiRects.IsUnspecified(b)) return a;
            int left = Math.Min(a.Left, b.Left);
            int top = Math.Min(a.Top, b.Top);
            int right = Math.Max(a.Right, b.Right);
            int bottom = Math.Max(a.Bottom, b.Bottom);
            return new SKRectI(left, top, right, bottom);
        }
    }
}
