// 表面会话：内核 L1。
//
// 七条宿主腿的像素内存来源天差地别（GDI+ 位图、WriteableBitmap、SKBitmap、Eto 的 Scan0、
// Avalonia 的 GPU 纹理），但内核只需要三件事：.attach 一块表面、.BeginFrame 拿画布、.EndFrame 收帧。
// 这份文件把这三件事收敛成一个生命周期对象，让上层代码不必再关心像素从哪来。
//
// 像素格式固定 BGRA8888 + Premul：七条腿里凡是有原生位图的，内存序都是这个
// （小端机上 BGRA 与 ARGB 的位序同构），统一成它就不必每条腿各写一遍通道交换。
// 字节序不是凭记忆定的，是靠 tests/OODD.Ui.Tests/Surface 里"写四个字节、读回一个颜色"的断言量的；
// 那条断言挂在 Session 建出来的表面上，跑的是真实像素通路。
//
// 行字节数（stride）一律从表面自己的像素视图里读回来，不许假设等于 宽度×4：
// GDI+ 与某些框架会给行尾留填充字节，按 宽度×4 寻址会整幅斜一行。

using System;
using System.Runtime.InteropServices;
using SkiaSharp;
using OODD.Ui.Core;

namespace OODD.Ui.Surface
{
    /// <summary>
    /// 表面会话：拥有表面生命周期，并在"宿主外部内存"与"内核自建"两条路之间做选择。
    /// </summary>
    public sealed class UiSurfaceSession : IDisposable
    {
        private readonly IUiHost _host;
        private SKSurface? _surface;
        private GCHandle _pinned;
        private bool _frameOpen;
        private bool _disposed;

        /// <summary>构造表面会话。</summary>
        /// <param name="host">宿主契约。宿主若实现 <see cref="ISurfaceProvider"/> 或
        /// <see cref="IExternalPixelBufferProvider"/>，表面会建在宿主的内存上。</param>
        public UiSurfaceSession(IUiHost host)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
        }

        /// <summary>
        /// 内核统一使用的像素格式描述。BGRA8888 + 预乘。
        /// </summary>
        /// <param name="pixelWidth">设备像素宽。</param>
        /// <param name="pixelHeight">设备像素高。</param>
        public static SKImageInfo Describe(int pixelWidth, int pixelHeight)
        {
            return new SKImageInfo(pixelWidth, pixelHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
        }

        /// <summary>当前表面是否已附着。</summary>
        public bool IsAttached
        {
            get { return _surface != null; }
        }

        /// <summary>当前表面。为 null 表示还没 <see cref="Attach(SKSizeI)"/>。</summary>
        public SKSurface? Surface
        {
            get { return _surface; }
        }

        /// <summary>当前表面的像素描述。</summary>
        public SKImageInfo Info { get; private set; }

        /// <summary>当前表面的设备像素尺寸。</summary>
        public SKSizeI PixelSize
        {
            get { return Info.Size; }
        }

        /// <summary>
        /// 当前表面的真实行字节数。从像素视图读回，宿主给的 stride 常常不是 宽度×4。
        /// </summary>
        public int RowBytes { get; private set; }

        /// <summary>当前表面是否建在宿主自己的内存上（零拷贝）。</summary>
        public bool UsesExternalMemory { get; private set; }

        /// <summary>是否处在帧内（BeginFrame 之后、EndFrame 之前）。</summary>
        public bool IsFrameOpen
        {
            get { return _frameOpen; }
        }

        /// <summary>以默认行字节数（宽度×4）附着表面。</summary>
        /// <param name="pixelSize">设备像素尺寸。</param>
        /// <returns>表面是否已就绪。</returns>
        public bool Attach(SKSizeI pixelSize)
        {
            return Attach(pixelSize, 0);
        }

        /// <summary>
        /// 附着表面。优先走宿主的外部内存（零拷贝），没有就走内核自建。
        /// </summary>
        /// <param name="pixelSize">设备像素尺寸。</param>
        /// <param name="rowBytes">
        /// 自建表面时使用的行字节数；0 表示用 宽度×4。
        /// 宿主提供内存时这个值被忽略——stride 是宿主那块内存的属性，不是内核能定的。
        /// </param>
        /// <returns>表面是否已就绪。</returns>
        public bool Attach(SKSizeI pixelSize, int rowBytes)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(UiSurfaceSession));
            if (pixelSize.Width <= 0 || pixelSize.Height <= 0)
            {
                Detach();
                return false;
            }

            Detach();

            SKImageInfo info = Describe(pixelSize.Width, pixelSize.Height);
            Info = info;

            // 第一条路：宿主自己建表面（它手上已有位图句柄）。
            ISurfaceProvider? provider = _host as ISurfaceProvider;
            if (provider != null)
            {
                SKSurface? provided = provider.TryCreateSurface(info);
                if (provided != null)
                {
                    Adopt(provided, info.RowBytes, true);
                    return true;
                }
            }

            // 第二条路：宿主只给裸内存，内核自己包一层表面（零拷贝）。
            IExternalPixelBufferProvider? buffers = _host as IExternalPixelBufferProvider;
            if (buffers != null)
            {
                IntPtr pixels;
                int stride;
                if (buffers.TryGetPixelBuffer(out pixels, out stride) && pixels != IntPtr.Zero && stride > 0)
                {
                    SKSurface? wrapped = SKSurface.Create(info, pixels, stride);
                    if (wrapped != null)
                    {
                        Adopt(wrapped, stride, true);
                        return true;
                    }
                }
            }

            // 第三条路：内核自建一块缓冲，自己定 stride。
            int wanted = rowBytes > 0 ? rowBytes : info.RowBytes;
            long bytes = (long)wanted * pixelSize.Height;
            if (bytes <= 0 || bytes > int.MaxValue)
            {
                Info = SKImageInfo.Empty;
                return false;
            }

            // 用固定句柄托管的托管数组而不是 Marshal.AllocHGlobal：
            // 托管数组天然是清零的，"零墨"负对照才有个确定的底色。
            byte[] buffer = new byte[(int)bytes];
            GCHandle handle = GCHandle.Alloc(buffer, GCHandleType.Pinned);
            SKSurface? owned = null;
            try
            {
                owned = SKSurface.Create(info, handle.AddrOfPinnedObject(), wanted);
            }
            catch
            {
                handle.Free();
                throw;
            }
            if (owned == null)
            {
                handle.Free();
                Info = SKImageInfo.Empty;
                return false;
            }

            _pinned = handle;
            Adopt(owned, wanted, false);
            return true;
        }

        private void Adopt(SKSurface surface, int fallbackRowBytes, bool externalMemory)
        {
            _surface = surface;

            SKPixmap? pixels = surface.PeekPixels();
            if (pixels == null)
            {
                RowBytes = fallbackRowBytes;
                UsesExternalMemory = externalMemory;
                return;
            }

            // 像素格式必须与内核约定的一致：颜色类型不符等于红蓝互换，
            // 这种错在屏幕上表现为"整个界面偏红"，不当场炸掉根本查不出来。
            if (pixels.ColorType != SKColorType.Bgra8888 || pixels.AlphaType != SKAlphaType.Premul)
            {
                throw new InvalidOperationException(
                    "表面像素格式与内核约定不符：期望 Bgra8888+Premul，实际 "
                    + pixels.ColorType + "+" + pixels.AlphaType);
            }

            // stride 从像素视图读回，不采信任何一方的假设。
            RowBytes = pixels.RowBytes;
            UsesExternalMemory = externalMemory;
        }

        /// <summary>
        /// 分离当前表面，释放内核持有的资源。宿主提供的表面由内核负责释放：
        /// 宿主把它交出来就是要内核接管它的生命周期。
        /// </summary>
        public void Detach()
        {
            SKSurface? surface = _surface;
            _surface = null;
            _frameOpen = false;
            if (surface != null) surface.Dispose();

            if (_pinned.IsAllocated)
            {
                _pinned.Free();
                _pinned = default(GCHandle);
            }
            RowBytes = 0;
            UsesExternalMemory = false;
            Info = SKImageInfo.Empty;
        }

        /// <summary>
        /// 开始一帧，取出画布。调用者负责在返回的画布上绘制，之后必须调 <see cref="EndFrame"/>。
        /// </summary>
        public SKCanvas BeginFrame()
        {
            SKSurface? surface = _surface;
            if (surface == null) throw new InvalidOperationException("表面尚未附着：先 Attach 再 BeginFrame");
            if (_frameOpen) throw new InvalidOperationException("上一帧还没有 EndFrame");

            _frameOpen = true;
            SKCanvas canvas = surface.Canvas;
            canvas.Save();
            return canvas;
        }

        /// <summary>
        /// 结束一帧。重复调用是无害的——宿主在异常路径上多调一次不应把状态搞坏。
        /// </summary>
        public void EndFrame()
        {
            if (!_frameOpen) return;
            _frameOpen = false;
            SKSurface? surface = _surface;
            if (surface == null) return;
            surface.Canvas.Restore();
            surface.Flush();
        }

        /// <summary>
        /// 取当前表面的像素视图（不复制）。读回像素做断言或宿主贴图时用它。
        /// </summary>
        public SKPixmap? PeekPixels()
        {
            SKSurface? surface = _surface;
            if (surface == null) return null;
            return surface.PeekPixels();
        }

        /// <summary>释放表面会话。</summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Detach();
        }
    }
}
