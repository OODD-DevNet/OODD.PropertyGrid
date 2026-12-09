// 坐标换算：独立成静态类，好让无头测试直接调用。
//
// 一条纪律：**设备→逻辑的除法只在这里发生一次**。
//   · 宿主拿到指针的设备像素坐标 → 在事件边界除一次 scale → 得到逻辑坐标 → 交给内核；
//   · 内核产出设备像素矩形（脏区、候选窗、弹层）→ 宿主直接用，**不再乘也不再除**；
//   · ScaleFactor 只用来做逻辑↔设备换算，绝不拿去缩放指针坐标。
//
// 这一层在 netstandard2.0 上，所以 API 面天然受限。

using System;

namespace OODD.Ui.Hosts.WinForms
{
    /// <summary>WinForms 宿主的坐标换算。纯函数，无状态。</summary>
    public static class WinFormsHostGeometry
    {
        /// <summary>逻辑单位的基准 DPI。</summary>
        public const float BaseDpi = 96f;

        /// <summary>
        /// DPI → 缩放系数（设备像素 / 逻辑单位）。
        /// DPI 读数不合法（0 或负）时按 1.0 处理，不返回 0——
        /// 返回 0 会让"除一次 scale"变成除零。
        /// </summary>
        /// <param name="dpi">设备 DPI。</param>
        /// <returns>缩放系数。</returns>
        public static float ScaleFromDpi(int dpi)
        {
            if (dpi <= 0) return 1f;
            return dpi / BaseDpi;
        }

        /// <summary>设备像素 x → 逻辑 x。宿主事件边界上除一次，之后不再换算。</summary>
        /// <param name="deviceX">设备像素 x。</param>
        /// <param name="scale">缩放系数。</param>
        /// <returns>逻辑 x。</returns>
        public static float ToLogicalX(float deviceX, float scale)
        {
            if (scale <= 0f) return deviceX;
            return deviceX / scale;
        }

        /// <summary>设备像素 y → 逻辑 y。宿主事件边界上除一次，之后不再换算。</summary>
        /// <param name="deviceY">设备像素 y。</param>
        /// <param name="scale">缩放系数。</param>
        /// <returns>逻辑 y。</returns>
        public static float ToLogicalY(float deviceY, float scale)
        {
            if (scale <= 0f) return deviceY;
            return deviceY / scale;
        }

        /// <summary>逻辑 x → 设备像素 x。</summary>
        /// <param name="logicalX">逻辑 x。</param>
        /// <param name="scale">缩放系数。</param>
        /// <returns>设备像素 x。</returns>
        public static float ToDeviceX(float logicalX, float scale)
        {
            if (scale <= 0f) return logicalX;
            return logicalX * scale;
        }

        /// <summary>逻辑 y → 设备像素 y。</summary>
        /// <param name="logicalY">逻辑 y。</param>
        /// <param name="scale">缩放系数。</param>
        /// <returns>设备像素 y。</returns>
        public static float ToDeviceY(float logicalY, float scale)
        {
            if (scale <= 0f) return logicalY;
            return logicalY * scale;
        }

        /// <summary>逻辑 x → 设备像素 x（四舍五入到整数像素）。</summary>
        /// <param name="logicalX">逻辑 x。</param>
        /// <param name="scale">缩放系数。</param>
        /// <returns>设备像素 x。</returns>
        public static int ToDevicePixelX(float logicalX, float scale)
        {
            return (int)Math.Round(ToDeviceX(logicalX, scale), MidpointRounding.AwayFromZero);
        }

        /// <summary>逻辑 y → 设备像素 y（四舍五入到整数像素）。</summary>
        /// <param name="logicalY">逻辑 y。</param>
        /// <param name="scale">缩放系数。</param>
        /// <returns>设备像素 y。</returns>
        public static int ToDevicePixelY(float logicalY, float scale)
        {
            return (int)Math.Round(ToDeviceY(logicalY, scale), MidpointRounding.AwayFromZero);
        }
    }
}
