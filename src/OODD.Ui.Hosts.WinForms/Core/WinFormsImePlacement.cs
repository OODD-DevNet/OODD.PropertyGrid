// IME 候选窗锚点：把内核给的插入符矩形翻成屏幕坐标。
//
// 为什么这一条要在纯逻辑层：候选窗摆错位置是**换算口径**错，不是窗口错。
// 插入符矩形由内核产出（设备像素、相对表面），到屏幕只剩一次平移；
// 平移发生在壳层就变成"每条腿各写一遍、各写各的"——
// 同一个格子在 WinForms 上候选窗压住输入框、在另一条腿上飞到三行之外，
// 而这种错在真机上只被当成"输入法不好用"，没人回去查适配层。
// 放到这里，无头测试就能把它钉住。
//
// 一条纪律：**这里只加不乘**。DeviceRect 已经是设备像素（内核乘过一次 ScaleFactor），
// 再乘一次就是换算两遍——弹层那条 WinFormsPopupLayer 守的是同一条线。

using System;
using SkiaSharp;

namespace OODD.Ui.Hosts.WinForms
{
    /// <summary>IME 候选窗锚点换算。纯函数，无状态。</summary>
    public static class WinFormsImePlacement
    {
        /// <summary>候选窗与插入符底边之间的间隙（设备像素）。</summary>
        public const int GapBelowCaret = 1;

        /// <summary>
        /// 由插入符矩形求候选窗左上角的屏幕坐标（设备像素）。
        ///
        /// IMM32 的 CANDIDATEFORM 在 dwIndex=0 时按左上角摆放，所以锚点取
        /// 插入符的**左下**：候选窗压在编辑行的下一行，不盖住正在打字的格子。
        /// </summary>
        /// <param name="caretDeviceRect">插入符矩形（设备像素，相对表面）。</param>
        /// <param name="surfaceOriginX">表面原点的屏幕 x（设备像素）。</param>
        /// <param name="surfaceOriginY">表面原点的屏幕 y（设备像素）。</param>
        /// <param name="screenX">候选窗左上角的屏幕 x。</param>
        /// <param name="screenY">候选窗左上角的屏幕 y。</param>
        /// <returns>有可锚定的插入符时返回 true；矩形没有高度时返回 false（没得锚）。</returns>
        public static bool TryGetCandidateAnchor(
            SKRect caretDeviceRect, int surfaceOriginX, int surfaceOriginY,
            out int screenX, out int screenY)
        {
            screenX = 0;
            screenY = 0;

            // 空矩形（高度 0）表示"这一格没有插入符"：不能拿它当锚点，
            // 否则候选窗会钉在屏幕原点，看起来像输入法坏了。
            if (caretDeviceRect.Height <= 0f) return false;

            screenX = surfaceOriginX + (int)Math.Round(caretDeviceRect.Left, MidpointRounding.AwayFromZero);
            screenY = surfaceOriginY + (int)Math.Round(caretDeviceRect.Bottom + GapBelowCaret, MidpointRounding.AwayFromZero);
            return true;
        }
    }
}
