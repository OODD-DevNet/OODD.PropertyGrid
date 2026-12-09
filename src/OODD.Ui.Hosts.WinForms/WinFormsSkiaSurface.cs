// 自建 Skia 表面（框架壳层）：一块非托管像素缓冲 + 架在它上面的 SKSurface。
//
// 尺寸必须自己记账：SkiaSharp 3.119.4 的 SKSurface 不暴露 Width/Height（实测 CS1061），
// 所以这里把建表面时用的那一对数存下来，贴图与断言都读这两个字段，不猜。
//
// 缓冲为什么用非托管内存而不是 SKData：
//   SKData 的像素区受 GC 移动影响，而这块要长期持有、每帧写满；
//   AllocHGlobal 一次分配、Resize 时整块换掉、Dispose 必释放，生命周期看得见。

using System;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace OODD.Ui.Hosts.WinForms
{
    /// <summary>
    /// 一块设备像素的 Skia 表面，像素在非托管内存里，可直接交给 GDI 贴图。
    /// </summary>
    public sealed class WinFormsSkiaSurface : IDisposable
    {
        private IntPtr _pixels = IntPtr.Zero;
        private SKSurface? _surface;
        private int _rowBytes;
        private bool _disposed;

        /// <summary>构造一块空表面（尺寸由 <see cref="Ensure"/> 决定）。</summary>
        public WinFormsSkiaSurface()
        {
        }

        /// <summary>当前宽（设备像素）。</summary>
        public int Width { get; private set; }

        /// <summary>当前高（设备像素）。</summary>
        public int Height { get; private set; }

        /// <summary>像素首地址；还没有尺寸时是 <see cref="IntPtr.Zero"/>。</summary>
        public IntPtr Pixels
        {
            get { return _pixels; }
        }

        /// <summary>行距（字节）＝宽×4。</summary>
        public int RowBytes
        {
            get { return _rowBytes; }
        }

        /// <summary>本帧画布；还没有尺寸时是 null。</summary>
        public SKCanvas? Canvas
        {
            get { return _surface != null ? _surface.Canvas : null; }
        }

        /// <summary>
        /// 把表面调到指定尺寸。尺寸没变时什么都不做。
        /// </summary>
        /// <param name="width">设备像素宽。</param>
        /// <param name="height">设备像素高。</param>
        /// <returns>尺寸确实变了返回 true；不变或尺寸非法返回 false。</returns>
        public bool Ensure(int width, int height)
        {
            if (_disposed) return false;
            if (width <= 0 || height <= 0) return false;
            if (width == Width && height == Height && _surface != null) return false;

            DisposeSurface();

            _rowBytes = width * 4;

            // 字节数按 long 算（宽×4×高 在 4K 表面上已经接近溢出边界），
            // 而 long 不能隐式转回 AllocHGlobal 的 int 重载（实测 CS1503）——显式走 IntPtr 那一份。
            _pixels = Marshal.AllocHGlobal(new IntPtr((long)_rowBytes * height));
            Width = width;
            Height = height;

            SKImageInfo info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
            _surface = SKSurface.Create(info, _pixels, _rowBytes);
            if (_surface == null)
            {
                // 建不出来就把缓冲收回空状态，别让下半截表面被人当有效的使用。
                Marshal.FreeHGlobal(_pixels);
                _pixels = IntPtr.Zero;
                Width = 0;
                Height = 0;
                _rowBytes = 0;
                return true;
            }

            return true;
        }

        /// <summary>把画布上的内容刷进像素缓冲。贴图前必须调。</summary>
        public void Flush()
        {
            SKSurface? surface = _surface;
            if (surface != null) surface.Flush();
        }

        /// <summary>
        /// 整面贴到目标 DC。
        /// </summary>
        /// <param name="hdc">目标 DC。</param>
        /// <param name="destX">目标 x（设备像素）。</param>
        /// <param name="destY">目标 y（设备像素）。</param>
        /// <returns>贴上去的扫描线数；没有表面时是 0。</returns>
        public int BlitTo(IntPtr hdc, int destX, int destY)
        {
            if (_surface == null || _pixels == IntPtr.Zero) return 0;
            Flush();
            return WinFormsGdi.BlitBgra32(hdc, destX, destY, Width, Height, _pixels);
        }

        /// <inheritdoc />
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            DisposeSurface();
        }

        private void DisposeSurface()
        {
            SKSurface? surface = _surface;
            _surface = null;
            if (surface != null) surface.Dispose();

            if (_pixels != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(_pixels);
                _pixels = IntPtr.Zero;
            }

            Width = 0;
            Height = 0;
            _rowBytes = 0;
        }
    }
}
