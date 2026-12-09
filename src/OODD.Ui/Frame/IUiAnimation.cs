// 帧动画契约：一条挂在帧时钟上的待办动画。
//
// 空闲停表的全部逻辑都压在这一个接口上：
// 没有挂着动画 → 时钟推进不出帧 → 宿主可以停表；
// 挂着动画 → 时钟推进会翻转状态 → 内核请求下一帧。
// "待办"是这个词的全部含义——动画自己决定自己还要不要下一帧。

using SkiaSharp;

namespace OODD.Ui.Frame
{
    /// <summary>一条待办动画。</summary>
    public interface IUiAnimation
    {
        /// <summary>
        /// 推进一帧。返回 true 表示状态发生了可见变化，需要重绘。
        /// </summary>
        /// <param name="elapsedMs">距上次推进经过的毫秒数。</param>
        bool Tick(double elapsedMs);

        /// <summary>
        /// 本次变化对应的脏区（设备像素）。
        /// 返回 <see cref="SKRectI.Empty"/> 表示整面重绘。
        /// </summary>
        SKRectI DirtyRect { get; }
    }
}
