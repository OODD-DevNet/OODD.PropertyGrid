// Eto 宿主适配 · DPI 来源（**框架壳层**）。
//
// 这一层是**整条腿上唯一**允许碰 Eto 屏幕 API 的地方，而且只碰一个属性：
// `Screen.RealScale`。
//
// 为什么只能是它（反编译 Eto.WinForms 2.10.0 实证，见 tools/probes/OODD.Probe.Eto/FINDINGS.md 第 2 条）：
//   * `Screen.Scale`      —— WinForms 后端**恒返回 4/3**，是写死的常量，不是本机缩放；
//   * `Screen.DPI`        —— 由那个假 Scale × 72 得到（192），同样是假的；
//   * `Window.LogicalPixelSize` —— 恒返回 1；
//   * `Screen.RealScale`  —— 来自 Win32 `GetDpiForMonitor(EFFECTIVE_DPI)/96`，**是本机真值**。
//
// 换句话说：Eto 在 WinForms 后端上**没有**"已经替我把 DPI 算好了"这回事，
// 缩放一律由本适配层自己做，而且只做一次。
//
// 读它的时机也有讲究：RealScale 内部要 `SetThreadDpiAwarenessContext`，
// 不是能随便在绘制热路径里调的。所以只在窗口位置/状态变化时读，
// 绘制路径用缓存下来的值。

using System;
using Eto.Forms;

namespace OODD.Ui.Hosts.Eto
{
    /// <summary>
    /// Eto 这条腿的 DPI 来源。
    /// </summary>
    public static class EtoHostDpi
    {
        /// <summary>
        /// 读窗口所在显示器的**真实**缩放。
        /// </summary>
        /// <param name="window">窗口；为 null 时取主显示器。</param>
        /// <returns>缩放系数（设备像素 / 逻辑单位）。平台尚未初始化时按 1.0 走。</returns>
        /// <remarks>
        /// <para>
        /// 返回值直接喂给 <see cref="EtoHostGeometry"/> 的换算函数——那是**唯一**的换算入口，
        /// 它的参数名刻意叫 <c>realScale</c>，提醒调用方"这不是随便一个缩放系数"。
        /// </para>
        /// <para>
        /// 这里**没有**读 <c>Screen.Scale</c>，也**没有**读 <c>Screen.DPI</c>：
        /// 那两个在这个后端上是常量假值，用了就是 200% 下画错一半。
        /// </para>
        /// </remarks>
        public static double ReadRealScale(Window? window)
        {
            try
            {
                Screen screen = window == null ? Screen.PrimaryScreen : window.Screen;
                float real = screen.RealScale;
                if (real > 0.01f) return real;
            }
            catch (Exception)
            {
                // 平台尚未初始化（构造早期）时取不到值，按 100% 渲染。
                // 这里不吞异常之外的东西：Platform.Instance 为 null 时 Eto 自己也抛，
                // 那种情况下退回 1.0 比让整个控件构造失败更合适。
            }

            return 1.0d;
        }
    }
}
