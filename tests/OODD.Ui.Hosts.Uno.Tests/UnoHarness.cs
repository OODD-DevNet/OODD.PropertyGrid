// Uno 宿主腿的公共装置：离屏表面 + 纯逻辑宿主（A 层）+ 宿主出口取证。
//
// 三条纪律（与仓库里另外几条腿一致，见 tests/OODD.Ui.Hosts.Wpf.Tests/WpfHarness.cs
// 与 tests/OODD.Ui.Hosts.WinForms.Tests/）：
//   1. 期望值现场量取：区域、行下标、编辑器实例、矩形高度都在断言当下从被测对象上读，
//      不写死记忆里的数字；
//   2. 零结果断言必须配正对照：只说"这里没有墨"，整个渲染停了也会通过；
//      所以每条"没有"的断言旁边都有一条"有"，最好落在同一块表面上；
//   3. 非白阈值不得高于 247——抗锯齿边缘会差一两个通道，阈值再高就把浅底色当成墨。
//
// 这套装置**不需要窗口、不需要 Uno 运行时、不起调度器、不进消息循环**：
// 它只碰 A 层（OODD.Ui.Hosts.Uno.Core，netstandard2.0）与内核，
// SkiaSharp 的离屏 SKSurface 走纯 CPU 光栅化。
//
// B 层（UnoPropertyGridControl）里能被无头验的只有那几张**无状态翻译表**
// （UnoKeyMap：VirtualKey → KeyAction / 正文 / PointerButton）。
// 它们不碰 Uno 运行时，所以本进程引用 B 层程序集只为取这几张表；
// 控件本体（SKXamlCanvas / Popup / 代理 TextBox / DispatcherTimer）
// 要真窗口才能跑，本工程**不**假装测到了它们——那部分只能上机核对。

using System;
using System.Collections.Generic;
using SkiaSharp;
using OODD.PropertyGrid;
using OODD.PropertyGrid.Samples;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Editors;

namespace OODD.Ui.Hosts.Uno.Tests
{
    /// <summary>Uno 腿的无头测试台（A 层 + 离屏表面）。</summary>
    internal sealed class UnoHarness : IDisposable
    {
        /// <summary>非白阈值上限。抗锯齿边缘会差一两个通道，247 足够严。</summary>
        public const int InkThreshold = 247;

        /// <summary>表面宽（设备像素）。</summary>
        public const int SurfaceWidth = 420;

        /// <summary>
        /// 表面高（设备像素）。
        /// 取 600 是有意的：默认行高 24px，行内容只有三百多像素高，
        /// 留出末行之下的一整条空白带——空白带是"点空白不选中任何行"那条反证的落点。
        /// </summary>
        public const int SurfaceHeight = 600;

        private readonly SKSurface _surface;
        private readonly int _width;
        private readonly int _height;
        private bool _disposed;

        /// <summary>构造测试台。</summary>
        /// <param name="root">被描述的根对象。</param>
        /// <param name="width">表面宽（设备像素）。</param>
        /// <param name="height">表面高（设备像素）。</param>
        public UnoHarness(object root, int width = SurfaceWidth, int height = SurfaceHeight)
        {
            _width = width;
            _height = height;

            Grid = new PropertyGridWidget(root);
            Host = new UnoPropertyGridHost(Grid);

            // SKSurface（SkiaSharp 3.119.4）不暴露 Width/Height，尺寸只能自己记账；
            // 记的就是下面建表面用的那一对数。
            _surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul))
                       ?? throw new InvalidOperationException("SKSurface.Create 失败");

            // 先铺一层白底：不铺的话离屏表面的初始像素是全零的透明黑，
            // 按"任一通道 <= 247 就算墨"的判据，全零也算墨——
            // "没画就没有墨"那条反证就会变成永远通不过的假断言。
            _surface.Canvas.Clear(SKColors.White);
            _surface.Flush();

            Clipboard = new FakeClipboard();
            Host.ClipboardGet = Clipboard.Read;
            Host.ClipboardSet = Clipboard.Write;

            Host.InvalidateRequested += rect =>
            {
                InvalidateCount++;
                LastDirty = rect;
            };

            // 与上面那条分开数：InvalidateRequested 是**帧尾报告脏区**，只有真的开始画一帧才走到；
            // RepaintRequested 是内核"请宿主排一次绘制"的那一踢，无头环境里画不出帧，
            // 但"提交之后有没有领到一帧"这件事只有在这一条上才判得出来。
            Host.RepaintRequested += () => RepaintKickCount++;
            Host.CursorRequested += cursor => Cursors.Add(cursor);
            Host.PopupRequested += request => PopupRequests.Add(request);
            Host.PopupClosedRequested += () => PopupClosedCount++;
            Host.CompositionStateChanged += flag => CompositionStates.Add(flag);
            Host.CaretRectRequested += rect => CaretRects.Add(rect);
        }

        /// <summary>A 层（纯逻辑层）宿主。</summary>
        public UnoPropertyGridHost Host { get; }

        /// <summary>被测的属性网格。</summary>
        public PropertyGridWidget Grid { get; }

        /// <summary>假剪贴板（宿主出口接的就是它）。</summary>
        public FakeClipboard Clipboard { get; }

        /// <summary>A 层广播过的插入符设备矩形（生产者是内核）。</summary>
        public List<SKRect> CaretRects { get; } = new List<SKRect>();

        /// <summary>A 层广播过的弹层请求。</summary>
        public List<PopupRequest> PopupRequests { get; } = new List<PopupRequest>();

        /// <summary>组合态变化序列。</summary>
        public List<bool> CompositionStates { get; } = new List<bool>();

        /// <summary>内核要求过的光标序列。</summary>
        public List<UiCursor> Cursors { get; } = new List<UiCursor>();

        /// <summary>内核要求重绘的次数。</summary>
        public int InvalidateCount { get; private set; }

        /// <summary>内核"请宿主排一次绘制"那一踢的次数（合并后一帧只有一踢）。</summary>
        public int RepaintKickCount { get; private set; }

        /// <summary>内核最后一次给出的设备像素脏区。</summary>
        public SKRectI LastDirty { get; private set; }

        /// <summary>内核要求收弹层的次数。</summary>
        public int PopupClosedCount { get; private set; }

        /// <summary>表面宽（设备像素）。</summary>
        public int Width
        {
            get { return _width; }
        }

        /// <summary>表面高（设备像素）。</summary>
        public int Height
        {
            get { return _height; }
        }

        /// <summary>离屏画布。</summary>
        public SKCanvas Canvas
        {
            get { return _surface.Canvas; }
        }

        /// <summary>本帧的缩放系数（设备像素 / 逻辑单位）。</summary>
        public float Scale { get; private set; } = 1f;

        /// <summary>画一帧。</summary>
        /// <param name="scale">设备像素 / 逻辑单位。</param>
        public void Render(float scale = 1f)
        {
            Scale = scale;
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
        public static int CountInk(SKPixmap pixmap, SKRectI rect)        {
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

        /// <summary>
        /// 墨的**外接矩形**（设备像素）。判据与 <see cref="Ink"/> 完全一致，
        /// 只是把"有多少墨"换成"墨铺到哪儿"——缩放口径只能看后者。
        /// </summary>
        /// <remarks>
        /// 没有墨时返回 <see cref="SKRectI.Empty"/>（调用方必须先断言它非空，
        /// 否则"空矩形也满足 2 倍关系"会变成一条永远不会失败的断言）。
        /// </remarks>
        /// <param name="region">搜索区域（设备像素）；null 表示整面。</param>
        /// <returns>墨的外接矩形。</returns>
        public SKRectI InkBounds(SKRectI? region = null)
        {
            SKPixmap pixmap = Pixels();
            SKRectI area = region ?? new SKRectI(0, 0, pixmap.Width, pixmap.Height);
            int left = Math.Max(0, area.Left);
            int top = Math.Max(0, area.Top);
            int right = Math.Min(pixmap.Width, area.Right);
            int bottom = Math.Min(pixmap.Height, area.Bottom);

            int minX = int.MaxValue;
            int minY = int.MaxValue;
            int maxX = -1;
            int maxY = -1;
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

            if (maxX < minX || maxY < minY) return SKRectI.Empty;
            return new SKRectI(minX, minY, maxX + 1, maxY + 1);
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

        /// <summary>某一行的标签格在**表面坐标**上的矩形（设备像素，scale=1 时与像素一一对应）。</summary>
        /// <param name="rowIndex">行下标。</param>
        /// <returns>标签格矩形。</returns>
        public SKRectI LabelRect(int rowIndex)
        {
            return ToSurfaceRect(Row(rowIndex).Label.Bounds);
        }

        /// <summary>某一行的值格（编辑器）在**表面坐标**上的矩形。</summary>
        /// <param name="rowIndex">行下标。</param>
        /// <returns>值格矩形。</returns>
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
                (int)Math.Round(surface.Left),
                (int)Math.Round(surface.Top),
                (int)Math.Round(surface.Right),
                (int)Math.Round(surface.Bottom));
        }

        /// <summary>找出值类型是指定类型的那一行（枚举行 / 布尔行）。</summary>
        /// <param name="valueType">值类型。</param>
        /// <returns>行下标；找不到时 -1。</returns>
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
        /// 找一行"能打字并且真能写回"的文本格：值当前等于 <paramref name="expectedValue"/>，
        /// 已物化，且有非只读的 <see cref="TextEditor"/>。
        /// </summary>
        /// <remarks>
        /// 用"当前值等于模型的某个属性值"来定位，而不是用行号或显示名——
        /// 行序受分类/分组/展开状态影响，写死行号就是写死一份会漂的记忆。
        /// </remarks>
        /// <param name="expectedValue">这一格当前显示的值。</param>
        /// <returns>行下标；找不到时 -1。</returns>
        public int RowIndexOfEditableValue(string expectedValue)
        {
            for (int i = 0; i < Grid.Rows.Count; i++)
            {
                if ((Grid.Rows[i].Value as string) != expectedValue) continue;

                PropertyGridRowWidget? row = Grid.RowWidgetAt(i);
                var editor = row?.Editor as TextEditor;
                if (editor == null || editor.IsReadOnly) continue;
                return i;
            }

            return -1;
        }

        /// <summary>
        /// 找一个"普通行"：已物化、没有展开箭头、有编辑器。
        /// </summary>
        /// <remarks>
        /// 展开箭头画在标签格最左边，点到它会变成展开/折叠而不是选中，
        /// 所以"点标签列选中行"那条断言必须挑一个没有箭头的行。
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

        /// <summary>点进某一行值格的中间（让它的编辑器进入编辑态）。</summary>
        /// <param name="rowIndex">行下标。</param>
        /// <returns>点击处（表面逻辑坐标）。</returns>
        public SKPoint ClickValueCell(int rowIndex)
        {
            SKRectI value = ValueRect(rowIndex);
            float x = value.Left + 6f;
            float y = value.Top + value.Height * 0.5f;
            Host.PointerDown(x, y, PointerButton.Primary);
            Host.PointerUp(x, y);
            return new SKPoint(x, y);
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
            for (int i = 0; i < Grid.Rows.Count; i++)
            {
                PropertyGridRowWidget? row = Grid.RowWidgetAt(i);
                if (row == null) continue;
                if (Grid.Viewport.MapToSurface(row.Bounds).Contains(point)) return true;
            }

            return false;
        }

        /// <inheritdoc />
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _surface.Dispose();
            Host.DisposeGrid();
            Host.Dispose();
        }
    }

    /// <summary>
    /// 假剪贴板。宿主出口接的是它，所以剪贴板往返可以在无头下取证，
    /// 不去碰真实的系统剪贴板（那既不可靠也会污染开发机，B 层那份是 win32 真剪贴板）。
    /// </summary>
    internal sealed class FakeClipboard
    {
        private string _text = string.Empty;

        /// <summary>读次数。</summary>
        public int ReadCount { get; private set; }

        /// <summary>写次数。</summary>
        public int WriteCount { get; private set; }

        /// <summary>当前内容。</summary>
        public string Text
        {
            get { return _text; }
        }

        /// <summary>读。</summary>
        /// <returns>剪贴板文本。</returns>
        public string Read()
        {
            ReadCount++;
            return _text;
        }

        /// <summary>写。</summary>
        /// <param name="text">文本。</param>
        public void Write(string text)
        {
            WriteCount++;
            _text = text ?? string.Empty;
        }
    }
}
