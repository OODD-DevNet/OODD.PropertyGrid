// Avalonia 宿主适配 · 自绘表面基座。
//
// 它把"UI 线程录制 → 渲染线程重放"这条唯一安全的路径收在一处，
// 让属性网格控件与下拉弹层表面共用同一套纪律。
//
// 线程纪律（FINDINGS 第 1 条，**这条腿最容易翻车的地方**）：
//   11.3.18 的合成器挂在独立 IRenderLoop 上，ICustomDrawOperation.Render 发生在
//   **渲染线程**，不在 UI 线程；而指针、键盘、计时器全在 UI 线程。
//   内核渲染会清空并重建命中表，输入处理又在读同一批数据——
//   跨线程直接对内核开画就是数据竞争。
//   所以：内容在 UI 线程录成 SKPicture（Control.Render 在 UI 线程被调用），
//   渲染线程只做 canvas.DrawPicture(picture)，一个内核字段都不碰。
//
// DPI（FINDINGS 第 3 条）：
//   11.3.18 里 Avalonia 已经把 RenderScaling 乘进画布矩阵了
//   （DrawingContextImpl 构造时 _postTransform = CreateScale(dpi/96)，
//   ServerVisualRenderContext 又把视觉的全局矩阵写进 Canvas.Transform）。
//   租出来的 SKCanvas 拿到的就是设备像素 CTM，宿主再 Scale 一次就是二次换算。
//   所以这里录出来的 picture 是**逻辑单位**的，重放时框架的 CTM 负责乘那一次。

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Rendering;
using Avalonia.VisualTree;
using SkiaSharp;

namespace OODD.Ui.Hosts.Avalonia
{
    /// <summary>
    /// 用 Skia 直接出帧的 Avalonia 控件基座。
    /// </summary>
    public abstract class AvaloniaSkiaPictureControl : Control, ICustomHitTest
    {
        private readonly SKPictureRecorder _recorder = new SKPictureRecorder();
        private SKPicture? _picture;
        private bool _dirty = true;
        private int _deviceWidth;
        private int _deviceHeight;
        private bool _inRenderPass;
        private bool _invalidateQueued;

        /// <summary>构造基座。</summary>
        protected AvaloniaSkiaPictureControl()
        {
            DrawOperation = new AvaloniaGridDrawOperation();
        }

        /// <summary>绘制操作。无头测试拿它断言命中测试不是恒 false。</summary>
        public AvaloniaGridDrawOperation DrawOperation { get; }

        /// <summary>
        /// 系统的缩放倍率（设备像素 / 逻辑单位）。唯一的缩放源是 <c>VisualRoot.RenderScaling</c>，
        /// 系统缩放中途变了（远程桌面、换显示器）就靠它转告表面，别处不再乘一次。
        /// </summary>
        public double NativeScaling
        {
            get
            {
                IRenderRoot? root = VisualRoot;
                if (root != null)
                {
                    double scaling = root.RenderScaling;
                    if (scaling > 0.0001) return scaling;
                }

                return 1.0;
            }
        }

        /// <summary>请求出一帧：下一次渲染回调会重新录制内容。</summary>
        /// <remarks>
        /// 渲染通道内**禁止**同步 <c>InvalidateVisual()</c>：内核渲染的尾帧调度
        /// （UiRoot.OnAfterFrame → InvalidateRequested）可能正发生在本控件的 Render 里，
        /// 那时 Avalonia 11 会抛 <c>Visual was invalidated during the render pass</c> 直接闪退。
        /// 此刻只标记脏，并把"补一次失效"排到渲染通道之后——这一帧反正画的就是刚录的内容。
        /// </remarks>
        public void RequestFrame()
        {
            _dirty = true;
            if (_inRenderPass)
            {
                if (!_invalidateQueued)
                {
                    _invalidateQueued = true;
                    global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                    {
                        _invalidateQueued = false;
                        InvalidateVisual();
                    }, global::Avalonia.Threading.DispatcherPriority.Background);
                }

                return;
            }

            InvalidateVisual();
        }

        /// <summary>
        /// 在 UI 线程把这一帧录进画布。画布的坐标系是**逻辑单位**（不要自己再乘 DPI）。
        /// </summary>
        /// <param name="canvas">录制画布。</param>
        /// <param name="nativeScaling">系统的缩放倍率。</param>
        /// <param name="deviceWidth">设备像素宽。</param>
        /// <param name="deviceHeight">设备像素高。</param>
        protected abstract void RecordFrame(SKCanvas canvas, double nativeScaling, int deviceWidth, int deviceHeight);

        /// <summary>
        /// 框架在 UI 线程收集绘制命令时调用。录制也发生在这里——这是唯一被允许触碰内核的线程。
        /// </summary>
        /// <param name="context">Avalonia 的绘制上下文。</param>
        public sealed override void Render(DrawingContext context)
        {
            if (context == null) return;

            _inRenderPass = true;
            try
            {
                double native = NativeScaling;
                int deviceWidth = (int)Math.Round(Bounds.Width * native);
                int deviceHeight = (int)Math.Round(Bounds.Height * native);
                if (deviceWidth < 1 || deviceHeight < 1) return;

                if (_dirty || _picture == null || deviceWidth != _deviceWidth || deviceHeight != _deviceHeight)
                {
                    Capture(deviceWidth, deviceHeight, native);
                }

                SKPicture? picture = _picture;
                if (picture == null) return;

                // 绘制操作的 Bounds 用控件本地 DIP：11.3.18 的 RenderDataCustomNode.Bounds
                // 就是这个视觉自己的内容边界（接口文档写 "global coordinates"，
                // 但调用点没有再乘变换——按实际行为来）。
                DrawOperation.Update(new Rect(Bounds.Left, Bounds.Top, Bounds.Width, Bounds.Height), picture);
                context.Custom(DrawOperation);
            }
            finally
            {
                _inRenderPass = false;
            }
        }

        /// <summary>
        /// 命中测试。11.3.18 的 CompositionDrawListVisual.HitTest 先看 Visual 有没有实现
        /// ICustomHitTest，实现了就**不再查询绘制操作**的 HitTest。参数是控件本地 DIP 坐标。
        /// 实现它是第二道保险：录制失败或空帧时绘制操作不在列表里，指针事件仍要能进来。
        /// </summary>
        /// <param name="point">控件本地 DIP 坐标。</param>
        /// <returns>是否命中。</returns>
        public bool HitTest(Point point)
        {
            return new Rect(0, 0, Bounds.Width, Bounds.Height).Contains(point);
        }

        /// <summary>释放录制资源（picture 与 recorder 都是原生句柄，不能等 GC）。</summary>
        public virtual void DisposeResources()
        {
            _picture?.Dispose();
            _picture = null;
            _recorder.Dispose();
        }

        /// <summary>录一帧。</summary>
        /// <param name="deviceWidth">设备像素宽。</param>
        /// <param name="deviceHeight">设备像素高。</param>
        /// <param name="native">系统的缩放倍率。</param>
        private void Capture(int deviceWidth, int deviceHeight, double native)
        {
            float logicalWidth = (float)(deviceWidth / native);
            float logicalHeight = (float)(deviceHeight / native);
            if (logicalWidth < 1f || logicalHeight < 1f) return;

            SKPicture? next = null;
            using (SKCanvas? recording = _recorder.BeginRecording(new SKRect(0f, 0f, logicalWidth, logicalHeight)))
            {
                if (recording == null) return;
                RecordFrame(recording, native, deviceWidth, deviceHeight);
                next = _recorder.EndRecording();
            }

            if (next == null) return;

            _picture?.Dispose();
            _picture = next;
            _deviceWidth = deviceWidth;
            _deviceHeight = deviceHeight;
            _dirty = false;
        }
    }
}
