// WinUI 3 宿主适配 · IME 候选窗/输入代理的落点（纯函数）。
//
// 为什么这一条要在纯逻辑层：候选窗摆错位置是**换算口径**错，不是窗口错。
// 插入符矩形由内核产出（设备像素、相对表面，见 UiEventHandler.PushCaretToDevice），
// 到屏幕只剩一次平移；到 XAML 覆盖层只剩一次除法。
// 这两步发生在壳层就会变成"每条腿各写一遍、各写各的"——
// 同一个格子在 WinUI 上候选窗压住输入框、在另一条腿上飞到三行之外，
// 而这种错在真机上只被当成"输入法不好用"，没人回去查适配层。
// 放到这里，无头测试就能把它钉住。
//
// 一条纪律：**摆放路径上只加/只除，绝不乘**。
//   · 屏幕锚点：内核矩形已经是设备像素（内核乘过一次 ScaleFactor），这里只做加法；
//   · XAML 覆盖层：坐标口径是 DIP，所以把设备矩形**除一次** scale 换回来；
//   两个口径各只有一次换算，任何"先乘再除""再乘一次 DPI"都是第二次换算，
//   第二次换算的表现是 200% 下候选窗飞到格子的两倍远处。
//
// 零高拒绝：内核在没有插入符时根本不发矩形（UiEventHandler.cs:338 的 height<=0 早退），
// 所以一旦这里收到零高矩形就是"没有可锚定的插入符"，绝不能拿它当 (0,0) 用——
// 候选窗钉在表面左上角看起来就像输入法坏了。
//
// 本文件按 netstandard2.0 的 API 面编写。

using System;
using SkiaSharp;

namespace OODD.Ui.Hosts.WinUi
{
    /// <summary>IME 候选窗与隐藏输入代理的落点换算。纯函数，无状态。</summary>
    public static class WinUiImePlacement
    {
        /// <summary>候选窗（或输入代理）与插入符底边之间的间隙（设备像素）。</summary>
        public const int GapBelowCaret = 1;

        /// <summary>
        /// 由内核给的插入符矩形求候选窗左上角的**屏幕坐标**（设备像素）。
        /// </summary>
        /// <param name="caretDeviceRect">插入符矩形（设备像素，相对表面，内核产出）。</param>
        /// <param name="surfaceOriginX">表面原点的屏幕 x（设备像素）。</param>
        /// <param name="surfaceOriginY">表面原点的屏幕 y（设备像素）。</param>
        /// <param name="screenX">候选窗左上角的屏幕 x。</param>
        /// <param name="screenY">候选窗左上角的屏幕 y。</param>
        /// <returns>有可锚定的插入符时 true；矩形零高/零宽时 false（没得锚）。</returns>
        /// <remarks>
        /// 锚点取插入符的**左下**再加固定间隙：候选窗落在正在打字的那一格之下，
        /// 不盖住格子本身。整条公式里没有任何 scale 因子——矩形已是设备口径。
        /// </remarks>
        public static bool TryGetCandidateAnchor(
            SKRect caretDeviceRect, int surfaceOriginX, int surfaceOriginY,
            out int screenX, out int screenY)
        {
            screenX = 0;
            screenY = 0;

            if (!HasCaret(caretDeviceRect)) return false;

            screenX = surfaceOriginX + Round(caretDeviceRect.Left);
            screenY = surfaceOriginY + Round(caretDeviceRect.Bottom + GapBelowCaret);
            return true;
        }

        /// <summary>
        /// 由内核给的插入符矩形求隐藏输入代理在 **XAML 覆盖层**里的落点（DIP）。
        /// </summary>
        /// <param name="caretDeviceRect">插入符矩形（设备像素，相对表面，内核产出）。</param>
        /// <param name="scale">设备像素 / 逻辑单位（&gt;0）。</param>
        /// <param name="x">代理在覆盖层里的 x（DIP）。</param>
        /// <param name="y">代理在覆盖层里的 y（DIP，落在插入符之下）。</param>
        /// <returns>有可锚定的插入符时 true；零高矩形时 false。</returns>
        /// <remarks>
        /// WinUI 的输入法会话跟着**焦点控件**走，代理那颗 TextBox 摆哪儿决定
        /// 系统候选窗默认落在哪儿，所以这一步必须落在 DIP 口径上：
        /// 设备矩形 ÷ 一次 scale 是这里唯一的一次换算（不是乘，也不是再除一遍）。
        /// </remarks>
        public static bool TryGetProxyPointInDip(SKRect caretDeviceRect, double scale, out double x, out double y)
        {
            x = 0d;
            y = 0d;

            if (!HasCaret(caretDeviceRect)) return false;

            double safe = scale > 0.0001 ? scale : 1.0;

            // float / double → double：只除这一次，不先转回设备再除第二遍。
            x = caretDeviceRect.Left / safe;
            y = (caretDeviceRect.Bottom + GapBelowCaret) / safe;
            return true;
        }

        /// <summary>这根插入符能不能锚：宽和高都得有。</summary>
        /// <param name="caretDeviceRect">插入符矩形（设备像素）。</param>
        /// <returns>是否可锚。</returns>
        public static bool HasCaret(SKRect caretDeviceRect)
        {
            return caretDeviceRect.Width > 0f && caretDeviceRect.Height > 0f;
        }

        /// <summary>取整一律"远离零"：凑偶舍入会让相邻两格在某个 DPI 下抢同一个像素。</summary>
        private static int Round(double value)
        {
            return (int)Math.Round(value, MidpointRounding.AwayFromZero);
        }
    }
}
