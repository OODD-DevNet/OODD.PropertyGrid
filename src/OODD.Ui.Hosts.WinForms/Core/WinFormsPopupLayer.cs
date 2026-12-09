// 重量层弹层宿主（纯逻辑侧）：把内核的 PopupRequest 变成"在屏幕某处开一块矩形"。
//
// 三条口径：
//   1. PopupRequest.DeviceRect **已经是设备像素**（内核乘过一次 ScaleFactor），
//      这里只做一次平移（加表面原点的屏幕坐标），绝不再乘一次 scale——
//      乘两次就打到别的格子去了，这是探针阶段量过的错。
//   2. 尺寸就是 DeviceRect 的尺寸：宿主不能按自己的 AutoSize/Font/DPI 重新量一遍
//      （ToolStripDropDown 就是这么把"能不能开一块不被裁的层"这个命题糊掉的）。
//   3. 这一层**不碰 Activate**：弹层抢焦点会杀死键盘通道。

using System;
using SkiaSharp;
using OODD.Ui.Core;

namespace OODD.Ui.Hosts.WinForms
{
    /// <summary>重量层弹层宿主。把内核的弹层请求交给框架壳提供的窗口。</summary>
    public sealed class WinFormsPopupLayer : IPopupLayerHost
    {
        private readonly IWinFormsPopupWindow _window;
        private readonly IWinFormsSurfaceOrigin _origin;

        /// <summary>构造弹层宿主。</summary>
        /// <param name="window">真正开窗的那一侧。</param>
        /// <param name="origin">表面原点的屏幕坐标来源。</param>
        public WinFormsPopupLayer(IWinFormsPopupWindow window, IWinFormsSurfaceOrigin origin)
        {
            _window = window ?? throw new ArgumentNullException(nameof(window));
            _origin = origin ?? throw new ArgumentNullException(nameof(origin));
        }

        /// <summary>真正开出去的次数。负对照与回归都用它记账。</summary>
        public int ShowCount { get; private set; }

        /// <summary>最近一次开出去的屏幕矩形（设备像素）。</summary>
        public SKRectI LastScreenRect { get; private set; }

        /// <inheritdoc />
        public bool TryShowPopup(PopupRequest request)
        {
            SKRect device = request.DeviceRect;
            if (!UiRects.HasArea(device)) return false;

            _origin.GetSurfaceOrigin(out int originX, out int originY);

            int x = originX + (int)Math.Round(device.Left, MidpointRounding.AwayFromZero);
            int y = originY + (int)Math.Round(device.Top, MidpointRounding.AwayFromZero);
            int width = (int)Math.Round(device.Width, MidpointRounding.AwayFromZero);
            int height = (int)Math.Round(device.Height, MidpointRounding.AwayFromZero);
            if (width <= 0 || height <= 0) return false;

            LastScreenRect = new SKRectI(x, y, x + width, y + height);
            _window.ShowAt(x, y, width, height, request.Items, request.SelectedIndex);
            ShowCount++;
            return true;
        }

        /// <inheritdoc />
        public void HidePopup()
        {
            _window.Hide();
        }
    }
}
