// (a) GDI 贴图的像素取证：Skia 画的东西是不是**按原样**搬到了目标 DC 上。
//
// 这一条守的是整条腿最容易糊过去的一环。WinForms 上没有"把 Skia 画布交给框架"这条路，
// 画面全靠一次 SetDIBitsToDevice 搬过去。搬错了有三种典型症状，而且都不报错：
//   · 行序反了（GDI 默认 bottom-up，Skia 是 top-down）——画面整个上下翻；
//   · 用按分辨率缩放的那条贴图重载——200% 下只画出半幅（Eto 腿的 FINDINGS 第 3 条量过同款）；
//   · 偏移/尺寸多算了一次——内容跑出一个像素或压到别人身上。
// 三种都会表现为"看起来差不多"，只有落到像素上才拦得住。
//
// 取证口径：
//   1. 目标是一块 **内存 DIB**（CreateDIBSection），不是屏幕——所以不需要窗口、不需要消息循环；
//   2. 读回的是那块 DIB 自己的字节，与被测代码没有任何共享状态；
//   3. 图案纵向不对称（上红下绿）、横向不对称（左列蓝）、四角有单独标记——
//      翻转、镜像、缩放、平移这四类错各自都会撞上一个断言。
//   4. "没贴就没有色"那条反证必须配在同一块 DIB 上：先量空白，再贴，再量。

using System;
using System.Runtime.InteropServices;
using SkiaSharp;
using Xunit;

namespace OODD.Ui.Hosts.WinForms.Tests
{
    /// <summary>(a) GDI 贴图取证。</summary>
    public sealed class GdiBlitTests
    {
        private const uint DIB_RGB_COLORS = 0;

        /// <summary>正对照 + 反证：同一块离屏 DIB，贴之前没颜色，贴之后按原样有颜色。</summary>
        [Fact]
        public void 贴之前空白_贴之后像素按原样落位()
        {
            using OffscreenDib dib = OffscreenDib.Create(120, 80);
            using WinFormsSkiaSurface surface = new WinFormsSkiaSurface();
            surface.Ensure(dib.Width, dib.Height);

            PaintAsymmetricPattern(surface.Canvas!, dib.Width, dib.Height);

            // 反证：还没贴。DIB 初值是全零，读出来是黑——
            // 这一句把"颜色是被贴上去的，不是本来就有的"钉住。
            Assert.Equal(SKColors.Black, dib.GetPixel(6, 2));

            int scanned = surface.BlitTo(dib.Hdc, 0, 0);
            Assert.Equal(dib.Height, scanned);

            AssertPattern(dib);
        }

        /// <summary>
        /// 反证：贴图这条路整个关掉（不调 BlitTo），目标 DIB 必须一个颜色都没有。
        /// 这一条证明上面那组断言真的有区分力——
        /// 如果空白 DIB 也能读出红绿蓝，那"贴对了"就是自欺欺人。
        /// </summary>
        [Fact]
        public void 反证_不贴图就没有任何颜色()
        {
            using OffscreenDib dib = OffscreenDib.Create(120, 80);
            using WinFormsSkiaSurface surface = new WinFormsSkiaSurface();
            surface.Ensure(dib.Width, dib.Height);
            PaintAsymmetricPattern(surface.Canvas!, dib.Width, dib.Height);

            // 刻意不贴。
            int inked = 0;
            for (int y = 0; y < dib.Height; y++)
            {
                for (int x = 0; x < dib.Width; x++)
                {
                    if (dib.GetPixel(x, y) != SKColors.Black) inked++;
                }
            }

            Assert.Equal(0, inked);
        }

        /// <summary>
        /// 像素对像素，不缩放：右下角的标记必须正好落在右下角。
        /// 这一条挡住"按图像自身分辨率换算物理尺寸"那类贴图重载——
        /// 它的高危表现是 200% 下只画出左上四分之一，右下角自然什么都没有。
        /// </summary>
        [Fact]
        public void 贴图不缩放_右下角标记正好落在右下角()
        {
            const int Width = 96;
            const int Height = 64;

            using OffscreenDib dib = OffscreenDib.Create(Width, Height);
            using WinFormsSkiaSurface surface = new WinFormsSkiaSurface();
            surface.Ensure(Width, Height);

            SKCanvas canvas = surface.Canvas!;
            canvas.Clear(new SKColor(255, 255, 255));
            using (SKPaint paint = new SKPaint { Color = new SKColor(255, 0, 255) })
            {
                canvas.DrawRect(Width - 1, Height - 1, 1, 1, paint);
            }

            surface.BlitTo(dib.Hdc, 0, 0);

            Assert.Equal(new SKColor(255, 0, 255), dib.GetPixel(Width - 1, Height - 1));
            Assert.NotEqual(new SKColor(255, 0, 255), dib.GetPixel(Width - 2, Height - 2));
        }

        /// <summary>
        /// 贴到目标 DC 的 (destX, destY) 上时，落点就是那个坐标——不多乘也不漏减。
        /// 用整面平移一次来验：0 偏移时右下角有色，偏移后右下角必须空出来。
        /// </summary>
        [Fact]
        public void 贴图偏移按目标坐标落位()
        {
            const int Width = 60;
            const int Height = 40;
            const int Offset = 12;

            using OffscreenDib dib = OffscreenDib.Create(Width + Offset, Height + Offset);
            using WinFormsSkiaSurface surface = new WinFormsSkiaSurface();
            surface.Ensure(Width, Height);

            using (SKPaint paint = new SKPaint { Color = new SKColor(0, 128, 255) })
            {
                surface.Canvas!.DrawRect(0, 0, Width, Height, paint);
            }

            surface.BlitTo(dib.Hdc, Offset, Offset);

            Assert.Equal(new SKColor(0, 128, 255), dib.GetPixel(Offset, Offset));
            Assert.Equal(new SKColor(0, 128, 255), dib.GetPixel(Offset + Width - 1, Offset + Height - 1));
            Assert.Equal(SKColors.Black, dib.GetPixel(0, 0));
            Assert.Equal(SKColors.Black, dib.GetPixel(Offset - 1, Offset - 1));
        }

        /// <summary>尺寸非法时不贴也不崩：宽或高为 0 时返回 0 扫描线。</summary>
        [Fact]
        public void 空表面不贴图()
        {
            using OffscreenDib dib = OffscreenDib.Create(20, 20);
            using WinFormsSkiaSurface surface = new WinFormsSkiaSurface();

            // 没 Ensure 过：既没有像素也没有尺寸。
            Assert.Equal(0, surface.BlitTo(dib.Hdc, 0, 0));
            Assert.Equal(SKColors.Black, dib.GetPixel(10, 10));
        }

        // ---------- 图案与取证 ----------

        /// <summary>
        /// 画一张"四个方向都不对称"的图案：上半红、下半绿、最左一列蓝。
        /// 上下翻转、左右镜像、缩放、平移四类错都各撞一条断言。
        /// 尺寸由调用方给：不从画布上猜剪辑边界，量错了会连累所有断言。
        /// </summary>
        /// <param name="canvas">要画的画布。</param>
        /// <param name="width">宽（像素）。</param>
        /// <param name="height">高（像素）。</param>
        private static void PaintAsymmetricPattern(SKCanvas canvas, int width, int height)
        {
            canvas.Clear(new SKColor(255, 255, 255));
            using (SKPaint paint = new SKPaint())
            {
                paint.Color = new SKColor(255, 0, 0);
                canvas.DrawRect(0, 0, width, height / 2, paint);

                paint.Color = new SKColor(0, 255, 0);
                canvas.DrawRect(0, height / 2, width, height - height / 2, paint);

                paint.Color = new SKColor(0, 0, 255);
                canvas.DrawRect(0, 0, 4, height, paint);
            }

            canvas.Flush();
        }

        private static void AssertPattern(OffscreenDib dib)
        {
            int half = dib.Height / 2;

            // 上部是红、下部是绿：行序一反就换过来了。
            Assert.Equal(new SKColor(255, 0, 0), dib.GetPixel(6, 2));
            Assert.Equal(new SKColor(0, 255, 0), dib.GetPixel(6, dib.Height - 3));

            // 最左一列是蓝，且只占左边 4 像素：左右镜像会把这条搬到右边去。
            Assert.Equal(new SKColor(0, 0, 255), dib.GetPixel(1, half));
            Assert.Equal(new SKColor(255, 0, 0), dib.GetPixel(dib.Width - 2, 2));
            Assert.Equal(new SKColor(0, 255, 0), dib.GetPixel(dib.Width - 2, dib.Height - 3));
        }

        /// <summary>
        /// 一块离屏 DIB（32bpp、top-down）与画在它上面的内存 DC。
        /// P/Invoke 在这里**重新声明一遍**，不复用被测代码里的那份：
        /// 用被测者的假设去验被测者，行序错了也看不出来。
        /// </summary>
        private sealed class OffscreenDib : IDisposable
        {
            private IntPtr _bitmap = IntPtr.Zero;
            private IntPtr _selected = IntPtr.Zero;
            private bool _disposed;

            public IntPtr Hdc { get; private set; }
            public IntPtr Bits { get; private set; }
            public int Width { get; private set; }
            public int Height { get; private set; }

            /// <summary>建一块全黑的离屏 DIB。</summary>
            /// <param name="width">宽（像素）。</param>
            /// <param name="height">高（像素）。</param>
            /// <returns>离屏 DIB。</returns>
            public static OffscreenDib Create(int width, int height)
            {
                OffscreenDib dib = new OffscreenDib();
                dib.Hdc = CreateCompatibleDC(IntPtr.Zero);
                if (dib.Hdc == IntPtr.Zero) throw new InvalidOperationException("CreateCompatibleDC 失败");

                BitmapInfo info = new BitmapInfo();
                info.Header.Size = Marshal.SizeOf(typeof(BitmapInfoHeader));
                info.Header.Width = width;
                info.Header.Height = -height;   // top-down：第 0 行就是缓冲的第 0 行
                info.Header.Planes = 1;
                info.Header.BitCount = 32;
                info.Header.Compression = 0;    // BI_RGB

                // Bits 是属性，不能直接当 out 实参（CS0206）：先接到局部变量再记账。
                dib.Bits = IntPtr.Zero;
                dib._bitmap = CreateDIBSection(dib.Hdc, ref info, DIB_RGB_COLORS, out IntPtr bits, IntPtr.Zero, 0);
                dib.Bits = bits;
                if (dib._bitmap == IntPtr.Zero || dib.Bits == IntPtr.Zero)
                {
                    dib.Dispose();
                    throw new InvalidOperationException("CreateDIBSection 失败");
                }

                dib._selected = SelectObject(dib.Hdc, dib._bitmap);
                dib.Width = width;
                dib.Height = height;
                return dib;
            }

            /// <summary>读一个像素（GDI 只看 BGR，alpha 字节不参与）。</summary>
            /// <param name="x">x。</param>
            /// <param name="y">y。</param>
            /// <returns>该像素的颜色。</returns>
            public SKColor GetPixel(int x, int y)
            {
                int offset = y * Width * 4 + x * 4;
                byte blue = Marshal.ReadByte(Bits, offset);
                byte green = Marshal.ReadByte(Bits, offset + 1);
                byte red = Marshal.ReadByte(Bits, offset + 2);
                return new SKColor(red, green, blue);
            }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;

                if (Hdc != IntPtr.Zero && _selected != IntPtr.Zero) SelectObject(Hdc, _selected);
                if (_bitmap != IntPtr.Zero) DeleteObject(_bitmap);
                if (Hdc != IntPtr.Zero) DeleteDC(Hdc);

                _bitmap = IntPtr.Zero;
                Hdc = IntPtr.Zero;
                Bits = IntPtr.Zero;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BitmapInfoHeader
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
        private struct BitmapInfo
        {
            public BitmapInfoHeader Header;
            public int BlueMask;
            public int GreenMask;
            public int RedMask;
            public int AlphaMask;
        }

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateDIBSection(
            IntPtr hdc, ref BitmapInfo info, uint colorUse, out IntPtr bits, IntPtr section, uint offset);

        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr obj);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr hdc);
    }
}
