// MAUI 腿的无头装置：离屏表面、像素取证、行定位、输入法代理假实现。
//
// 三条纪律贯穿本腿全部用例：
//   1. 期望值现场量取：行下标、行矩形、标签列宽都在断言当下从被测对象上读，
//      不写死记忆里的数字，也不写死屏幕坐标。
//   2. 零结果断言必须配正对照：说"这里没有墨"的地方，同一块表面上必须另有一条"这里有墨"。
//   3. 区域一律由**控件自己的布局**推出来（行 Bounds / 标签 Bounds / 编辑器 Bounds），
//      坐标系换算只做一次：内容坐标 − 滚动偏移 = 表面坐标；表面坐标 × scale = 设备像素。

using System;
using System.Collections.Generic;
using SkiaSharp;
using OODD.PropertyGrid;
using OODD.PropertyModel;
using OODD.Ui;
using OODD.Ui.Core;
using Xunit;

namespace OODD.Ui.Hosts.Maui.Tests
{
    /// <summary>离屏表面 + 纯逻辑层宿主的测试台。</summary>
    public sealed class MauiHostFixture : IDisposable
    {
        private readonly SKSurface _surface;
        private bool _disposed;

        /// <summary>构造测试台。</summary>
        /// <param name="model">被描述的对象。</param>
        /// <param name="deviceWidth">表面设备像素宽。</param>
        /// <param name="deviceHeight">表面设备像素高。</param>
        /// <param name="scale">设备像素 / 逻辑单位。</param>
        public MauiHostFixture(object model, int deviceWidth = 480, int deviceHeight = 640, float scale = 1f)
        {
            DeviceWidth = deviceWidth;
            DeviceHeight = deviceHeight;
            Scale = scale;
            _surface = SKSurface.Create(new SKImageInfo(deviceWidth, deviceHeight, SKColorType.Bgra8888, SKAlphaType.Premul))
                       ?? throw new InvalidOperationException("SKSurface.Create 失败");
            Host = new MauiPropertyGridHost(model);
        }

        /// <summary>纯逻辑层宿主。</summary>
        public MauiPropertyGridHost Host { get; }

        /// <summary>属性网格本体。</summary>
        public PropertyGridWidget Grid
        {
            get { return Host.Grid; }
        }

        /// <summary>表面设备像素宽。</summary>
        public int DeviceWidth { get; }

        /// <summary>表面设备像素高。</summary>
        public int DeviceHeight { get; }

        /// <summary>设备像素 / 逻辑单位。</summary>
        public float Scale { get; }

        /// <summary>画一帧（走 A 层的 RenderTo）。</summary>
        public void Render()
        {
            Host.RenderTo(_surface.Canvas, DeviceWidth, DeviceHeight, Scale);
        }

        /// <summary>取像素视图（不复制）。</summary>
        public SKPixmap Pixels()
        {
            _surface.Flush();
            return _surface.PeekPixels() ?? throw new InvalidOperationException("取像素视图失败");
        }

        /// <summary>把表面刷成底色（等价于"绘制步骤关掉、只剩底色"）。</summary>
        public void ClearToBackground()
        {
            _surface.Canvas.Clear(UiTheme.Light().PanelColor);
            _surface.Flush();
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

    /// <summary>像素取证：数一块区域里的"墨"。</summary>
    public static class MauiPixels
    {
        /// <summary>
        /// 墨的判定阈值。任意一个通道 ≤ 该值就算墨；≥ 该值算底色。
        /// 247 是上限：抗锯齿边缘会差一两个通道，阈值再高就把浅色底当成了墨。
        /// </summary>
        public const int InkThreshold = 247;

        /// <summary>统计一块区域里的墨像素个数。</summary>
        /// <param name="pixmap">像素视图。</param>
        /// <param name="rect">区域（设备像素）。</param>
        /// <returns>墨像素个数。</returns>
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

        /// <summary>逻辑矩形 → 设备像素矩形（只乘一次 scale）。</summary>
        public static SKRectI ToDevice(SKRect logical, float scale)
        {
            float s = scale > 0f ? scale : 1f;
            return new SKRectI(
                (int)Math.Floor(logical.Left * s),
                (int)Math.Floor(logical.Top * s),
                (int)Math.Ceiling(logical.Right * s),
                (int)Math.Ceiling(logical.Bottom * s));
        }

        /// <summary>一块区域里所有墨像素的包围盒。没有墨时返回零矩形。</summary>
        /// <param name="pixmap">像素视图。</param>
        /// <param name="rect">区域（设备像素）。</param>
        /// <returns>墨的包围盒。</returns>
        public static SKRectI InkBounds(SKPixmap pixmap, SKRectI rect)
        {
            int minX = int.MaxValue;
            int minY = int.MaxValue;
            int maxX = int.MinValue;
            int maxY = int.MinValue;

            int left = Math.Max(0, rect.Left);
            int top = Math.Max(0, rect.Top);
            int right = Math.Min(pixmap.Width, rect.Right);
            int bottom = Math.Min(pixmap.Height, rect.Bottom);
            for (int y = top; y < bottom; y++)
            {
                for (int x = left; x < right; x++)
                {
                    SKColor c = pixmap.GetPixelColor(x, y);
                    if (c.Red > InkThreshold && c.Green > InkThreshold && c.Blue > InkThreshold) continue;
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }

            if (minX > maxX || minY > maxY) return new SKRectI(0, 0, 0, 0);
            return new SKRectI(minX, minY, maxX + 1, maxY + 1);
        }
    }

    /// <summary>
    /// 行定位：按属性名在投影里找行下标，再取那一行的行控件。
    /// 全部从被测对象上读，不写死行号。
    /// </summary>
    public static class MauiGridLocator
    {
        /// <summary>按属性名找行下标。找不到返回 -1。</summary>
        /// <param name="grid">属性网格。</param>
        /// <param name="propertyName">属性名（路径最后一段的名字段）。</param>
        /// <returns>投影里的行下标。</returns>
        public static int RowIndexOf(PropertyGridWidget grid, string propertyName)
        {
            IReadOnlyList<PropertyRow> rows = grid.Rows;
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

        /// <summary>取某一行的行控件。没物化出来就判失败。</summary>
        /// <param name="grid">属性网格。</param>
        /// <param name="propertyName">属性名。</param>
        /// <returns>行控件。</returns>
        public static PropertyGridRowWidget RequireRow(PropertyGridWidget grid, string propertyName)
        {
            int index = RowIndexOf(grid, propertyName);
            Assert.True(index >= 0, "投影里找不到属性行：" + propertyName);
            PropertyGridRowWidget? row = grid.RowWidgetAt(index);
            Assert.True(row != null, "行没有物化出来（虚拟化窗口之外？）：" + propertyName);
            return row!;
        }

        /// <summary>内容坐标 → 表面坐标（内容坐标减去滚动偏移）。</summary>
        /// <param name="grid">属性网格。</param>
        /// <param name="content">内容坐标矩形。</param>
        /// <returns>表面坐标矩形。</returns>
        public static SKRect ToSurface(PropertyGridWidget grid, SKRect content)
        {
            float offset = grid.ScrollOffset;
            return new SKRect(content.Left, content.Top - offset, content.Right, content.Bottom - offset);
        }

        /// <summary>取某一行的标签列矩形（表面坐标）。</summary>
        public static SKRect LabelColumn(PropertyGridWidget grid, string propertyName)
        {
            PropertyGridRowWidget row = RequireRow(grid, propertyName);
            return ToSurface(grid, row.Label.Bounds);
        }

        /// <summary>取某一行的值格矩形（表面坐标）。</summary>
        public static SKRect ValueCell(PropertyGridWidget grid, string propertyName)
        {
            PropertyGridRowWidget row = RequireRow(grid, propertyName);
            Assert.True(row.Editor != null, "这一行没有编辑器：" + propertyName);
            return ToSurface(grid, row.Editor!.Bounds);
        }
    }

    /// <summary>
    /// 输入法代理的假实现：记录每一次被适配层碰过的操作，
    /// 让"只挂平台层""点击穿透走平台层"这两条纪律变成可核对的运行期事实。
    /// </summary>
    public sealed class FakeImeProxy : IMauiImeProxy
    {
        private readonly List<string> _log = new List<string>();
        private string _text = string.Empty;
        private bool _hitTestVisible = true;

        /// <summary>被适配层碰过的操作序列（按发生顺序）。</summary>
        public IReadOnlyList<string> Log
        {
            get { return _log; }
        }

        /// <summary>代理当前文本。</summary>
        public string Text
        {
            get { return _text; }
            set
            {
                _text = value ?? string.Empty;
                _log.Add("text=" + _text);
            }
        }

        /// <summary>要求代理获得键盘焦点。假实现只记日志。</summary>
        public void Focus()
        {
            _log.Add("focus");
        }

        /// <summary>平台层的命中测试开关。</summary>
        public bool PlatformHitTestVisible
        {
            get { return _hitTestVisible; }
            set
            {
                _hitTestVisible = value;
                _log.Add("platform-hit-test=" + (value ? "true" : "false"));
            }
        }

        /// <summary>
        /// MAUI 层的 InputTransparent。真实适配层**写不了**它（契约里只读），
        /// 这里也保持只读：谁要是想写它，编译期就过不去。
        /// </summary>
        public bool InputTransparent
        {
            get { return false; }
        }

        /// <summary>平台层文本变化。</summary>
        public event Action? PlatformTextChanged;

        /// <summary>MAUI 层文本变化。</summary>
        public event Action? MauiLayerTextChanged;

        /// <summary>让平台层响一次（模拟 WinUI TextBox 的 TextChanged）。</summary>
        public void RaisePlatformTextChanged()
        {
            PlatformTextChanged?.Invoke();
        }

        /// <summary>让 MAUI 层响一次（模拟 EntryHandler 转发过来的 Entry.TextChanged）。</summary>
        public void RaiseMauiLayerTextChanged()
        {
            MauiLayerTextChanged?.Invoke();
        }

        /// <summary>模拟平台层被写入文本（不记日志：那是平台自己的动作，不是适配层的）。</summary>
        /// <param name="text">文本。</param>
        public void SetTextFromPlatform(string text)
        {
            _text = text ?? string.Empty;
        }

        /// <summary>日志里有没有某一类操作。</summary>
        /// <param name="needle">片段。</param>
        /// <returns>是否出现过。</returns>
        public bool Logged(string needle)
        {
            for (int i = 0; i < _log.Count; i++)
            {
                if (_log[i].IndexOf(needle, StringComparison.Ordinal) >= 0) return true;
            }

            return false;
        }
    }
}
