// Eto 宿主适配 · 设备像素表面（**框架壳层**）。
//
// Eto 的绘制回调给的是 GDI+ 的 `Graphics`，不是 Skia 的画布。
// 所以本适配层自建一块**设备像素**的 Skia 表面画上去，再把像素交给 Eto 位图贴回宿主。
//
// ⚠ 为什么不能"零拷贝"（2026-11 实锤，此前注释里的零拷贝方案是错的）：
//   旧方案把 Eto 位图长期 Lock() 着、让 SKSurface 直接写进它的缓冲——
//   但 GDI+ 的 DrawImage **不允许**贴一张处于 LockBits 状态的位图，
//   首帧即抛 `InvalidOperationException: Bitmap region is already locked`
//   （Eto.WinForms.Drawing.BitmapHandler.DrawImage → System.Drawing.Graphics.CheckErrorStatus）。
//   "Eto.Format32bppRgba == Bgra8888+Premul 逐字节同构"的结论仍然成立（反编译实证），
//   错的只是"锁着贴"这一步。真机崩溃由 tools/_scratch/etoprobe 无头探针复现并回归。
//
// 现行口径（三步）：
//   1. Skia 画进**自己的**缓冲（SKBitmap + SKCanvas，设备像素）；
//   2. Blit 时把像素逐行复制进 Eto 位图（Lock 内），然后 Unlock；
//   3. 位图已解锁，再走 (source, destination) 重载贴到宿主 Graphics（见 EtoSurfaceBlitter）。
//
// 贴回宿主那一步的重载选择是硬约束（FINDINGS 第 3 条）：
// 只能走 (source, destination) 那条——DrawImage(image, x, y) 按图像自身分辨率换算物理尺寸，
// PerMonitorV2 下会只画出半幅。tests/OODD.Ui.Hosts.Eto.Tests/BlitOverloadTests.cs 用 IL 守着这一条。

using System;
using System.Runtime.InteropServices;
using Eto.Drawing;
using SkiaSharp;

namespace OODD.Ui.Hosts.Eto
{
    /// <summary>
    /// Skia 渲染缓冲 + Eto 位图拷贝贴回。尺寸变了才重分配。
    /// </summary>
    public sealed class EtoBitmapSurface : IDisposable
    {
        private SKBitmap? _skia;
        private SKCanvas? _canvas;
        private Bitmap? _bitmap;
        private byte[]? _copy;
        private int _deviceWidth;
        private int _deviceHeight;
        private bool _disposed;

        /// <summary>位图的设备像素宽。0 表示还没有可用的表面。</summary>
        public int DeviceWidth
        {
            get { return _deviceWidth; }
        }

        /// <summary>位图的设备像素高。0 表示还没有可用的表面。</summary>
        public int DeviceHeight
        {
            get { return _deviceHeight; }
        }

        /// <summary>表面是否已经就绪。</summary>
        public bool IsReady
        {
            get { return _canvas != null && _bitmap != null; }
        }

        /// <summary>当前设备像素下的画布。没就绪时抛。</summary>
        public SKCanvas Canvas
        {
            get
            {
                SKCanvas? canvas = _canvas;
                if (canvas == null) throw new InvalidOperationException("表面尚未建立，先调 EnsureSize");
                return canvas;
            }
        }

        /// <summary>
        /// 让表面长到指定的设备像素尺寸。
        /// </summary>
        /// <param name="deviceWidth">设备像素宽。</param>
        /// <param name="deviceHeight">设备像素高。</param>
        /// <returns>尺寸是否变了（变了则内容是脏的，宿主应当整幅刷新）。</returns>
        public bool EnsureSize(int deviceWidth, int deviceHeight)
        {
            if (deviceWidth < 1) deviceWidth = 1;
            if (deviceHeight < 1) deviceHeight = 1;
            if (_canvas != null && _deviceWidth == deviceWidth && _deviceHeight == deviceHeight) return false;

            Release();
            _deviceWidth = deviceWidth;
            _deviceHeight = deviceHeight;

            var info = new SKImageInfo(deviceWidth, deviceHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
            _skia = new SKBitmap(info);
            _canvas = new SKCanvas(_skia);
            _bitmap = new Bitmap(deviceWidth, deviceHeight, PixelFormat.Format32bppRgba);
            _copy = new byte[deviceWidth * deviceHeight * 4];
            return true;
        }

        /// <summary>把整幅像素贴到宿主的 Graphics 上，像素对像素，不做第二次缩放。</summary>
        /// <param name="graphics">宿主的绘制上下文。</param>
        public void Blit(Graphics graphics)
        {
            SKBitmap? skia = _skia;
            Bitmap? bitmap = _bitmap;
            byte[]? copy = _copy;
            if (skia == null || bitmap == null || copy == null || graphics == null) return;

            CopyIntoEtoBitmap(skia, bitmap, copy);

            // 位图此刻已解锁，GDI+ 才肯画它。
            RectangleF rect = new RectangleF(0f, 0f, _deviceWidth, _deviceHeight);
            EtoSurfaceBlitter.Blit(graphics, bitmap, rect, rect);
        }

        /// <summary>
        /// 把 Skia 缓冲整幅复制进 Eto 位图。两侧都是 Bgra8888 + 预乘 alpha，逐字节同构，无颜色转换。
        /// 复制期间锁住位图，返回前解锁——GDI+ 拒绝画 LockBits 中的位图（真机首帧崩溃的根因）。
        /// </summary>
        private void CopyIntoEtoBitmap(SKBitmap skia, Bitmap bitmap, byte[] copy)
        {
            IntPtr source = skia.GetPixels();
            if (source == IntPtr.Zero) return;

            int sourceStride = skia.RowBytes;
            int rowBytes = _deviceWidth * 4;

            BitmapData data = bitmap.Lock();
            try
            {
                Marshal.Copy(source, copy, 0, rowBytes * _deviceHeight);
                IntPtr target = data.Data;
                for (int y = 0; y < _deviceHeight; y++)
                {
                    Marshal.Copy(copy, y * rowBytes, target, rowBytes);
                    target += data.ScanWidth;
                }
            }
            finally
            {
                // Eto 的解锁就是释放 BitmapData（它没有 Unlock 方法）。
                data.Dispose();
            }
        }

        /// <summary>释放 Skia 缓冲与 Eto 位图。</summary>
        private void Release()
        {
            if (_canvas != null) { _canvas.Dispose(); _canvas = null; }
            if (_skia != null) { _skia.Dispose(); _skia = null; }
            if (_bitmap != null) { _bitmap.Dispose(); _bitmap = null; }
            _copy = null;
        }

        /// <summary>释放表面与其持有的缓冲。</summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Release();
            _deviceWidth = 0;
            _deviceHeight = 0;
        }
    }
}
