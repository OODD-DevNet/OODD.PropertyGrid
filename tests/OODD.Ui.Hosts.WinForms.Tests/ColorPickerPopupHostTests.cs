// 拾色器弹层在 WinForms 重量层上的命中验收（第二十二批）。
//
// 为什么单独有这一份：WinForms 是七腿里**唯一**开窗后仍走内核 PaintContent 的腿
// （WinFormsPopupForm.OnPaint 直接画 IPopupContent.PaintContent），所以它画出来的是
// 真彩色 8×3 网格，不是其余六腿那种 Hex 文本竖列表。画得对不等于点得对——
// 老 OnMouseDown 用「按 y 除行高算下标」那套竖直列表逻辑，对网格会把列丢掉、行也算错：
// 点第 5 格（纯红，row0 col5）会算成下标 1，挑到别的色。这就是「画了网格却点不中」的假功能。
//
// 修法：命中决策搬进 A 层 SelectPopupAt，网格内容交内核 SelectAt 做二维命中。
// 负对照：把网格分支摘掉（退回竖直下标）→ 红/蓝两条必 FAIL；竖直列表分支不动 → 下拉回归仍绿。

using System;
using System.Drawing;
using SkiaSharp;
using OODD.PropertyGrid.Samples;
using OODD.PropertyModel;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Editors;
using OODD.Ui.Layer;
using Xunit;

namespace OODD.Ui.Hosts.WinForms.Tests
{
    /// <summary>拾色器弹层重量层二维命中的宿主腿验收。</summary>
    public sealed class ColorPickerPopupHostTests
    {
        /// <summary>开层：点色块，返回弹层内容（断言它是二维网格）。</summary>
        private static IPopupContent OpenPalette(WinFormsHarness harness, ColorEditor editor)
        {
            SKRect swatch = harness.Grid.Viewport.MapToSurface(editor.SwatchBounds);
            harness.Host.PointerDown(swatch.MidX, swatch.MidY, PointerButton.Primary);
            Assert.True(harness.Host.Events.Popups.IsOpen, "点色块没开出弹层");
            IPopupContent? content = harness.Host.Events.Popups.Content;
            Assert.NotNull(content);
            Assert.IsAssignableFrom<IPopupGridContent>(content);
            return content!;
        }

        /// <summary>把第 index 格中心翻成窗口客户区逻辑坐标（原点对齐弹层左上角）。</summary>
        private static void CellLocal(ColorEditor editor, IPopupContent content, int index,
            out float lx, out float ly)
        {
            SKRect sb = content.SurfaceBounds;
            SKRect cell = editor.GetPaletteCellRect(index, sb);
            lx = cell.MidX - sb.Left;
            ly = cell.MidY - sb.Top;
        }

        [Fact]
        public void 重量层网格点第5格挑到纯红_列不能丢()
        {
            DeviceModel model = new DeviceModel();
            using WinFormsHarness harness = new WinFormsHarness(model);
            harness.Host.HeavyPopupProvider = _ => true;   // 真 WinForms 窗走重量层
            harness.Render();

            var editor = (ColorEditor)harness.Grid.GetEditor(PropertyPath.Root.AppendName("LampColor"))!;
            IPopupContent content = OpenPalette(harness, editor);

            CellLocal(editor, content, 5, out float lx, out float ly);
            Assert.True(harness.Host.SelectPopupAt(lx, ly));

            // 正对照：挑中的是第 5 格的红（255,0,0），Alpha 保留默认 255。
            // 负对照：退回「按 y 算行号」会挑到下标 1（row0 的列被丢掉），这三行必 FAIL。
            Assert.Equal(255, model.LampColor.R);
            Assert.Equal(0, model.LampColor.G);
            Assert.Equal(0, model.LampColor.B);
            Assert.Equal(255, model.LampColor.A);

            // 单选语义：挑完即收层。
            Assert.False(harness.Host.Events.Popups.IsOpen);
        }

        [Fact]
        public void 重量层网格点第15格挑到纯蓝_行不能错()
        {
            DeviceModel model = new DeviceModel();
            using WinFormsHarness harness = new WinFormsHarness(model);
            harness.Host.HeavyPopupProvider = _ => true;
            harness.Render();

            var editor = (ColorEditor)harness.Grid.GetEditor(PropertyPath.Root.AppendName("LampColor"))!;
            IPopupContent content = OpenPalette(harness, editor);

            // 第 15 格在 row1 col7：行、列都非零，竖直下标逻辑两维都会算错。
            CellLocal(editor, content, 15, out float lx, out float ly);
            Assert.True(harness.Host.SelectPopupAt(lx, ly));

            // 正对照：纯蓝（0,0,255）。负对照：竖直下标会挑到 row0 的某格，必 FAIL。
            Assert.Equal(0, model.LampColor.R);
            Assert.Equal(0, model.LampColor.G);
            Assert.Equal(255, model.LampColor.B);
            Assert.False(harness.Host.Events.Popups.IsOpen);
        }

        [Fact]
        public void 竖直列表分支不受影响_下拉经SelectPopupAt仍选完即收()
        {
            DeviceModel model = new DeviceModel();
            using WinFormsHarness harness = new WinFormsHarness(model);
            harness.Host.HeavyPopupProvider = _ => true;
            harness.Render();

            int rowIndex = harness.RowIndexOfValueType(typeof(RunMode));
            Assert.True(rowIndex >= 0, "样例模型里没有枚举属性行");
            harness.ClickValueCell(rowIndex);
            Assert.True(harness.Host.Events.Popups.IsOpen);

            IPopupContent? content = harness.Host.Events.Popups.Content;
            Assert.NotNull(content);
            Assert.False(content is IPopupGridContent, "下拉不是网格内容");

            // 点第 1 行（Manual）：窗口客户区逻辑 Y = (1 + 0.5) × 行高。
            float ly = 1.5f * content!.ItemHeight;
            Assert.True(harness.Host.SelectPopupAt(0f, ly));

            // 正对照：竖直列表分支照旧选完即收、写回模型。
            Assert.Equal(RunMode.Manual, model.Mode);
            Assert.False(harness.Host.Events.Popups.IsOpen);
        }
    }
}