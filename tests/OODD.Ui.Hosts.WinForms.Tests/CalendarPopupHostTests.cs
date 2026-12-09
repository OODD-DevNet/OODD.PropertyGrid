// 日历弹层在 WinForms 重量层上的命中验收（第二十三批）。
//
// WinForms 是七腿里唯一开窗后仍走内核 PaintContent 的腿（WinFormsPopupForm.OnPaint
// 直接画 IPopupContent.PaintContent），所以它画出来的是真月视图网格，不是其余六腿
// 那种当月日期文本竖列表。画得对不等于点得对——命中决策在 A 层 SelectPopupAt，
// 网格内容交内核 SelectAt 做二维命中（与拾色器同一条修法，见交接文档 0.25/0.26）。
//
// 这一份钉的是日历特有的两件事：
//   · 点日格挑日写回（保留时分秒与 DateTimeOffset 偏移），点箭头翻月不收层；
//   · 翻月必须经 ContentChanged 通知独立窗 Invalidate——否则窗上停在旧月份是假信息。
// 负对照：把网格分支摘掉（退回竖直下标）→ 挑日两条必 FAIL；箭头返回 true → 翻月收层那条必 FAIL。

using System;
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
    /// <summary>日历弹层重量层二维命中的宿主腿验收。</summary>
    public sealed class CalendarPopupHostTests
    {
        private static int CellIndexOfDay(int year, int month, int day)
        {
            int leading = (int)new DateTime(year, month, 1).DayOfWeek;
            return leading + (day - 1);
        }

        /// <summary>开层：点日历按钮，返回弹层内容（断言它是二维网格）。</summary>
        private static IPopupContent OpenCalendar(WinFormsHarness harness, DateTimeEditor editor)
        {
            SKRect button = harness.Grid.Viewport.MapToSurface(editor.CalendarButtonBounds);
            harness.Host.PointerDown(button.MidX, button.MidY, PointerButton.Primary);
            Assert.True(harness.Host.Events.Popups.IsOpen, "点日历按钮没开出弹层");
            IPopupContent? content = harness.Host.Events.Popups.Content;
            Assert.NotNull(content);
            Assert.IsAssignableFrom<IPopupGridContent>(content);
            return content!;
        }

        /// <summary>把第 index 日格中心翻成窗口客户区逻辑坐标（原点对齐弹层左上角）。</summary>
        private static void CellLocal(DateTimeEditor editor, IPopupContent content, int index,
            out float lx, out float ly)
        {
            SKRect sb = content.SurfaceBounds;
            SKRect cell = editor.GetCalendarCellRect(index, sb);
            lx = cell.MidX - sb.Left;
            ly = cell.MidY - sb.Top;
        }

        [Fact]
        public void 重量层日历点日格挑日写回_列不能丢行不能错()
        {
            DeviceModel model = new DeviceModel();
            using WinFormsHarness harness = new WinFormsHarness(model);
            harness.Host.HeavyPopupProvider = _ => true;
            harness.Render();

            var editor = (DateTimeEditor)harness.Grid.GetEditor(PropertyPath.Root.AppendName("ManufacturedOn"))!;
            IPopupContent content = OpenCalendar(harness, editor);

            // 2024-03-10：leading+9，行列都非零，竖直下标逻辑两维都会算错。
            int index = CellIndexOfDay(2024, 3, 10);
            CellLocal(editor, content, index, out float lx, out float ly);
            Assert.True(harness.Host.SelectPopupAt(lx, ly));

            // 正对照：挑中的是 3 月 10 日。负对照：退回「按 y 算行号」会挑到别的日子，必 FAIL。
            Assert.Equal(new DateTime(2024, 3, 10), model.ManufacturedOn);
            Assert.False(harness.Host.Events.Popups.IsOpen);
        }

        [Fact]
        public void 重量层日历DateTimeOffset挑日保留偏移与时分秒()
        {
            DeviceModel model = new DeviceModel();
            using WinFormsHarness harness = new WinFormsHarness(model);
            harness.Host.HeavyPopupProvider = _ => true;
            harness.Render();

            var editor = (DateTimeEditor)harness.Grid.GetEditor(PropertyPath.Root.AppendName("LastServiceAt"))!;
            Assert.True(editor.IsOffset, "取证前提：DateTimeOffset 属性接成带偏移编辑器");
            IPopupContent content = OpenCalendar(harness, editor);

            int index = CellIndexOfDay(2024, 3, 10);
            CellLocal(editor, content, index, out float lx, out float ly);
            Assert.True(harness.Host.SelectPopupAt(lx, ly));

            // 负对照：偏移仍 +08:00、时分秒仍 08:00:00。"挑日抹时刻/换偏移"必 FAIL。
            Assert.Equal(new DateTimeOffset(2024, 3, 10, 8, 0, 0, TimeSpan.FromHours(8)), model.LastServiceAt);
            Assert.False(harness.Host.Events.Popups.IsOpen);
        }

        [Fact]
        public void 重量层日历翻月箭头改月不收层_通知ContentChanged()
        {
            DeviceModel model = new DeviceModel();
            using WinFormsHarness harness = new WinFormsHarness(model);
            harness.Host.HeavyPopupProvider = _ => true;
            harness.Render();

            int changed = 0;
            harness.Host.Events.Popups.ContentChanged += () => changed++;

            var editor = (DateTimeEditor)harness.Grid.GetEditor(PropertyPath.Root.AppendName("ManufacturedOn"))!;
            IPopupContent content = OpenCalendar(harness, editor);
            Assert.Equal("2024-03-01", content.Items[0]);

            SKRect sb = content.SurfaceBounds;
            SKRect next = editor.GetCalendarNextArrowRect(sb);
            // 箭头命中返回 false（翻月不收层）。负对照：若返回 true，SelectPopupAt 会收层，必 FAIL。
            Assert.False(harness.Host.SelectPopupAt(next.MidX - sb.Left, next.MidY - sb.Top));
            Assert.True(harness.Host.Events.Popups.IsOpen, "翻月不该收层");
            Assert.Equal("2024-04-01", content.Items[0]);
            Assert.True(changed >= 1, "翻月必须经 ContentChanged 通知独立窗重绘");
        }

        [Fact]
        public void 重量层日历Items降级路径SelectItem挑同一份日子()
        {
            DeviceModel model = new DeviceModel();
            using WinFormsHarness harness = new WinFormsHarness(model);
            harness.Host.HeavyPopupProvider = _ => true;
            harness.Render();

            var editor = (DateTimeEditor)harness.Grid.GetEditor(PropertyPath.Root.AppendName("ManufacturedOn"))!;
            IPopupContent content = OpenCalendar(harness, editor);

            // 六腿按 Items（当月日期文本）画竖直列表，点选回报下标走 SelectItem：第 9 项＝10 日。
            Assert.Equal("2024-03-10", content.Items[9]);
            Assert.True(content.SelectItem(9));
            Assert.Equal(new DateTime(2024, 3, 10), model.ManufacturedOn);
        }
    }
}