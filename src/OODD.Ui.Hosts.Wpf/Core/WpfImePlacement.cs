// IME 代理摆放：把内核给的插入符矩形翻成 WPF 的 DIP 坐标。
//
// 为什么这一条要在纯逻辑层（与 WinForms 腿的 WinFormsImePlacement 同形）：
// 候选窗/组合区摆错位置是**换算口径**错，不是窗口错。
// 插入符矩形由内核产出（设备像素、相对表面），到 WPF 的坐标只剩一次动作：
// 除以 scale（设备→DIP），再加上一个固定间隙。
// 平移放在壳层就变成"每条腿各写一遍、各写各的"，而这种错在无头路径上量不到，
// 真机上只被当成"输入法不好用"，没人回去查适配层。放到这里，无头测试就能钉住。
//
// 两条纪律：
//   1. **这里只除不乘**：DeviceRect 已经是设备像素（内核乘过一次 ScaleFactor），
//      再乘一次就是换算两遍——弹层那条 WpfHostGeometry.DeviceToDip* 守的是同一条线；
//   2. **这里不测字**：不读字体、不算文本宽度、不碰控件树。
//      几何全部来自内核给的那一个矩形，壳层只负责把它摆到 Canvas 上。

using System;
using SkiaSharp;

namespace OODD.Ui.Hosts.Wpf
{
    /// <summary>IME 代理摆放换算。纯函数，无状态。</summary>
    public static class WpfImePlacement
    {
        /// <summary>
        /// 代理顶边相对插入符顶边的间隙（DIP）。
        /// 代理本身有 20 DIP 高，压在插入符那一行上，TSF 就按这一行的窗口矩形摆候选窗。
        /// </summary>
        public const double GapAboveCaret = 2.0;

        /// <summary>
        /// 由插入符矩形求输入法代理在覆盖层 Canvas 里的落点（DIP）。
        /// Canvas 与自绘表面同原点，所以这里不需要屏幕原点平移——
        /// WinForms 那条腿要平移是因为它的候选窗挂在屏幕上、不挂在表面上。
        /// </summary>
        /// <param name="caretDeviceRect">插入符矩形（设备像素，相对表面）。</param>
        /// <param name="scale">设备像素 / DIP。</param>
        /// <param name="dipX">代理左边的 DIP 坐标；没有可锚定的插入符时是 0。</param>
        /// <param name="dipY">代理顶边的 DIP 坐标；没有可锚定的插入符时是 0。</param>
        /// <returns>有可锚定的插入符时返回 true；矩形没有高度时返回 false（没得锚）。</returns>
        public static bool TryGetProxyPosition(
            SKRect caretDeviceRect, float scale, out double dipX, out double dipY)
        {
            dipX = 0.0;
            dipY = 0.0;

            // 空矩形（高度 0）表示"这一格没有插入符"：不能拿它当锚点，
            // 否则代理会钉在表面原点，看起来像输入法坏了。
            if (caretDeviceRect.Height <= 0f) return false;

            double s = scale > 0f ? scale : 1.0;
            dipX = Math.Max(0.0, caretDeviceRect.Left / s);
            dipY = Math.Max(0.0, (caretDeviceRect.Top / s) - GapAboveCaret);
            return true;
        }
    }
}
