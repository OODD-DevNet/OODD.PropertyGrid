// 外部像素缓冲提供者：宿主把自己那块原生像素内存的地址交给内核。
//
// 为什么要在 ISurfaceProvider 之外再开一个口子：
// ISurfaceProvider 让宿主**自己**建表面，交给内核一个 SKSurface。
// 这条路在宿主已经持有位图句柄时最省事（WPF 的 WriteableBitmap、WinForms 的 GDI+ 位图）。
// 但有些宿主手里只有一段裸内存（Eto 的 Bitmap.Lock() 出来的 Scan0、
// 以及任何自己 malloc 过位图的场合），这时让它再造一个 SKSurface 是多余的包装。
//
// 这条口子的存在意义是把"内核建表面"与"宿主建表面"的决定权分开：
// 像素内存在谁手里，内核就用 SKSurface.Create(info, IntPtr, rowBytes) 直接包上去，零拷贝；
// 像素内存不在这条路上，内核就自建一块。

using System;

namespace OODD.Ui.Surface
{
    /// <summary>
    /// 外部像素缓冲提供者。宿主实现它，内核就能对自己的像素内存零拷贝建表面。
    /// </summary>
    public interface IExternalPixelBufferProvider
    {
        /// <summary>
        /// 交出像素内存。返回 false 表示本宿主不提供（例如尺寸还没定），
        /// 内核会退回自建表面那条路。
        /// </summary>
        /// <param name="pixels">像素内存首地址。</param>
        /// <param name="rowBytes">行字节数。宿主给的 stride 可能不是 宽度×4，
        /// 内核必须按这个值寻址，不能假设内存连续。</param>
        /// <returns>拿到可用缓冲时为 true。</returns>
        bool TryGetPixelBuffer(out IntPtr pixels, out int rowBytes);
    }
}
