// E 腿（内核自绘测试补齐）的公共装置：离屏宿主、弹层宿主替身、可控控件、按矩形排布的容器。
//
// 为什么自带一套而不复用别的腿的装置：
// 别的腿正在同一批目录里写测试，它们随时可能改自己的装置类。
// 本腿的用例只认这份文件里的类型，于是"别的腿改了装置 → 我的断言莫名其妙地红"这种
// 查不出来的耦合不会出现。
//
// 三条纪律贯穿本腿全部用例：
//   1. 期望值现场量取：矩形、像素数、事件次数都在断言当下从被测对象上读，不写死记忆里的数字。
//   2. 零结果断言必须配正对照：说"这里没有墨"的地方，同一块表面上必须另有一条"这里有墨"。
//   3. 非白阈值不得超过 247——抗锯齿边缘会差一两个通道，阈值再高就把浅色底当成了墨。

using System;
using System.Collections.Generic;
using SkiaSharp;
using OODD.Ui;
using OODD.Ui.Core;

namespace OODD.Ui.Tests.LegE
{
    /// <summary>弹层宿主替身：可拒绝重量层，并记录每一次请求与收起。</summary>
    public sealed class LegEPopupHost : IPopupLayerHost
    {
        private readonly List<PopupRequest> _requests = new List<PopupRequest>();

        /// <summary>是否接受重量层。false 时内核必须降级到轻量层。</summary>
        public bool AcceptHeavy { get; set; } = true;

        /// <summary>收到的请求数。</summary>
        public int ShowCount { get; private set; }

        /// <summary>被要求收起的次数。</summary>
        public int HideCount { get; private set; }

        /// <summary>历史请求。</summary>
        public IReadOnlyList<PopupRequest> Requests
        {
            get { return _requests; }
        }

        /// <summary>最近一次请求。</summary>
        public PopupRequest? LastRequest { get; private set; }

        /// <inheritdoc />
        public bool TryShowPopup(PopupRequest request)
        {
            ShowCount++;
            _requests.Add(request);
            LastRequest = request;
            return AcceptHeavy;
        }

        /// <inheritdoc />
        public void HidePopup()
        {
            HideCount++;
        }
    }

    /// <summary>E 腿的离屏宿主。宿主画布已经是设备像素，内核按 ScaleFactor 自己换算。</summary>
    public sealed class LegEHost : IUiHost, IDisposable
    {
        private readonly SKSurface _surface;
        private readonly LegEPopupHost _popupHost = new LegEPopupHost();
        private bool _disposed;

        /// <summary>构造离屏宿主。</summary>
        /// <param name="pixelWidth">设备像素宽。</param>
        /// <param name="pixelHeight">设备像素高。</param>
        /// <param name="scaleFactor">设备像素 / 逻辑单位。</param>
        public LegEHost(int pixelWidth = 200, int pixelHeight = 200, float scaleFactor = 1f)
        {
            PixelSize = new SKSizeI(pixelWidth, pixelHeight);
            ScaleFactor = scaleFactor;
            _surface = SKSurface.Create(new SKImageInfo(pixelWidth, pixelHeight, SKColorType.Bgra8888, SKAlphaType.Premul))
                       ?? throw new InvalidOperationException("SKSurface.Create 失败");
        }

        /// <summary>弹层宿主替身。</summary>
        public LegEPopupHost Popups
        {
            get { return _popupHost; }
        }

        /// <summary>宿主表面的句柄。像素断言要靠它取像素视图。</summary>
        public SKSurface Surface
        {
            get { return _surface; }
        }

        /// <summary>宿主记录的每一次 Invalidate。</summary>
        public List<SKRectI> Invalidations { get; } = new List<SKRectI>();

        /// <summary>宿主被请"安排一次重绘"的次数（kick 专用通道）。</summary>
        public int RepaintRequests { get; private set; }

        /// <inheritdoc />
        public SKCanvas Canvas
        {
            get { return _surface.Canvas; }
        }

        /// <inheritdoc />
        public SKSizeI PixelSize { get; set; }

        /// <inheritdoc />
        public float ScaleFactor { get; set; }

        /// <inheritdoc />
        public void Invalidate(SKRectI dirtyPixelRect)
        {
            Invalidations.Add(dirtyPixelRect);
        }

        /// <inheritdoc />
        public void RequestRepaint()
        {
            RepaintRequests++;
        }

        /// <inheritdoc />
        public void SetCursor(UiCursor cursor)
        {
        }

        /// <inheritdoc />
        public ITextInputSource? TextInput
        {
            get { return null; }
        }

        /// <inheritdoc />
        public IPopupLayerHost? PopupHost
        {
            get { return _popupHost; }
        }

        /// <summary>清空画布并铺上底色。</summary>
        /// <param name="color">底色。</param>
        public void Clear(SKColor color)
        {
            _surface.Canvas.Clear(color);
        }

        /// <summary>把画布内容刷进像素缓冲。</summary>
        public void Flush()
        {
            _surface.Flush();
        }

        /// <summary>取像素视图（不复制）。</summary>
        public SKPixmap? PeekPixels()
        {
            _surface.Flush();
            return _surface.PeekPixels();
        }

        /// <inheritdoc />
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _surface.Dispose();
        }
    }

    /// <summary>
    /// 可控尺寸的测试控件：量出来多大就是多大，画不画由测试决定。
    /// 布局类断言要的是"这个控件占多大"，不是它长什么样。
    /// </summary>
    public class LegEWidget : UiWidget
    {
        private readonly SKPaint _paint = new SKPaint();

        /// <summary>量算出来的宽。</summary>
        public float Width { get; set; } = 10f;

        /// <summary>量算出来的高。</summary>
        public float Height { get; set; } = 10f;

        /// <summary>绘制时是否填一块底色。</summary>
        public bool PaintBody { get; set; }

        /// <summary>填充色。</summary>
        public SKColor BodyColor { get; set; } = new SKColor(20, 20, 20);

        /// <inheritdoc />
        public override SKSize Measure(SKSize available)
        {
            return new SKSize(Width, Height);
        }

        /// <inheritdoc />
        public override void Arrange(SKRect finalRect)
        {
            Bounds = finalRect;
        }

        /// <inheritdoc />
        public override void Paint(SKCanvas canvas, UiTheme theme)
        {
            if (!PaintBody) return;
            _paint.Color = BodyColor;
            canvas.DrawRect(Bounds, _paint);
        }
    }

    /// <summary>可获焦的测试控件：只报焦点进出，不参与任何键鼠处理。</summary>
    public sealed class LegEFocusable : LegEWidget, IUiFocusable
    {
        /// <summary>是否可获焦。</summary>
        public bool CanFocus { get; set; } = true;

        /// <summary>获得焦点的次数。</summary>
        public int FocusInCount { get; private set; }

        /// <summary>失去焦点的次数。</summary>
        public int FocusOutCount { get; private set; }

        /// <inheritdoc />
        public void FocusIn()
        {
            FocusInCount++;
        }

        /// <inheritdoc />
        public void FocusOut()
        {
            FocusOutCount++;
        }
    }

    /// <summary>按显式矩形排布子节点的容器。测试用它把控件摆到确定的位置。</summary>
    public sealed class LegEStack : UiContainer
    {
        private readonly List<SKRect> _rects = new List<SKRect>();

        /// <summary>加入子节点并指定它的绝对矩形。</summary>
        /// <param name="child">子节点。</param>
        /// <param name="rect">绝对矩形。</param>
        public void AddAt(UiWidget child, SKRect rect)
        {
            Add(child);
            _rects.Add(rect);
        }

        /// <inheritdoc />
        public override SKSize Measure(SKSize available)
        {
            return available;
        }

        /// <inheritdoc />
        public override void Arrange(SKRect finalRect)
        {
            Bounds = finalRect;
            int count = Items.Count < _rects.Count ? Items.Count : _rects.Count;
            for (int i = 0; i < count; i++) Items[i].Arrange(_rects[i]);
        }
    }

    /// <summary>像素取证：数一块区域里的非白像素。</summary>
    public static class LegEPixels
    {
        /// <summary>非白阈值上限。抗锯齿边缘会差一两个通道，247 足够严。</summary>
        public const int NonWhiteThreshold = 247;

        /// <summary>逻辑矩形 → 设备矩形（只乘一次缩放系数）。</summary>
        /// <param name="logical">逻辑矩形。</param>
        /// <param name="scale">缩放系数。</param>
        public static SKRectI ToDevice(SKRect logical, float scale)
        {
            if (scale <= 0f) scale = 1f;
            return new SKRectI(
                (int)Math.Round(logical.Left * scale),
                (int)Math.Round(logical.Top * scale),
                (int)Math.Round(logical.Right * scale),
                (int)Math.Round(logical.Bottom * scale));
        }

        /// <summary>数一块逻辑区域里的非白像素数。</summary>
        /// <param name="host">宿主。</param>
        /// <param name="logical">逻辑矩形。</param>
        public static int Count(LegEHost host, SKRect logical)
        {
            return CountRaw(host, ToDevice(logical, host.ScaleFactor), NonWhiteThreshold);
        }

        /// <summary>数一块设备区域里的非白像素数。</summary>
        /// <param name="host">宿主。</param>
        /// <param name="rect">设备矩形。</param>
        /// <param name="threshold">非白阈值，不得高于 <see cref="NonWhiteThreshold"/>。</param>
        public static int CountRaw(LegEHost host, SKRectI rect, int threshold)
        {
            if (threshold > NonWhiteThreshold)
                throw new ArgumentOutOfRangeException(nameof(threshold), "非白阈值不得高于 " + NonWhiteThreshold);
            SKPixmap? pixmap = host.PeekPixels();
            if (pixmap == null) return 0;
            return CountNonWhite(pixmap, rect, threshold);
        }

        /// <summary>数一块区域里的非白像素数。阈值固定为 247。</summary>
        /// <param name="pixmap">像素视图。</param>
        /// <param name="rect">区域。</param>
        public static int CountNonWhite(SKPixmap pixmap, SKRectI rect)
        {
            return CountNonWhite(pixmap, rect, NonWhiteThreshold);
        }

        /// <summary>数一块区域里的非白像素数。</summary>
        /// <param name="pixmap">像素视图。</param>
        /// <param name="rect">区域。</param>
        /// <param name="threshold">非白阈值，不得高于 <see cref="NonWhiteThreshold"/>。</param>
        public static int CountNonWhite(SKPixmap pixmap, SKRectI rect, int threshold)
        {
            if (threshold > NonWhiteThreshold)
                throw new ArgumentOutOfRangeException(nameof(threshold), "非白阈值不得高于 " + NonWhiteThreshold);
            int count = 0;
            int left = Math.Max(0, rect.Left);
            int top = Math.Max(0, rect.Top);
            int right = Math.Min(pixmap.Width, rect.Right);
            int bottom = Math.Min(pixmap.Height, rect.Bottom);
            for (int y = top; y < bottom; y++)
            {
                for (int x = left; x < right; x++)
                {
                    SKColor c = pixmap.GetPixelColor(x, y);
                    if (c.Red <= threshold || c.Green <= threshold || c.Blue <= threshold) count++;
                }
            }
            return count;
        }

        /// <summary>找出所有"有墨"的行段。每段是首行与末行（含）。</summary>
        /// <param name="pixmap">像素视图。</param>
        public static List<int[]> InkRowBands(SKPixmap pixmap)
        {
            List<int[]> bands = new List<int[]>();
            int bandStart = -1;
            for (int y = 0; y < pixmap.Height; y++)
            {
                bool ink = false;
                for (int x = 0; x < pixmap.Width; x++)
                {
                    SKColor c = pixmap.GetPixelColor(x, y);
                    if (c.Red <= NonWhiteThreshold || c.Green <= NonWhiteThreshold || c.Blue <= NonWhiteThreshold)
                    {
                        ink = true;
                        break;
                    }
                }
                if (ink && bandStart < 0) bandStart = y;
                else if (!ink && bandStart >= 0)
                {
                    bands.Add(new int[] { bandStart, y - 1 });
                    bandStart = -1;
                }
            }
            if (bandStart >= 0) bands.Add(new int[] { bandStart, pixmap.Height - 1 });
            return bands;
        }
    }
}
