// 测试宿主：把宿主契约的三块拼在一起（画布 / 表面 / 输入），
// 并且让"宿主提供外部内存"与"内核自建表面"两条路都能被测到。
//
// 它同时实现 ISurfaceProvider 与 IExternalPixelBufferProvider，
// 用两个开关决定走哪条：宿主建表面（内核拿到的是成品）
// 还是宿主只给裸内存（内核自己包表面）。
// 三条腿的宿主实现方式不同，这两条都必须测。

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using SkiaSharp;
using OODD.Ui;
using OODD.Ui.Core;

namespace OODD.Ui.Tests
{
    /// <summary>测试宿主。</summary>
    public sealed class UiTestHost : IUiHost, ISurfaceProvider, OODD.Ui.Surface.IExternalPixelBufferProvider, IDisposable
    {
        private readonly SKSurface _surface;
        private byte[] _buffer = Array.Empty<byte>();
        private GCHandle _handle;
        private int _rowBytes;
        private bool _disposed;

        /// <summary>构造测试宿主。</summary>
        /// <param name="pixelWidth">画布宽（设备像素）。</param>
        /// <param name="pixelHeight">画布高（设备像素）。</param>
        public UiTestHost(int pixelWidth = 200, int pixelHeight = 120)
        {
            PixelSize = new SKSizeI(pixelWidth, pixelHeight);
            _surface = SKSurface.Create(new SKImageInfo(pixelWidth, pixelHeight, SKColorType.Bgra8888, SKAlphaType.Premul))
                       ?? throw new InvalidOperationException("SKSurface.Create 失败");
        }

        /// <summary>宿主是否自己建表面并交给内核。</summary>
        public bool OffersSurface { get; set; } = true;

        /// <summary>宿主是否只交出裸像素内存。</summary>
        public bool OffersBuffer { get; set; }

        /// <summary>宿主是否用 Rgba8888 建表面（用来验内核拒收错格式）。</summary>
        public bool ForceRgbaFormat { get; set; }

        /// <summary>宿主记录的每一次 Invalidate。</summary>
        public List<SKRectI> Invalidations { get; } = new List<SKRectI>();

        /// <summary>宿主被请"安排一次重绘"的次数（kick 专用通道，不计入 Invalidate）。</summary>
        public int RepaintRequests { get; private set; }

        /// <summary>宿主表面。测试要读回像素时用它。</summary>
        public SKSurface Surface
        {
            get { return _surface; }
        }

        /// <summary>宿主表面的像素尺寸。</summary>
        public SKSizeI PixelSize { get; set; }

        /// <summary>缩放系数。</summary>
        public float ScaleFactor { get; set; } = 1f;

        /// <summary>本帧画布。</summary>
        public SKCanvas Canvas
        {
            get { return _surface.Canvas; }
        }

        /// <summary>输入法桥。测试宿主不提供。</summary>
        public ITextInputSource? TextInput
        {
            get { return null; }
        }

        /// <summary>弹层宿主。测试宿主不提供。</summary>
        public IPopupLayerHost? PopupHost
        {
            get { return null; }
        }

        /// <summary>记录一次重绘请求。</summary>
        /// <param name="dirtyPixelRect">脏矩形。</param>
        public void Invalidate(SKRectI dirtyPixelRect)
        {
            Invalidations.Add(dirtyPixelRect);
        }

        /// <summary>记录一次"请安排重绘"的 kick。</summary>
        public void RequestRepaint()
        {
            RepaintRequests++;
        }

        /// <summary>设置光标。测试宿主忽略。</summary>
        /// <param name="cursor">光标。</param>
        public void SetCursor(UiCursor cursor)
        {
        }

        /// <summary>
        /// 备好一块外部像素内存。行字节数可以不是 宽度×4。
        /// </summary>
        /// <param name="width">宽（像素）。</param>
        /// <param name="height">高（像素）。</param>
        /// <param name="rowBytes">行字节数。</param>
        public void SetExternalBuffer(int width, int height, int rowBytes)
        {
            ReleaseBuffer();
            _rowBytes = rowBytes;
            _buffer = new byte[rowBytes * height];
            _handle = GCHandle.Alloc(_buffer, GCHandleType.Pinned);
        }

        /// <summary>外部像素内存的首地址。没备过缓冲时是零。</summary>
        public IntPtr BufferPointer
        {
            get { return _handle.IsAllocated ? _handle.AddrOfPinnedObject() : IntPtr.Zero; }
        }

        /// <summary>外部像素内存的行字节数。</summary>
        public int BufferRowBytes
        {
            get { return _rowBytes; }
        }

        /// <summary>外部像素内存本体。测试用来直接读写字节。</summary>
        public byte[] Buffer
        {
            get { return _buffer; }
        }

        /// <summary>宿主建表面：内核拿到的成品表面。</summary>
        /// <param name="info">内核给出的像素描述。</param>
        public SKSurface? TryCreateSurface(SKImageInfo info)
        {
            if (!OffersSurface) return null;
            if (!_handle.IsAllocated) SetExternalBuffer(info.Width, info.Height, info.RowBytes);

            SKImageInfo actual = ForceRgbaFormat
                ? new SKImageInfo(info.Width, info.Height, SKColorType.Rgba8888, SKAlphaType.Premul)
                : info;
            return SKSurface.Create(actual, _handle.AddrOfPinnedObject(), _rowBytes);
        }

        /// <summary>宿主只交出裸内存：内核自己包表面。</summary>
        /// <param name="pixels">像素内存地址。</param>
        /// <param name="rowBytes">行字节数。</param>
        public bool TryGetPixelBuffer(out IntPtr pixels, out int rowBytes)
        {
            if (!OffersBuffer || !_handle.IsAllocated)
            {
                pixels = IntPtr.Zero;
                rowBytes = 0;
                return false;
            }
            pixels = _handle.AddrOfPinnedObject();
            rowBytes = _rowBytes;
            return true;
        }

        private void ReleaseBuffer()
        {
            if (_handle.IsAllocated)
            {
                _handle.Free();
                _handle = default(GCHandle);
            }
            _buffer = Array.Empty<byte>();
        }

        /// <summary>释放测试宿主。</summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            ReleaseBuffer();
            _surface.Dispose();
        }
    }
}
