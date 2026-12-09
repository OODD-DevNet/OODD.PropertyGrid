// UiRoot 的帧腿：把 partial 钩子接上。
//
// Core 里的 UiRoot 声明了三个空的 partial 方法：
//   OnBeforeFrame / OnAfterFrame / OnFocusChanged。
// partial 方法在一个程序集里只能有一个实现，所以这三个实现归帧腿，
// 输入腿与编辑器腿都不许再写一份——否则整个程序集编译不过。
//
// 延迟创建帧调度器：Core 的构造函数是只读契约文件，没法在里面加初始化语句，
// 所以调度器在第一次访问时才建。UI 线程单线程访问，延迟创建是安全的。

using SkiaSharp;
using OODD.Ui.Frame;

namespace OODD.Ui.Core
{
    public sealed partial class UiRoot
    {
        private UiFrameScheduler? _frames;

        /// <summary>
        /// 帧调度器。宿主用它请求帧、推进时钟、标脏。
        /// </summary>
        public UiFrameScheduler Frames
        {
            get
            {
                if (_frames == null) _frames = new UiFrameScheduler(Host);
                return _frames;
            }
        }

        /// <summary>请求重绘一帧（整面）。</summary>
        public void RequestFrame()
        {
            Frames.RequestFrame();
        }

        /// <summary>把一块区域标脏。参数是设备像素。</summary>
        /// <param name="deviceRect">设备像素矩形。</param>
        public void Invalidate(SKRectI deviceRect)
        {
            Frames.Invalidate(deviceRect);
        }

        /// <summary>
        /// 推进帧时钟。宿主在自己的定时器里调它；
        /// 没有待办动画时它不会请求新帧，宿主据此可以停表。
        /// </summary>
        /// <param name="elapsedMs">距上次推进经过的毫秒数。</param>
        /// <returns>这一帧是否有可见变化。</returns>
        public bool Tick(double elapsedMs)
        {
            return Frames.Advance(elapsedMs);
        }

        partial void OnBeforeFrame()
        {
            Frames.BeginFrame();
        }

        partial void OnAfterFrame()
        {
            Frames.EndFrame();
        }

        partial void OnFocusChanged()
        {
            // 焦点圈与插入符的可见性都随焦点变，不请求帧就会留下一帧旧画面。
            Frames.RequestFrame();
        }
    }
}
