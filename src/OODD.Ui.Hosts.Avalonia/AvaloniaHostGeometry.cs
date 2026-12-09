// Avalonia 宿主适配 · 坐标换算（纯函数）。
//
// 为什么单独成文件：坐标换算是这条腿最容易出二次换算的地方，
// 而"换算写在哪一行"必须能被无头测试直接看见。所以它既不依赖 Avalonia 类型，
// 也不依赖窗口与渲染器——四个函数全是纯的 double 进 double 出。
//
// 三条口径（与 src/OODD.Ui/Hosting/UiHostBase.cs 的文件头一致）：
//   1. 内核一律用逻辑单位（96dpi 基准 = DIP）绘制；
//   2. 宿主给内核的指针坐标是逻辑坐标（DIP/pt），**不许再除一次 scale**；
//   3. 设备像素矩形由内核产出，宿主摆放时**只在摆放那一处**除一次 scale。
//
// Avalonia 侧的特别之处（11.3.18 实测）：
//   Avalonia 已经把 RenderScaling 乘进画布矩阵（DrawingContextImpl 的 _postTransform
//   与 ServerVisualRenderContext 写进 Canvas.Transform 的视觉全局矩阵），
//   所以"逻辑 → 设备"的换算在**绘制路径上已经发生过了**；
//   宿主这边只负责把内核产出的**设备像素矩形**换回控件本地 DIP（IME 候选窗定位）。
//   换句话说：绘制路径上一次都不换，输入路径上一次都不换，只有摆放路径换一次。

namespace OODD.Ui.Hosts.Avalonia
{
    /// <summary>
    /// Avalonia 宿主适配的坐标换算。四个函数都是纯函数，无头测试可直接调用。
    /// </summary>
    public static class AvaloniaHostGeometry
    {
        /// <summary>
        /// 指针坐标（DIP）→ 内核逻辑坐标。**恒等**。
        /// </summary>
        /// <param name="dipX">Avalonia 给的 x（DIP，已经是 96dpi 基准的逻辑单位）。</param>
        /// <returns>内核逻辑 x。</returns>
        /// <remarks>
        /// Avalonia 的指针事件位置本来就是 DIP。再除一次 scale 就是二次换算——
        /// 症状是 200% 下命中偏上/偏下半个格子。
        /// </remarks>
        public static double ToLogicalX(double dipX)
        {
            return dipX;
        }

        /// <summary>
        /// 指针坐标（DIP）→ 内核逻辑坐标。**恒等**。
        /// </summary>
        /// <param name="dipY">Avalonia 给的 y（DIP）。</param>
        /// <returns>内核逻辑 y。</returns>
        public static double ToLogicalY(double dipY)
        {
            return dipY;
        }

        /// <summary>
        /// 设备像素 → 内核逻辑坐标。
        /// </summary>
        /// <param name="deviceX">设备像素 x。</param>
        /// <param name="scale">设备像素 / 逻辑单位。</param>
        /// <returns>逻辑 x。</returns>
        public static double ToLogicalX(double deviceX, double scale)
        {
            return deviceX / SafeScale(scale);
        }

        /// <summary>
        /// 设备像素 → 内核逻辑坐标。
        /// </summary>
        /// <param name="deviceY">设备像素 y。</param>
        /// <param name="scale">设备像素 / 逻辑单位。</param>
        /// <returns>逻辑 y。</returns>
        public static double ToLogicalY(double deviceY, double scale)
        {
            return deviceY / SafeScale(scale);
        }

        /// <summary>
        /// 内核逻辑坐标 → 设备像素。
        /// </summary>
        /// <param name="logicalX">逻辑 x。</param>
        /// <param name="scale">设备像素 / 逻辑单位。</param>
        /// <returns>设备像素 x。</returns>
        public static double ToDeviceX(double logicalX, double scale)
        {
            return logicalX * SafeScale(scale);
        }

        /// <summary>
        /// 内核逻辑坐标 → 设备像素。
        /// </summary>
        /// <param name="logicalY">逻辑 y。</param>
        /// <param name="scale">设备像素 / 逻辑单位。</param>
        /// <returns>设备像素 y。</returns>
        public static double ToDeviceY(double logicalY, double scale)
        {
            return logicalY * SafeScale(scale);
        }

        /// <summary>缩放系数兜底：非正数按 1 处理，除零会让候选窗飞到无穷远。</summary>
        private static double SafeScale(double scale)
        {
            return scale > 0.0001 ? scale : 1.0;
        }
    }
}
