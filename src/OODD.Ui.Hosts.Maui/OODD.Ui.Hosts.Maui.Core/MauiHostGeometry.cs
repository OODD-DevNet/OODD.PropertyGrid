// MAUI 宿主的坐标换算：这条腿上**唯一**一处乘除。
//
// 三条口径（全工程只在这里出现一次乘除）：
//   1. 内核一律用逻辑单位（96dpi 基准）绘制；
//   2. 宿主交给基座的画布若没有预乘缩放，基座替它乘一次（canvas.Scale）。
//      MAUI 走的是 SKCanvasView（SkiaSharp.Views.Maui.Controls），它的表面是设备像素、
//      框架不预缩放，所以基座乘一次是对的，宿主不得再乘；
//   3. 宿主给的指针坐标必须是逻辑坐标（DIP/pt），不许再除一次 scale；
//      设备像素矩形（脏区、IME 候选窗位置、弹层位置）由内核产出，
//      宿主摆放时**只在摆放处**除一次 scale。
//
// 这里做成独立的纯函数静态类，是为了让"换算只做一次"这件事能被无头自检直接调用核对，
// 而不是散在事件处理器里靠人眼盯。

using System;

namespace OODD.Ui.Hosts.Maui
{
    /// <summary>MAUI 宿主的坐标换算。纯函数，无框架依赖。</summary>
    public static class MauiHostGeometry
    {
        /// <summary>设备像素 x → 逻辑坐标 x。</summary>
        /// <param name="deviceX">设备像素 x。</param>
        /// <param name="scale">设备像素 / 逻辑单位。</param>
        /// <returns>逻辑坐标 x。</returns>
        public static float ToLogicalX(float deviceX, float scale)
        {
            return deviceX / SafeScale(scale);
        }

        /// <summary>设备像素 y → 逻辑坐标 y。</summary>
        /// <param name="deviceY">设备像素 y。</param>
        /// <param name="scale">设备像素 / 逻辑单位。</param>
        /// <returns>逻辑坐标 y。</returns>
        public static float ToLogicalY(float deviceY, float scale)
        {
            return deviceY / SafeScale(scale);
        }

        /// <summary>逻辑坐标 x → 设备像素 x。</summary>
        /// <param name="logicalX">逻辑坐标 x。</param>
        /// <param name="scale">设备像素 / 逻辑单位。</param>
        /// <returns>设备像素 x。</returns>
        public static float ToDeviceX(float logicalX, float scale)
        {
            return logicalX * SafeScale(scale);
        }

        /// <summary>逻辑坐标 y → 设备像素 y。</summary>
        /// <param name="logicalY">逻辑坐标 y。</param>
        /// <param name="scale">设备像素 / 逻辑单位。</param>
        /// <returns>设备像素 y。</returns>
        public static float ToDeviceY(float logicalY, float scale)
        {
            return logicalY * SafeScale(scale);
        }

        /// <summary>缩放系数兜底。非正数一律当 1（第一帧还没量到缩放时会遇到）。</summary>
        /// <param name="scale">设备像素 / 逻辑单位。</param>
        /// <returns>可用的缩放系数。</returns>
        public static float SafeScale(float scale)
        {
            return scale > 0f ? scale : 1f;
        }
    }
}
