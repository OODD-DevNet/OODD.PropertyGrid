// WinForms 腿的无头测试台：离屏表面 + 纯逻辑宿主 + 宿主出口取证。
//
// 三条纪律（与仓库里另外几条腿一致）：
//   1. 期望值现场量取：区域、行下标、编辑器实例都在断言当下从被测对象上读，
//      不写死记忆里的数字；
//   2. 零结果断言必须配正对照：只说"这里没有墨"，整个渲染停了也会通过；
//   3. 非白阈值不得高于 247——抗锯齿边缘会差一两个通道，阈值再高就把浅底色当成墨。
//
// 这套装置**不需要窗口、不需要 WinForms 运行时**：
// 它只碰 A 层（纯逻辑层）与内核，SkiaSharp 的离屏 SKSurface 走纯 CPU 光栅化。
// B 层（框架壳）由 GdiBlitTests / KeyMapTests / LayerBoundaryTests 各自取证，
// 因为那几处的产物是 GDI 与按键表，不是这套网格行为。

using System;
using System.Collections.Generic;
using SkiaSharp;
using OODD.PropertyGrid;
using OODD.PropertyModel;
using OODD.Ui;
using OODD.Ui.Core;

namespace OODD.Ui.Hosts.WinForms.Tests
{
    /// <summary>WinForms 腿的无头测试台。</summary>
    internal sealed class WinFormsHarness : IDisposable
    {
        /// <summary>非白阈值上限。抗锯齿边缘会差一两个通道，247 足够严。</summary>
        public const int InkThreshold = 247;

        /// <summary>表面宽（像素）。</summary>
        public const int SurfaceWidth = 420;

        /// <summary>
        /// 表面高（像素）。
        /// 默认行高 24px，留出末行之下的一条空白带；空白带是"点空白不选中任何行"的落点。
        /// </summary>
        public const int SurfaceHeight = 600;

        private SKSurface _surface;
        private readonly int _width;
        private readonly int _height;
        private int _devW;
        private int _devH;
        private bool _disposed;

        /// <summary>构造测试台。</summary>
        /// <param name="root">被描述的根对象。</param>
        /// <param name="width">表面宽（像素）。</param>
        /// <param name="height">表面高（像素）。</param>
        public WinFormsHarness(object root, int width = SurfaceWidth, int height = SurfaceHeight)
        {
            // SKSurface（SkiaSharp 3.119.4）不暴露 Width/Height，尺寸只能自己记账。
            _width = width;
            _height = height;

            Host = new WinFormsPropertyGridHost(root);
            Grid = Host.Grid;

            _surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul))
                       ?? throw new InvalidOperationException("SKSurface.Create 失败");
            _devW = width;
            _devH = height;

            // 先铺白底：离屏表面的初始像素是全零的透明黑，
            // 按"任一通道 <= 247 就算墨"的判据，全零也算墨，
            // "没画就没有墨"那条反证会变成永远通不过的假断言。
            _surface.Canvas.Clear(SKColors.White);
            _surface.Flush();

            Clipboard = new FakeClipboard();
            Host.ClipboardGet = Clipboard.Read;
            Host.ClipboardSet = Clipboard.Write;

            Host.InvalidateRequested += rect => InvalidateRects.Add(rect);
            Host.RepaintRequested += () => RepaintRequests++;
            Host.CursorRequested += cursor => LastCursor = cursor;
            Host.PopupRequested += request => PopupRequests.Add(request);
            Host.PopupClosed += () => PopupClosedCount++;
            Host.CompositionStateChanged += flag => CompositionStates.Add(flag);
            Host.CaretRectRequested += rect => CaretRects.Add(rect);
        }

        /// <summary>纯逻辑层宿主。</summary>
        public WinFormsPropertyGridHost Host { get; }

        /// <summary>被测的属性网格。</summary>
        public PropertyGridWidget Grid { get; }

        /// <summary>假剪贴板（宿主出口接的就是它）。</summary>
        public FakeClipboard Clipboard { get; }

        /// <summary>内核发过来的弹层请求。</summary>
        public List<PopupRequest> PopupRequests { get; } = new List<PopupRequest>();

        /// <summary>内核要求收弹层的次数。</summary>
        public int PopupClosedCount { get; private set; }

        /// <summary>组合态变化序列。</summary>
        public List<bool> CompositionStates { get; } = new List<bool>();

        /// <summary>最后一次内核要求的光标。</summary>
        public UiCursor? LastCursor { get; private set; }

        /// <summary>内核广播过的插入符设备矩形。</summary>
        public List<SKRect> CaretRects { get; } = new List<SKRect>();

        /// <summary>内核广播过的重绘脏区。</summary>
        public List<SKRectI> InvalidateRects { get; } = new List<SKRectI>();

        /// <summary>内核请"安排一次重绘"的次数（kick 专用通道，与 InvalidateRects 分离）。</summary>
        public int RepaintRequests { get; set; }

        /// <summary>表面宽（像素）。</summary>
        public int Width
        {
            get { return _width; }
        }

        /// <summary>表面高（像素）。</summary>
        public int Height
        {
            get { return _height; }
        }

        /// <summary>离屏画布。</summary>
        public SKCanvas Canvas
        {
            get { return _surface.Canvas; }
        }

        /// <summary>画一帧。</summary>
        /// <param name="scale">设备像素 / 逻辑单位。</param>
        public void Render(float scale = 1f)
        {
            Scale = scale;
            // 真实应用里 RenderTo 收的是设备像素尺寸（width*scale），基座内部按 scale 把逻辑布局撑满整块表面；
            // 表面位图也必须是设备尺寸，否则 scale>1 时逻辑视口被减半、行被虚拟化，点击会落空（弹层请求发不出来）。
            int deviceWidth = (int)Math.Round(_width * scale, MidpointRounding.AwayFromZero);
            int deviceHeight = (int)Math.Round(_height * scale, MidpointRounding.AwayFromZero);
            if (_surface == null || _devW != deviceWidth || _devH != deviceHeight)
            {
                _surface?.Dispose();
                _surface = SKSurface.Create(new SKImageInfo(deviceWidth, deviceHeight, SKColorType.Bgra8888, SKAlphaType.Premul))
                           ?? throw new InvalidOperationException("SKSurface.Create 失败");
            }

            _devW = deviceWidth;
            _devH = deviceHeight;
            _surface.Canvas.Clear(SKColors.White);
            _surface.Flush();
            Host.RenderTo(_surface.Canvas, deviceWidth, deviceHeight, scale);
        }

        /// <summary>本帧的缩放系数（设备像素 / 逻辑单位）。</summary>
        public float Scale { get; private set; } = 1f;

        /// <summary>表面宽（设备像素）。scale &gt; 1 时等于逻辑宽 × scale。</summary>
        public int PixelWidth
        {
            get { return _devW; }
        }

        /// <summary>表面高（设备像素）。</summary>
        public int PixelHeight
        {
            get { return _devH; }
        }

        /// <summary>逻辑矩形 → 设备像素矩形（乘一次缩放）。</summary>
        /// <param name="logical">逻辑矩形。</param>
        /// <returns>设备像素矩形。</returns>
        public SKRectI ToDeviceRect(SKRectI logical)
        {
            if (Scale == 1f) return logical;
            return new SKRectI(
                (int)Math.Round(logical.Left * Scale, MidpointRounding.AwayFromZero),
                (int)Math.Round(logical.Top * Scale, MidpointRounding.AwayFromZero),
                (int)Math.Round(logical.Right * Scale, MidpointRounding.AwayFromZero),
                (int)Math.Round(logical.Bottom * Scale, MidpointRounding.AwayFromZero));
        }

        /// <summary>取像素视图（不复制）。</summary>
        public SKPixmap Pixels()
        {
            _surface.Flush();
            return _surface.PeekPixels() ?? throw new InvalidOperationException("取像素视图失败");
        }

        /// <summary>数一块区域里的"有墨"像素。</summary>
        /// <param name="region">区域（**逻辑**坐标）；null 表示整面。</param>
        /// <returns>墨点数。</returns>
        public int Ink(SKRectI? region = null)
        {
            SKPixmap pixmap = Pixels();
            if (region == null) return CountInk(pixmap, new SKRectI(0, 0, pixmap.Width, pixmap.Height));
            return CountInk(pixmap, ToDeviceRect(region.Value));
        }

        /// <summary>数一块区域里的"有墨"像素。</summary>
        /// <param name="pixmap">像素视图。</param>
        /// <param name="rect">区域（设备像素）。</param>
        /// <returns>墨点数。</returns>
        public static int CountInk(SKPixmap pixmap, SKRectI rect)
        {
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
                    if (c.Red <= InkThreshold || c.Green <= InkThreshold || c.Blue <= InkThreshold) count++;
                }
            }

            return count;
        }

        /// <summary>某一行的标签格在**表面坐标**上的矩形。</summary>
        /// <param name="rowIndex">行下标。</param>
        /// <returns>标签格矩形（表面坐标）。</returns>
        public SKRectI LabelRect(int rowIndex)
        {
            return ToSurfaceRect(Row(rowIndex).Label.Bounds);
        }

        /// <summary>某一行的值格（编辑器）在**表面坐标**上的矩形。</summary>
        /// <param name="rowIndex">行下标。</param>
        /// <returns>值格矩形（表面坐标）。</returns>
        public SKRectI ValueRect(int rowIndex)
        {
            PropertyGridRowWidget row = Row(rowIndex);
            UiWidget editor = row.Editor ?? throw new InvalidOperationException("第 " + rowIndex + " 行没有编辑器");
            return ToSurfaceRect(editor.Bounds);
        }

        /// <summary>把控件树坐标的矩形映射到表面坐标（去掉滚动偏移）。</summary>
        /// <param name="rect">控件树坐标矩形。</param>
        /// <returns>表面坐标矩形。</returns>
        public SKRectI ToSurfaceRect(SKRect rect)
        {
            SKRect surface = Grid.Viewport.MapToSurface(rect);
            return new SKRectI(
                (int)Math.Round(surface.Left, MidpointRounding.AwayFromZero),
                (int)Math.Round(surface.Top, MidpointRounding.AwayFromZero),
                (int)Math.Round(surface.Right, MidpointRounding.AwayFromZero),
                (int)Math.Round(surface.Bottom, MidpointRounding.AwayFromZero));
        }

        /// <summary>取物化出来的某一行。</summary>
        /// <param name="rowIndex">行下标。</param>
        /// <returns>行控件。</returns>
        public PropertyGridRowWidget Row(int rowIndex)
        {
            PropertyGridRowWidget? row = Grid.RowWidgetAt(rowIndex);
            if (row == null)
                throw new InvalidOperationException("第 " + rowIndex + " 行没有物化（虚拟化窗口之外）");
            return row;
        }

        /// <summary>找出值类型是指定类型的那一行。</summary>
        /// <param name="valueType">值类型。</param>
        /// <returns>行下标；找不到时返回 -1。</returns>
        public int RowIndexOfValueType(Type valueType)
        {
            for (int i = 0; i < Grid.Rows.Count; i++)
            {
                object? value = Grid.Rows[i].Value;
                if (value != null && value.GetType() == valueType) return i;
            }

            return -1;
        }

        /// <summary>按模型成员名找行下标（取路径最后一段的名字段，不依赖显示名）。</summary>
        /// <param name="propertyName">属性名。</param>
        /// <returns>行下标；找不到时返回 -1。</returns>
        public int RowIndexOfProperty(string propertyName)
        {
            IReadOnlyList<PropertyRow> rows = Grid.Rows;
            for (int i = 0; i < rows.Count; i++)
            {
                PropertyPath path = rows[i].Path;
                if (path.Count == 0) continue;
                PathSegment last = path[path.Count - 1];
                if (last.Kind != PathSegmentKind.Name) continue;
                if (string.Equals(last.Name, propertyName, StringComparison.Ordinal)) return i;
            }

            return -1;
        }

        /// <summary>
        /// 找一个"普通行"：已物化、没有展开箭头、有编辑器。
        /// 展开箭头画在标签格最左边，点到它会变成展开/折叠而不是选中。
        /// </summary>
        /// <returns>行下标。</returns>
        public int FirstPlainRow()
        {
            for (int i = 0; i < Grid.Rows.Count; i++)
            {
                PropertyGridRowWidget? row = Grid.RowWidgetAt(i);
                if (row == null) continue;
                if (row.Label.IsExpandable) continue;
                if (row.Editor == null) continue;
                return i;
            }

            throw new InvalidOperationException("找不到可点的普通行（一个都没物化？）");
        }

        /// <summary>点进某一行的值格，让它的编辑器进入编辑态。</summary>
        /// <param name="rowIndex">行下标。</param>
        public void ClickValueCell(int rowIndex)
        {
            SKRectI value = ValueRect(rowIndex);
            Host.PointerDown(value.Left + 6f, value.Top + value.Height * 0.5f, PointerButton.Primary);
        }

        /// <inheritdoc />
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _surface.Dispose();
            Host.Dispose();
        }
    }

    /// <summary>
    /// 假剪贴板。宿主出口接的是它，所以剪贴板往返可以在无头下取证，
    /// 不去碰真实的系统剪贴板（那既不可靠也会污染开发机）。
    /// </summary>
    internal sealed class FakeClipboard
    {
        private string _text = string.Empty;

        /// <summary>读。</summary>
        /// <returns>剪贴板文本。</returns>
        public string Read()
        {
            return _text;
        }

        /// <summary>写。</summary>
        /// <param name="text">文本。</param>
        public void Write(string text)
        {
            _text = text ?? string.Empty;
        }
    }
}
