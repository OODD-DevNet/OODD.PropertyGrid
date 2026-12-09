// L1 表面验收。
//
// 每条断言都配一条反证：
//   · 有墨的那条，配同一块表面上"零墨"的负对照；
//   · 字节序的那条，配"内核拒收错格式"的负对照；
//   · 外部内存的那条，配"内核自建表面"的对照。
// 期望的颜色不是写死的记忆值，而是当场写进去再当场读回来比对。

using System;
using SkiaSharp;
using Xunit;
using OODD.Ui.Surface;

namespace OODD.Ui.Tests
{
    public class UiSurfaceSessionTests
    {
        private const int Width = 40;
        private const int Height = 24;
        private const int PaddedRowBytes = Width * 4 + 20;   // 故意带行尾填充

        [Fact]
        public void ByteOrder_IsMeasured_NotAssumed()
        {
            using UiTestHost host = new UiTestHost(Width, Height);
            host.OffersSurface = true;
            host.SetExternalBuffer(Width, Height, PaddedRowBytes);

            // 直接往外部缓冲写 B,G,R,A 四个字节：Bgra8888 小端下第 0 字节就是蓝通道。
            IntPtr p = host.BufferPointer;
            System.Runtime.InteropServices.Marshal.WriteByte(p, 0, 0xB0);
            System.Runtime.InteropServices.Marshal.WriteByte(p, 1, 0x20);
            System.Runtime.InteropServices.Marshal.WriteByte(p, 2, 0x40);
            System.Runtime.InteropServices.Marshal.WriteByte(p, 3, 0xFF);

            using UiSurfaceSession session = new UiSurfaceSession(host);
            Assert.True(session.Attach(new SKSizeI(Width, Height)));

            SKPixmap? pixmap = session.PeekPixels();
            Assert.NotNull(pixmap);

            SKColor read = pixmap!.GetPixelColor(0, 0);
            Assert.Equal(0x40, read.Red);
            Assert.Equal(0x20, read.Green);
            Assert.Equal(0xB0, read.Blue);
            Assert.Equal(0xFF, read.Alpha);
        }

        [Fact]
        public void NonDefaultRowBytes_KeepsRowsApart()
        {
            using UiTestHost host = new UiTestHost(Width, Height);
            host.OffersSurface = true;
            host.SetExternalBuffer(Width, Height, PaddedRowBytes);

            using UiSurfaceSession session = new UiSurfaceSession(host);
            Assert.True(session.Attach(new SKSizeI(Width, Height)));

            // stride 是从表面读回来的，不是内核假设的宽度×4。
            Assert.Equal(PaddedRowBytes, session.RowBytes);
            Assert.NotEqual(Width * 4, session.RowBytes);

            SKCanvas canvas = session.BeginFrame();
            canvas.Clear(SKColors.White);
            using SKPaint paint = new SKPaint { Color = SKColors.Black, IsAntialias = false };
            // 矩形用构造器写（left, top, right, bottom）：实测 SKRect.Create 是 (x, y, 宽, 高)，
            // 拿它当"左上右下"写会把 4 行的矩形画成 9 行——行带就整错了。
            canvas.DrawRect(new SKRect(0f, 5f, 8f, 9f), paint);
            session.EndFrame();

            SKPixmap? pixmap = session.PeekPixels();
            Assert.NotNull(pixmap);

            // 正对照：第 5 行画上了。
            Assert.Equal(SKColors.Black, pixmap!.GetPixelColor(2, 6));

            // 负对照：上下相邻行没被踩。
            Assert.Equal(SKColors.White, pixmap.GetPixelColor(2, 4));
            Assert.Equal(SKColors.White, pixmap.GetPixelColor(2, 9));

            // 行尾填充一个字节都没被改。
            for (int y = 0; y < Height; y++)
            {
                for (int k = Width * 4; k < PaddedRowBytes; k++)
                {
                    Assert.Equal(0, host.Buffer[y * PaddedRowBytes + k]);
                }
            }
        }

        [Fact]
        public void Ink_And_ZeroInk_AreBothMeasured_OnSameSurface()
        {
            using UiTestHost host = new UiTestHost(64, 64);
            host.OffersSurface = false;
            host.OffersBuffer = false;

            using UiSurfaceSession session = new UiSurfaceSession(host);
            Assert.True(session.Attach(new SKSizeI(64, 64)));

            SKColor target = new SKColor(0x40, 0x20, 0xB0, 0xFF);
            SKCanvas canvas = session.BeginFrame();
            canvas.Clear(SKColors.White);
            using SKPaint paint = new SKPaint { Color = target, IsAntialias = false };
            canvas.DrawRect(new SKRect(8f, 8f, 24f, 24f), paint);
            session.EndFrame();

            SKPixmap? pixmap = session.PeekPixels();
            Assert.NotNull(pixmap);

            // 有墨：颜色与写入的完全一致。
            Assert.Equal(target, pixmap!.GetPixelColor(16, 16));

            // 零墨负对照：同一块表面上没画过的地方必须是底色。
            Assert.Equal(SKColors.White, pixmap.GetPixelColor(40, 40));

            // 有墨的墨色统计（非白阈值 247）。
            Assert.True(UiTestPixels.CountNonWhite(pixmap, new SKRectI(8, 8, 24, 24), UiTestPixels.NonWhiteThreshold) > 0);

            // 零墨的墨色统计：同一块表面、同一个阈值，空白处必须是 0。
            Assert.Equal(0, UiTestPixels.CountNonWhite(pixmap, new SKRectI(32, 32, 56, 56), UiTestPixels.NonWhiteThreshold));
        }

        [Fact]
        public void ExternalBuffer_IsUsedZeroCopy_WhenHostOffersRawPixels()
        {
            using UiTestHost host = new UiTestHost(Width, Height);
            host.OffersSurface = false;
            host.OffersBuffer = true;
            host.SetExternalBuffer(Width, Height, PaddedRowBytes);

            using UiSurfaceSession session = new UiSurfaceSession(host);
            Assert.True(session.Attach(new SKSizeI(Width, Height)));

            Assert.True(session.UsesExternalMemory);
            Assert.Equal(PaddedRowBytes, session.RowBytes);

            // 内核画的字必须落进宿主那块内存——这才是"零拷贝"的可测形式。
            SKCanvas canvas = session.BeginFrame();
            canvas.Clear(SKColors.White);
            using SKPaint paint = new SKPaint { Color = SKColors.Black, IsAntialias = false };
            canvas.DrawRect(new SKRect(4f, 4f, 12f, 12f), paint);
            session.EndFrame();

            // 白底像素 (0,0)：BGRA 小端 → B=0xFF。
            Assert.Equal(0xFF, System.Runtime.InteropServices.Marshal.ReadByte(host.BufferPointer, 0));

            // 黑块像素 (5,5)：B=0x00 G=0x00 R=0x00 A=0xFF。
            int blackOffset = 5 * PaddedRowBytes + 5 * 4;
            Assert.Equal(0x00, System.Runtime.InteropServices.Marshal.ReadByte(host.BufferPointer, blackOffset));
            Assert.Equal(0x00, System.Runtime.InteropServices.Marshal.ReadByte(host.BufferPointer, blackOffset + 1));
            Assert.Equal(0x00, System.Runtime.InteropServices.Marshal.ReadByte(host.BufferPointer, blackOffset + 2));
            Assert.Equal(0xFF, System.Runtime.InteropServices.Marshal.ReadByte(host.BufferPointer, blackOffset + 3));
        }

        [Fact]
        public void SelfAllocatedSurface_IsUsed_WhenHostOffersNothing()
        {
            using UiTestHost host = new UiTestHost(Width, Height);
            host.OffersSurface = false;
            host.OffersBuffer = false;

            using UiSurfaceSession session = new UiSurfaceSession(host);
            Assert.True(session.Attach(new SKSizeI(Width, Height)));

            // 对照：宿主不给内存时内核自建，且不谎称是外部内存。
            Assert.False(session.UsesExternalMemory);
            Assert.Equal(Width * 4, session.RowBytes);

            SKCanvas canvas = session.BeginFrame();
            canvas.Clear(SKColors.White);
            using SKPaint paint = new SKPaint { Color = SKColors.Black, IsAntialias = false };
            canvas.DrawRect(new SKRect(4f, 4f, 12f, 12f), paint);
            session.EndFrame();

            SKPixmap? pixmap = session.PeekPixels();
            Assert.NotNull(pixmap);
            Assert.Equal(SKColors.Black, pixmap!.GetPixelColor(8, 8));
            Assert.Equal(SKColors.White, pixmap.GetPixelColor(30, 20));
        }

        [Fact]
        public void WrongPixelFormat_IsRejected()
        {
            using UiTestHost host = new UiTestHost(Width, Height);
            host.OffersSurface = true;
            host.ForceRgbaFormat = true;
            host.SetExternalBuffer(Width, Height, PaddedRowBytes);

            using UiSurfaceSession session = new UiSurfaceSession(host);

            // 负对照：宿主给错格式时内核必须当场炸掉，而不是让红蓝悄悄互换。
            InvalidOperationException error = Assert.Throws<InvalidOperationException>(
                () => session.Attach(new SKSizeI(Width, Height)));
            Assert.Contains("Bgra8888", error.Message);
        }

        [Fact]
        public void Frame_Lifecycle_RejectsNestedBegin()
        {
            using UiTestHost host = new UiTestHost(Width, Height);
            using UiSurfaceSession session = new UiSurfaceSession(host);
            Assert.True(session.Attach(new SKSizeI(Width, Height)));

            SKCanvas canvas = session.BeginFrame();
            Assert.True(session.IsFrameOpen);
            Assert.Throws<InvalidOperationException>(() => session.BeginFrame());
            session.EndFrame();
            Assert.False(session.IsFrameOpen);

            // EndFrame 重复调用是无害的：宿主的异常路径上多调一次不该把状态搞坏。
            session.EndFrame();
            Assert.False(session.IsFrameOpen);
            Assert.NotNull(canvas);
        }
    }
}
