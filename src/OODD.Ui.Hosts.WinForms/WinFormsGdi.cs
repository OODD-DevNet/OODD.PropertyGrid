// GDI 贴图（框架壳层）：把 Skia 画好的 32bpp 位图搬到宿主 HDC 上。
//
// 这一腿为什么不走 SkiaSharp.Views.WindowsForms：
//   中央清单里没有这个包，本机 NuGet 缓存里只有 4.152.1，而本仓库把 SkiaSharp 钉在 3.119.4——
//   版本对不上就是对不上，为了少写两百行 P/Invoke 去顶掉整个 Skia 版本线不划算。
//
// 于是这条路只剩一件事：自建 SKSurface → SetDIBitsToDevice 贴上去。
//
// 三条纪律：
//   1. **只用 System.Drawing 的 GetHdc/ReleaseHdc**，一次绘图调用都不用。
//      Bitmap/Graphics/Pen/Font/DrawString 在这条腿上出现，画面就只有 Windows 上对得齐；
//      LayerBoundaryTests 直接扫源码拦这件事。
//   2. **biHeight 取负**（top-down DIB）。Skia 的行序是从上往下，
//      GDI 的默认行序是从下往上；写成正的，画面整个上下翻过来——
//      这种错最容易被当成"坐标没换算对"，所以 GdiBlitTests 用左右不对称的图案把它钉住。
//   3. **源矩形就是像素本身**：不缩放、不裁剪、不做 DPI 换算。
//      内核给的画布已经是设备像素（基座乘过一次 ScaleFactor），这里再算就是算两遍。

using System;
using System.Runtime.InteropServices;

namespace OODD.Ui.Hosts.WinForms
{
    /// <summary>gdi32 贴图。像素对像素，1:1。</summary>
    public static class WinFormsGdi
    {
        private const int BI_RGB = 0;
        private const int DIB_RGB_COLORS = 0;

        [DllImport("gdi32.dll", EntryPoint = "SetDIBitsToDevice", SetLastError = true)]
        private static extern int SetDIBitsToDevice(
            IntPtr hdc,
            int destX,
            int destY,
            int width,
            int height,
            int srcX,
            int srcScanCount,
            int startScan,
            int scanLines,
            IntPtr pixels,
            ref BITMAPINFO header,
            int colorUse);

        /// <summary>
        /// 把一块 Bgra8888 / Premul 的像素区贴到目标 DC。
        /// </summary>
        /// <param name="hdc">目标 DC（宿主 Paint 事件给的 HDC）。</param>
        /// <param name="destX">目标 x（设备像素）。</param>
        /// <param name="destY">目标 y（设备像素）。</param>
        /// <param name="width">宽（设备像素）。</param>
        /// <param name="height">高（设备像素）。</param>
        /// <param name="pixels">像素首地址，行距必须是 width×4，行序自上而下。</param>
        /// <returns>GDI 返回的扫描线数；0 表示没贴上去。</returns>
        public static int BlitBgra32(IntPtr hdc, int destX, int destY, int width, int height, IntPtr pixels)
        {
            if (hdc == IntPtr.Zero) return 0;
            if (pixels == IntPtr.Zero) return 0;
            if (width <= 0 || height <= 0) return 0;

            BITMAPINFO info = new BITMAPINFO();
            info.Header.Size = Marshal.SizeOf(typeof(BITMAPINFOHEADER));
            info.Header.Width = width;

            // 负高＝top-down：Skia 的第 0 行就是画面的第 0 行。
            info.Header.Height = -height;
            info.Header.Planes = 1;
            info.Header.BitCount = 32;
            info.Header.Compression = BI_RGB;

            return SetDIBitsToDevice(
                hdc, destX, destY, width, height,
                0, 0, 0, height,
                pixels, ref info, DIB_RGB_COLORS);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFOHEADER
        {
            public int Size;
            public int Width;
            public int Height;
            public short Planes;
            public short BitCount;
            public int Compression;
            public int SizeImage;
            public int XPelsPerMeter;
            public int YPelsPerMeter;
            public int ClsUsed;
            public int ClsImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFO
        {
            public BITMAPINFOHEADER Header;
            public int BlueMask;
            public int GreenMask;
            public int RedMask;
            public int AlphaMask;
        }
    }
}
