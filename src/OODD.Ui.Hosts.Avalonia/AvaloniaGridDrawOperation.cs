// Avalonia 宿主适配 · 自绘绘制操作。
//
// 为什么是"UI 线程录 SKPicture、渲染线程只重放"：
//   Avalonia 11.3.18 的合成器挂在独立 IRenderLoop 上，ICustomDrawOperation.Render
//   发生在**渲染线程**；指针、键盘、计时器全在 UI 线程。
//   内核渲染会清空并重建命中表，输入处理又在读同一批数据——
//   在渲染线程里直接对内核开画就是数据竞争（FINDINGS 第 1 条）。
//   所以：内容在 UI 线程录成 SKPicture，渲染线程一个模型字段都不碰，只 DrawPicture。
//
// 命中测试（FINDINGS 第 2 条，**实测过的坑，改这一行前先读**）：
//   11.3.18 里 CompositionRenderData.HitTest 逐条问绘制操作，全 false 就整块跳过——
//   **画面照常显示，但 PointerPressed/Moved/Released/Wheel 一个都收不到**。
//   之前写成 `=> false`（想着"命中交给模型二级判定"），症状是"点不动任何东西"，
//   极易被误判成样例接线或 DPI 换算问题。
//   所以这里对绘制区内的点必须返回 true。
//   视觉自己的 ICustomHitTest 是第二道保险：CompositionDrawListVisual.HitTest
//   **优先**问视觉有没有实现它，实现了就不再走绘制操作那条路——两道都得在。

using System;
using Avalonia;
using Avalonia.Media;
using Avalonia.Rendering;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace OODD.Ui.Hosts.Avalonia
{
    /// <summary>
    /// 把一段录好的 <see cref="SKPicture"/> 重放到 Avalonia 的画布上。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 本类型是**独立**的：构造它不需要 Avalonia 运行时、不需要窗口、不需要控件。
    /// 无头测试因此可以直接造一个"假绘制操作"来断言命中测试不是恒 false。
    /// </para>
    /// <para>
    /// 绘制路径上**一次缩放都不加**：Avalonia 已经把 RenderScaling 乘进画布矩阵了
    /// （DrawingContextImpl 的 _postTransform 与 ServerVisualRenderContext 写进
    /// Canvas.Transform 的视觉全局矩阵），这里再乘一次就是二次换算。
    /// </para>
    /// </remarks>
    public sealed class AvaloniaGridDrawOperation : ICustomDrawOperation
    {
        private Rect _bounds;
        private SKPicture? _picture;

        /// <summary>构造一个还没有内容的绘制操作。</summary>
        public AvaloniaGridDrawOperation()
        {
        }

        /// <summary>构造一个带内容与边界的绘制操作。</summary>
        /// <param name="bounds">绘制区（控件本地 DIP）。</param>
        /// <param name="picture">录好的画面。</param>
        public AvaloniaGridDrawOperation(Rect bounds, SKPicture picture)
        {
            _bounds = bounds;
            _picture = picture;
        }

        /// <summary>绘制区（控件本地 DIP）。</summary>
        public Rect Bounds
        {
            get { return _bounds; }
        }

        /// <summary>当前这一帧的画面。</summary>
        public SKPicture? Picture
        {
            get { return _picture; }
        }

        /// <summary>
        /// 最近一次重放所在的线程 id。
        /// </summary>
        /// <remarks>
        /// 重放发生在**渲染线程**上，而内核渲染发生在 UI 线程上——
        /// 这两个出口就是为了让无头测试能把"两条路不是同一条线程"量出来。
        /// </remarks>
        public int LastReplayThreadId { get; private set; }

        /// <summary>换一帧内容。</summary>
        /// <param name="bounds">绘制区（控件本地 DIP）。</param>
        /// <param name="picture">录好的画面。</param>
        public void Update(Rect bounds, SKPicture picture)
        {
            _bounds = bounds;
            _picture = picture;
        }

        /// <summary>
        /// 命中测试。**必须**对绘制区内的点返回 true，否则整块视觉收不到任何指针事件。
        /// </summary>
        /// <param name="p">控件本地 DIP 坐标。</param>
        /// <returns>是否命中。</returns>
        public bool HitTest(Point p)
        {
            return _bounds.Contains(p);
        }

        /// <summary>
        /// 渲染线程入口：只重放 picture，不读内核、不碰任何控件属性。
        /// </summary>
        /// <param name="context">Avalonia 的绘制上下文。</param>
        public void Render(ImmediateDrawingContext context)
        {
            LastReplayThreadId = Environment.CurrentManagedThreadId;

            if (context == null) return;

            SKPicture? picture = _picture;
            if (picture == null) return;

            // Avalonia 11.3.18 的 ImmediateDrawingContext.TryGetFeature 是**非泛型**的
            // object TryGetFeature(Type)（实测：类型全名是 Avalonia.Media.ImmediateDrawingContext，
            // 不在 Avalonia.Rendering 下），所以这里传 Type 再转型。
            ISkiaSharpApiLeaseFeature? leaseFeature =
                context.TryGetFeature(typeof(ISkiaSharpApiLeaseFeature)) as ISkiaSharpApiLeaseFeature;
            if (leaseFeature == null) return;

            using (ISkiaSharpApiLease lease = leaseFeature.Lease())
            {
                SKCanvas? canvas = lease.SkCanvas;
                if (canvas == null) return;

                int state = canvas.Save();
                canvas.DrawPicture(picture);
                canvas.RestoreToCount(state);
            }
        }

        /// <summary>释放。picture 由持有它的控件负责换帧时释放，这里不接管。</summary>
        public void Dispose()
        {
        }

        /// <inheritdoc />
        public bool Equals(ICustomDrawOperation? other)
        {
            return ReferenceEquals(this, other);
        }
    }
}
