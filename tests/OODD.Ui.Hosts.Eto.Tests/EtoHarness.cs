// Eto 腿的无头测试台：离屏表面 + A 层宿主 + 宿主出口取证。
//
// 这一层不开窗口、不起消息循环、不 new Application：
// EtoPropertyGridHost 不引用任何 Eto 类型，SkiaSharp 的离屏 SKSurface 走纯 CPU 光栅化。
// 设备像素/逻辑单位的换算只由 A 层的 RenderTo 一处做，测试台不再乘第二次。
//
// 纪律：先铺白底再画。离屏表面初始是全零透明黑，按"任一通道 <= 247 就算墨"的判据，
// 全零也是墨——不铺白底的话"没画就没有墨"这条反证永远不成立。

using System;
using SkiaSharp;
using OODD.PropertyGrid;

namespace OODD.Ui.Hosts.Eto.Tests
{
    /// <summary>一个只有三个标量的被测模型。</summary>
    public sealed class EtoProbeModel
    {
        /// <summary>名称。</summary>
        public string Name { get; set; } = "alpha";

        /// <summary>数量。</summary>
        public int Count { get; set; } = 3;

        /// <summary>开关。</summary>
        public bool Enabled { get; set; } = true;
    }

    /// <summary>Eto 腿的离屏测试台。</summary>
    internal sealed class EtoHarness : IDisposable
    {
        /// <summary>非白阈值上限。</summary>
        public const int InkThreshold = 247;

        private readonly SKSurface _surface;
        private readonly int _width;
        private readonly int _height;
        private bool _disposed;

        /// <summary>构造测试台。</summary>
        /// <param name="root">被测根对象。</param>
        /// <param name="width">表面宽（设备像素）。</param>
        /// <param name="height">表面高（设备像素）。</param>
        public EtoHarness(object root, int width = 420, int height = 600)
        {
            _width = width;
            _height = height;
            Grid = new PropertyGridWidget(root);
            Host = new EtoPropertyGridHost(Grid);
            _surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul))
                       ?? throw new InvalidOperationException("SKSurface.Create 失败");
            _surface.Canvas.Clear(SKColors.White);
            _surface.Flush();

            Host.InvalidateRequested += _ => InvalidateCount++;
            Host.RepaintRequested += () => RepaintRequests++;
            Host.ClipboardGet = () => Clipboard;
            Host.ClipboardSet = text => Clipboard = text;
        }

        /// <summary>被测网格。</summary>
        public PropertyGridWidget Grid { get; }

        /// <summary>A 层宿主。</summary>
        public EtoPropertyGridHost Host { get; }

        /// <summary>假剪贴板的内容。</summary>
        public string Clipboard { get; private set; } = string.Empty;

        /// <summary>帧尾报告脏区的次数。</summary>
        public int InvalidateCount { get; private set; }

        /// <summary>内核请宿主排绘制的次数。</summary>
        public int RepaintRequests { get; set; }

        /// <summary>画一帧。</summary>
        /// <param name="scale">设备像素 / 逻辑单位。</param>
        public void Render(float scale = 1f)
        {
            Host.RenderTo(_surface.Canvas, _width, _height, scale);
        }

        /// <summary>数整面上的墨点。</summary>
        /// <returns>墨点数。</returns>
        public int Ink()
        {
            SKPixmap pixmap = _surface.PeekPixels() ?? throw new InvalidOperationException("取像素视图失败");
            _surface.Flush();
            int count = 0;
            for (int y = 0; y < pixmap.Height; y++)
            {
                for (int x = 0; x < pixmap.Width; x++)
                {
                    SKColor c = pixmap.GetPixelColor(x, y);
                    if (c.Red <= InkThreshold || c.Green <= InkThreshold || c.Blue <= InkThreshold) count++;
                }
            }

            return count;
        }

        /// <inheritdoc />
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Host.Dispose();
            _surface.Dispose();
        }
    }
}
