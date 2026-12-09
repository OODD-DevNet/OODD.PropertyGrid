// Avalonia 宿主腿的公共装置：离屏表面 + 纯逻辑宿主 + 取证。
//
// 三条纪律（与仓库里另外几条腿一致）：
//   1. 期望值现场量取：区域、行下标、编辑器实例都在断言当下从被测对象上读，
//      不写死记忆里的数字；
//   2. 零结果断言必须配正对照：只说"这里没有墨"，整个渲染停了也会通过；
//   3. 非白阈值不得高于 247——抗锯齿边缘会差一两个通道，阈值再高就把浅底色当成墨。
//
// 这套装置**不需要窗口、不需要 Avalonia 运行时**：
// 它只碰 A 层（纯逻辑层）与内核，SkiaSharp 的离屏 SKSurface 走纯 CPU 光栅化。

using System;
using SkiaSharp;
using OODD.PropertyGrid;
using OODD.Ui.Core;
using OODD.Ui.Editors;

namespace OODD.Ui.Hosts.Avalonia.Tests
{
    /// <summary>Avalonia 腿的无头测试台。</summary>
    internal sealed class AvaloniaHarness : IDisposable
    {
        /// <summary>非白阈值上限。抗锯齿边缘会差一两个通道，247 足够严。</summary>
        public const int InkThreshold = 247;

        /// <summary>表面宽（像素）。</summary>
        public const int SurfaceWidth = 420;

        /// <summary>
        /// 表面高（像素）。
        /// 取 1280 是有意的：默认行高已从 24px 调到 32px，样例模型的行内容约七百像素高，
        /// 留出末行之下的一整条空白带——空白带是"点空白不选中任何行"那条反证的落点。
        /// 这是**测试侧的几何假设**跟不上产品（不是产品回归），按 9.2 的纪律修夹具。
        /// 以后再加样例属性或调行高要复核这条：视口里必须始终留有一段没有行的区域。
        /// </summary>
        public const int SurfaceHeight = 1280;

        private readonly SKSurface _surface;
        private readonly int _width;
        private readonly int _height;
        private bool _disposed;

        /// <summary>构造测试台。</summary>
        /// <param name="root">被描述的根对象。</param>
        /// <param name="width">表面宽（像素）。</param>
        /// <param name="height">表面高（像素）。</param>
        public AvaloniaHarness(object root, int width = SurfaceWidth, int height = SurfaceHeight)
        {
            Grid = new PropertyGridWidget(root);
            Host = new AvaloniaPropertyGridHost(Grid);
            _width = width;
            _height = height;
            _surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul))
                       ?? throw new InvalidOperationException("SKSurface.Create 失败");

            // 先铺一层白底：不铺的话离屏表面的初始像素是全零的透明黑，
            // 按"任一通道 <= 247 就算墨"的判据，全零也算墨——
            // "没画就没有墨"那条反证就会变成永远通不过的假断言。
            _surface.Canvas.Clear(SKColors.White);
            _surface.Flush();
        }

        /// <summary>纯逻辑层宿主。</summary>
        public AvaloniaPropertyGridHost Host { get; }

        /// <summary>被测的属性网格。</summary>
        public PropertyGridWidget Grid { get; }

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

        /// <summary>画一帧（UI 线程）。</summary>
        /// <param name="scale">设备像素 / 逻辑单位。</param>
        public void Render(float scale = 1f)
        {
            Host.RenderTo(_surface.Canvas, _width, _height, scale);
        }

        /// <summary>取像素视图（不复制）。</summary>
        public SKPixmap Pixels()
        {
            _surface.Flush();
            return _surface.PeekPixels() ?? throw new InvalidOperationException("取像素视图失败");
        }

        /// <summary>数一块区域里的"有墨"像素。</summary>
        /// <param name="region">区域（设备像素）；null 表示整面。</param>
        /// <returns>墨点数。</returns>
        public int Ink(SKRectI? region = null)
        {
            SKPixmap pixmap = Pixels();
            return CountInk(pixmap, region ?? new SKRectI(0, 0, pixmap.Width, pixmap.Height));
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
        /// <returns>标签格矩形（设备像素，与 scale=1 的表面一一对应）。</returns>
        public SKRectI LabelRect(int rowIndex)
        {
            PropertyGridRowWidget row = Row(rowIndex);
            SKRect label = row.Label.Bounds;
            float offset = Grid.Viewport.ScrollOffset;
            return new SKRectI(
                (int)Math.Round(label.Left),
                (int)Math.Round(label.Top - offset),
                (int)Math.Round(label.Right),
                (int)Math.Round(label.Bottom - offset));
        }

        /// <summary>某一行的值格（编辑器）在**表面坐标**上的矩形。</summary>
        /// <param name="rowIndex">行下标。</param>
        /// <returns>值格矩形（设备像素）。</returns>
        public SKRectI ValueRect(int rowIndex)
        {
            PropertyGridRowWidget row = Row(rowIndex);
            UiWidget editor = row.Editor ?? throw new InvalidOperationException("第 " + rowIndex + " 行没有编辑器");
            SKRect value = editor.Bounds;
            float offset = Grid.Viewport.ScrollOffset;
            return new SKRectI(
                (int)Math.Round(value.Left),
                (int)Math.Round(value.Top - offset),
                (int)Math.Round(value.Right),
                (int)Math.Round(value.Bottom - offset));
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

        /// <summary>找出值类型是指定类型的那一行（枚举行/文本行）。</summary>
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

        /// <summary>
        /// 找一个"普通行"：已物化、没有展开箭头、有编辑器。
        /// </summary>
        /// <remarks>
        /// 展开箭头画在标签格最左边，点到它会变成展开/折叠而不是选中，
        /// 所以"点标签列选中行"这条断言必须挑一个没有箭头的行。
        /// </remarks>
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

        /// <summary>末行之下、视口之内的空白带上取一个点（不在任何行 Bounds 里）。</summary>
        /// <returns>表面坐标。</returns>
        public SKPoint BlankPoint()
        {
            SKRect viewport = Grid.Viewport.Bounds;
            PropertyGridRowWidget? last = Grid.RowWidgetAt(Grid.Window.LastMaterializedRow);
            float top = last == null ? viewport.Top : last.Bounds.Bottom + 4f;

            for (float y = top; y < viewport.Bottom - 1f; y += 1f)
            {
                for (float x = Grid.Options.LabelColumnWidth + 8f; x < Grid.Bounds.Right - 2f; x += 7f)
                {
                    SKPoint p = new SKPoint(x, y);
                    if (!InsideAnyRow(p)) return p;
                }
            }

            throw new InvalidOperationException("视口里找不到空白带（表面太矮？）");
        }

        /// <summary>点是否落在任何一行的 Bounds 里。</summary>
        /// <param name="point">表面坐标。</param>
        /// <returns>是否落在某一行里。</returns>
        private bool InsideAnyRow(SKPoint point)
        {
            float offset = Grid.Viewport.ScrollOffset;
            for (int i = 0; i < Grid.Rows.Count; i++)
            {
                PropertyGridRowWidget? row = Grid.RowWidgetAt(i);
                if (row == null) continue;

                SKRect bounds = row.Bounds;
                SKRect surface = new SKRect(bounds.Left, bounds.Top - offset, bounds.Right, bounds.Bottom - offset);
                if (surface.Contains(point)) return true;
            }

            return false;
        }

        /// <inheritdoc />
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _surface.Dispose();
            Host.Dispose();
            Grid.Dispose();
        }
    }
}
