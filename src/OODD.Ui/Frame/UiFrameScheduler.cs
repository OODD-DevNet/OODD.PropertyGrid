// 帧调度器：决定"要不要下一帧"与"这一帧要重画哪一块"。
//
// 三条硬规矩：
//   1. 一帧只调一次宿主 Invalidate。几十处变化合并成一条行带集合，
//      一次交给宿主，宿主重画一遍就够。
//   2. 空闲停表。没有待办动画、也没有任何脏区时，不请求帧、不调 Invalidate。
//      常驻 60fps 循环在这个内核里不存在。
//   3. 帧请求与宿主重绘是两件事：RequestFrame 表示"我要下一帧"，
//      Invalidate 表示"这一帧之后这块地方脏了"。前者触发渲染，后者告诉宿主脏在哪。
//
// 坐标口径：脏区是设备像素（宿主拿去裁剪重绘），逻辑换算只在这一层做一次。

using System;
using SkiaSharp;
using OODD.Ui.Core;

namespace OODD.Ui.Frame
{
    /// <summary>帧调度器：帧请求、脏区合并、空闲停表。</summary>
    public sealed class UiFrameScheduler
    {
        private readonly IUiHost _host;
        private readonly UiDirtyRegion _dirty = new UiDirtyRegion();
        private readonly UiAnimationClock _clock = new UiAnimationClock();
        private bool _wholeFrame;
        private bool _pendingFrame;
        private bool _disposed;

        /// <summary>本轮"已经请宿主安排过一次重绘"没有。一帧至多请一次。</summary>
        private bool _repaintRequested;

        /// <summary>构造帧调度器。</summary>
        /// <param name="host">宿主契约。</param>
        public UiFrameScheduler(IUiHost host)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
        }

        /// <summary>动画时钟。宿主在定时器里推进它。</summary>
        public UiAnimationClock Clock
        {
            get { return _clock; }
        }

        /// <summary>本帧累积的脏区。</summary>
        public UiDirtyRegion Dirty
        {
            get { return _dirty; }
        }

        /// <summary>
        /// 帧请求累计次数。内核每决定"要下一帧"就 +1。
        /// 空闲停表的判据就是它：空闲时它不再增长。
        /// </summary>
        public int FrameRequestCount { get; private set; }

        /// <summary>实际调用宿主 Invalidate 的次数。一帧至多一次。</summary>
        public int InvalidateCallCount { get; private set; }

        /// <summary>实际请宿主"安排一次重绘"的次数。交互发生时立刻 +1，一帧至多一次。</summary>
        public int RequestRepaintCount { get; private set; }

        /// <summary>是否有待渲染的帧。</summary>
        public bool FramePending
        {
            get { return _pendingFrame; }
        }

        /// <summary>
        /// 请求一帧（整面重绘）。这是"内容变了"的通用入口。
        /// </summary>
        public void RequestFrame()
        {
            if (_disposed) return;
            _wholeFrame = true;
            _pendingFrame = true;
            FrameRequestCount++;
            ScheduleRepaint();
        }

        /// <summary>
        /// 把一块区域标脏（设备像素）。只画了这一块，就不必重画整面。
        /// </summary>
        /// <param name="deviceRect">设备像素矩形。</param>
        public void Invalidate(SKRectI deviceRect)
        {
            if (_disposed) return;
            if (!UiRects.HasArea(deviceRect)) return;
            _dirty.Add(deviceRect);
            _pendingFrame = true;
            FrameRequestCount++;
            ScheduleRepaint();
        }

        /// <summary>
        /// 推进时钟。有动画产生了可见变化就请求下一帧。
        /// </summary>
        /// <param name="elapsedMs">距上次推进经过的毫秒数。</param>
        /// <returns>这一帧是否有可见变化。</returns>
        public bool Advance(double elapsedMs)
        {
            if (_disposed) return false;
            bool changed = Clock.Advance(elapsedMs);
            if (!changed) return false;

            // 动画的损伤范围直接进脏区：插入符闪一下只该让宿主重画那一小块，
            // 整面重绘会把这条路径的意义抹掉。
            if (Clock.PendingWholeFrame) _wholeFrame = true;
            else if (UiRects.HasArea(Clock.PendingDirty)) _dirty.Add(Clock.PendingDirty);

            _pendingFrame = true;
            FrameRequestCount++;
            ScheduleRepaint();
            return true;
        }

        /// <summary>
        /// 把"内核已经挂了待办帧"这件事立刻交给宿主去安排一次绘制。
        ///
        /// 为什么必须在这里：帧尾（<see cref="EndFrame"/>）的 <see cref="IUiHost.Invalidate"/> 只在真的开始绘制后才会走到——
        /// 可那次绘制本身又得先由宿主被唤醒才会发生。两者互相掐着，结果就是"点了没反应"。
        /// 这里补那只手：交互（或动画）一发生，立刻请宿主排一次绘制；一帧只请一次（<see cref="_repaintRequested"/>），
        /// 连续的输入消息合并成一次唤醒。宿主被唤醒后真的绘制，帧尾再报告精确脏区。
        /// </summary>
        private void ScheduleRepaint()
        {
            if (_repaintRequested) return;
            _repaintRequested = true;
            _host.RequestRepaint();
            RequestRepaintCount++;
        }

        /// <summary>
        /// 帧开始。这里**不清**脏区：帧之间累积的损伤正是本帧画完之后要报告给宿主的内容，
        /// 在这里清掉就等于把"上一帧末尾改了东西"这条信息丢了，宿主永远等不到重绘通知。
        /// 脏区在 <see cref="EndFrame"/> 报出去之后才清。
        /// </summary>
        public void BeginFrame()
        {
        }

        /// <summary>
        /// 帧结束：把本帧的脏区合并成一条，一次交给宿主。
        /// 没有脏区也不请求整面重绘时，什么都不做——这就是空闲停表。
        /// </summary>
        public void EndFrame()
        {
            if (_disposed) return;

            if (_wholeFrame)
            {
                // SKRectI.Empty 在宿主契约里表示"整面重绘"。
                _host.Invalidate(SKRectI.Empty);
                InvalidateCallCount++;
            }
            else if (!_dirty.IsEmpty)
            {
                _host.Invalidate(_dirty.Bounds);
                InvalidateCallCount++;
            }

            // 报出去之后才清：同一帧里报告的内容与被清掉的内容必须一一对应，
            // 否则下一帧会重复报告同一块，宿主就白重绘一次。
            _dirty.Clear();
            _wholeFrame = false;
            _pendingFrame = false;

            // 这一轮"请宿主排绘制"已随本次渲染完成，下一轮交互可以重新请。
            _repaintRequested = false;
        }

        /// <summary>
        /// 释放调度器：断开时钟上的动画，此后调度器不再响应任何请求。
        /// </summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _clock.Clear();
        }
    }
}
