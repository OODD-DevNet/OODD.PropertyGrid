// 根对象与帧腿的接缝测试。
//
// 三条口径：
//   1. 焦点变化要请求一帧（焦点框会重画）。
//   2. 一帧至多通知宿主一次；没有待办时一次也不通知（这就是空闲停表）。
//   3. 帧之间发出的整面请求不能被"帧开始"吃掉。

using System;
using SkiaSharp;
using Xunit;
using OODD.Ui.Core;

namespace OODD.Ui.Tests
{
    /// <summary>根对象帧调度测试。</summary>
    public sealed class UiRootFrameTests
    {
        /// <summary>焦点变化请求一帧；焦点没变则不请求。</summary>
        [Fact]
        public void FocusChange_RequestsOneFrame_AndOnlyWhenFocusActuallyChanged()
        {
            using (UiTestHost host = new UiTestHost())
            using (UiRoot root = new UiRoot(host))
            {
                int before = root.Frames.FrameRequestCount;

                UiTestWidget widget = new UiTestWidget(40f, 20f);
                root.SetFocus(widget);
                Assert.Equal(before + 1, root.Frames.FrameRequestCount);
                Assert.True(root.Frames.FramePending);
                Assert.Equal(1, widget.FocusInCount);

                // 负对照：焦点没变，不该再请求帧。
                root.SetFocus(root.FocusedWidget);
                Assert.Equal(before + 1, root.Frames.FrameRequestCount);
                Assert.Equal(1, widget.FocusInCount);

                // 焦点真的换了，再请求一帧。
                UiTestWidget other = new UiTestWidget(40f, 20f);
                root.SetFocus(other);
                Assert.Equal(before + 2, root.Frames.FrameRequestCount);
                Assert.Equal(1, widget.FocusOutCount);
            }
        }

        /// <summary>
        /// 渲染一帧只通知宿主一次；之后没有待办就不再通知。
        /// </summary>
        [Fact]
        public void Render_NotifiesHostOnce_AndThenGoesIdle()
        {
            using (UiTestHost host = new UiTestHost())
            using (UiRoot root = new UiRoot(host))
            {
                root.RequestFrame();
                root.Render();

                Assert.Single(host.Invalidations);
                Assert.Equal(SKRectI.Empty, host.Invalidations[0]);
                Assert.Equal(1, root.Frames.InvalidateCallCount);

                // 负对照：再渲染几帧，没有任何待办，宿主一次都不该被通知。
                for (int i = 0; i < 5; i++)
                {
                    root.Render();
                }
                Assert.Single(host.Invalidations);
                Assert.Equal(1, root.Frames.InvalidateCallCount);
            }
        }

        /// <summary>
        /// 局部损伤以合并后的矩形通知宿主。
        /// </summary>
        [Fact]
        public void PartialDamage_IsReportedAsTheMergedRect()
        {
            using (UiTestHost host = new UiTestHost())
            using (UiRoot root = new UiRoot(host))
            {
                root.Invalidate(new SKRectI(4, 5, 14, 15));
                root.Invalidate(new SKRectI(40, 50, 60, 70));
                root.Render();

                Assert.Single(host.Invalidations);
                Assert.Equal(new SKRectI(4, 5, 60, 70), host.Invalidations[0]);
                Assert.False(host.Invalidations[0].IsEmpty, "局部损伤不该被报成整面重绘");
            }
        }

        /// <summary>
        /// 绘制真的发生了（画布上有内容），而且渲染没有把宿主通知重复发出。
        /// </summary>
        [Fact]
        public void Render_ActuallyPaints_AndDoesNotNotifyTwice()
        {
            using (UiTestHost host = new UiTestHost())
            using (UiRoot root = new UiRoot(host))
            {
                root.Render();

                SKPixmap? pixmap = host.Surface.PeekPixels();
                Assert.NotNull(pixmap);
                SKColor panel = root.Theme.PanelColor;
                SKColor actual = pixmap!.GetPixelColor(pixmap.Width / 2, pixmap.Height / 2);
                Assert.Equal(panel.Red, actual.Red);
                Assert.Equal(panel.Green, actual.Green);
                Assert.Equal(panel.Blue, actual.Blue);

                // 什么都没请求 ⇒ 宿主没被通知（零墨负对照）。
                Assert.Empty(host.Invalidations);
            }
        }
    }
}
