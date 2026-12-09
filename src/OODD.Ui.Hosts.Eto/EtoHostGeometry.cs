// Eto 宿主适配 · 坐标与 DPI 换算（**纯逻辑层**）。
//
// 本文件里**不得出现任何 Eto / WinForms 类型**：它只做算术。
// 于是这一层 100% 可以在"没有 Eto 运行时、没有窗口、没有消息循环"的进程里被测到
// ——见 tests/OODD.Ui.Hosts.Eto.Tests。
//
// 坐标口径（全工程只在这一层出现一次乘除）：
//   * 内核一律用逻辑单位（96dpi 基准）绘制；
//   * Eto 交给宿主的绘制上下文是**设备像素**的（PerMonitorV2 清单下 swf 客户区就是设备像素），
//     宿主并没有把缩放预乘进 CTM，所以基座会替它乘一次 scale（CanvasPreScaled => false）；
//   * 宿主给的指针坐标是设备像素 → 这里 ÷scale 一次成逻辑坐标，再交给内核；
//   * 设备像素矩形（脏区、IME 候选窗、弹层位置）由内核产出，宿主摆放时**只在摆放那一处**÷scale。
//
// 缩放源只有一个：**Screen.RealScale**。
// Eto 的 Screen.Scale（WinForms 后端恒 4/3）、Screen.DPI（由那个假 Scale × 72 得到）、
// Window.LogicalPixelSize（恒 1）在 WinForms 后端上都不是真实缩放（反编译 Eto.WinForms 2.10.0 实证，
// 见 tools/probes/OODD.Probe.Eto/FINDINGS.md 第 2 条），本适配层一律不用它们。

using System;

namespace OODD.Ui.Hosts.Eto
{
    /// <summary>
    /// Eto 宿主腿的坐标换算。纯函数集合，没有框架类型。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 这套换算是"设备像素 ↔ 逻辑单位"的唯一出处：宿主与内核之间只允许它存在一次，
    /// 换两次就会命中偏下的格子（探针阶段量过的典型症状）。
    /// </para>
    /// <para>
    /// 参数名一律带 <c>realScale</c>：它是 <c>Eto.Forms.Screen.RealScale</c> 的值，
    /// 是这条腿上**唯一**可信的缩放源。参数名不带 scale 是刻意的——
    /// 它提醒调用方"这不是随便一个缩放系数"。
    /// </para>
    /// </remarks>
    public static class EtoHostGeometry
    {
        /// <summary>
        /// 把缩放系数规范化成可用的值。
        /// </summary>
        /// <param name="realScale">
        /// <c>Eto.Forms.Screen.RealScale</c> 的值。平台尚未初始化时可能取不到，
        /// 那种情况下按 1.0（100%）走。
        /// </param>
        /// <returns>可用的缩放系数（恒 &gt; 0）。</returns>
        public static double NormalizeScale(double realScale)
        {
            // RealScale 在平台尚未初始化（窗口构造早期）时可能取不到值。
            // 那时按 100% 渲染，并在窗口标题/报告里写明"当前按 100% 渲染"。
            if (realScale <= 0.01d) return 1.0d;
            return realScale;
        }

        /// <summary>设备像素 x → 逻辑坐标 x。</summary>
        /// <param name="deviceX">设备像素 x。</param>
        /// <param name="realScale">真实缩放（Screen.RealScale）。</param>
        /// <returns>逻辑坐标 x（96dpi 基准）。</returns>
        public static float ToLogicalX(float deviceX, double realScale)
        {
            return (float)(deviceX / NormalizeScale(realScale));
        }

        /// <summary>设备像素 y → 逻辑坐标 y。</summary>
        /// <param name="deviceY">设备像素 y。</param>
        /// <param name="realScale">真实缩放（Screen.RealScale）。</param>
        /// <returns>逻辑坐标 y（96dpi 基准）。</returns>
        public static float ToLogicalY(float deviceY, double realScale)
        {
            return (float)(deviceY / NormalizeScale(realScale));
        }

        /// <summary>逻辑坐标 x → 设备像素 x。</summary>
        /// <param name="logicalX">逻辑坐标 x。</param>
        /// <param name="realScale">真实缩放（Screen.RealScale）。</param>
        /// <returns>设备像素 x。</returns>
        public static float ToDeviceX(float logicalX, double realScale)
        {
            return (float)(logicalX * NormalizeScale(realScale));
        }

        /// <summary>逻辑坐标 y → 设备像素 y。</summary>
        /// <param name="logicalY">逻辑坐标 y。</param>
        /// <param name="realScale">真实缩放（Screen.RealScale）。</param>
        /// <returns>设备像素 y。</returns>
        public static float ToDeviceY(float logicalY, double realScale)
        {
            return (float)(logicalY * NormalizeScale(realScale));
        }

        /// <summary>逻辑坐标 → 设备像素（取整）。</summary>
        /// <param name="logical">逻辑坐标。</param>
        /// <param name="realScale">真实缩放（Screen.RealScale）。</param>
        /// <returns>设备像素。</returns>
        public static int ToDevicePixels(float logical, double realScale)
        {
            double scaled = logical * NormalizeScale(realScale);
            return (int)Math.Round(scaled, MidpointRounding.AwayFromZero);
        }

        /// <summary>逻辑单位下的 dpi。内核的 <c>PointerPoint.Dpi</c> 只用于"换算只做一次"的自证。</summary>
        /// <param name="realScale">真实缩放（Screen.RealScale）。</param>
        /// <returns>dpi（96 基准）。</returns>
        public static double ToDpi(double realScale)
        {
            return 96.0d * NormalizeScale(realScale);
        }
    }
}
