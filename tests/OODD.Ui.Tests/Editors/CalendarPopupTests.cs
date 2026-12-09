// 日历弹层的验收（内核层）。
//
// DateTimeEditor 的解析/步进早就内置，但一直没有日历 UI 把"挑一天"送到用户手上——
// 按本仓「只有几何没有消费者的 API 算假功能」的口径，这组用例钉的是
// 「弹层真的开得起来、点得中、挑得动、翻得了月、收得掉」，每条都配负对照：
//   · 二维命中 → 点中日格挑日写回（保留时分秒）；点月外空格不选中。
//   · 翻月 → 箭头命中改月、不收层、经 ContentChanged 通知宿主重绘（WinForms 独立窗靠它）。
//   · 轻量层网格与重量层日期列表 → 两条路挑同一份日子，都落到 PickDay。
//   · 脏值闸门 → 挑当前日子不发事件，但点中了一格仍要收层（命中与值变是两件事）。
//   · DateTimeOffset → 挑日保留偏移，不被换成本机时区。
//   · 只读格 → 不开层、挑不动。
//
// 命中几何与绘制共用 GetCalendarCellRect / 箭头矩形：画出来的格与点得中的格必须同源，
// 否则「看得见点不中」——这条由「点格心挑得动」与「点月外空格挑不动」一对判据守住。

using System;
using System.Collections.Generic;
using SkiaSharp;
using Xunit;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Editors;
using OODD.Ui.Input;
using OODD.Ui.Layer;
using OODD.Ui.Tests.Input;

namespace OODD.Ui.Tests.Editors
{
    /// <summary>日历弹层的验收用例。</summary>
    public class CalendarPopupTests
    {
        private static TestScene NewScene(out DateTimeEditor editor, string initial)
        {
            TestScene scene = new TestScene(new LegTestHost());
            editor = new DateTimeEditor("日期", initial);
            scene.Stack.AddAt(editor, new SKRect(0f, 0f, 220f, 20f));
            scene.Layout();
            editor.PopupService = scene.Handler.Popups;
            return scene;
        }

        /// <summary>当月第 day 天落在第几号日格（周从周日起，与内核 CellDate 同一口径，现场算不凭记忆）。</summary>
        private static int CellIndexOfDay(int year, int month, int day)
        {
            int leading = (int)new DateTime(year, month, 1).DayOfWeek;
            return leading + (day - 1);
        }

        private static SKPoint CellCenter(DateTimeEditor editor, IPopupContent content, int index)
        {
            SKRect cell = editor.GetCalendarCellRect(index, content.SurfaceBounds);
            return new SKPoint(cell.MidX, cell.MidY);
        }

        [Fact]
        public void 点日历按钮打开弹层_内容是二维网格()
        {
            using TestScene scene = NewScene(out DateTimeEditor editor, "2026-11-03 14:30:45");

            SKRect button = editor.CalendarButtonBounds;
            Assert.True(button.Width > 0f, "取证前提：按钮几何可得");

            Assert.True(editor.OnPointerDown(new PointerPoint(button.MidX, button.MidY, 96d)));
            Assert.True(editor.IsPopupOpen);
            Assert.True(scene.Handler.Popups.IsOpen);

            IPopupContent? content = scene.Handler.Popups.Content;
            Assert.NotNull(content);
            // 负对照：若内容不是网格契约，管理器会退回竖直列表命中，二维挑日就废了。
            Assert.IsAssignableFrom<IPopupGridContent>(content);
            Assert.IsAssignableFrom<IPopupMutableContent>(content);
            Assert.Equal(30, content!.Items.Count);   // 2026-11 有 30 天
            Assert.Equal("2026-11-01", content.Items[0]);
        }

        [Fact]
        public void 点日历按钮不进文本编辑态_点正文才进()
        {
            using TestScene scene = NewScene(out DateTimeEditor editor, "2026-11-03 14:30:45");

            SKRect button = editor.CalendarButtonBounds;
            editor.OnPointerDown(new PointerPoint(button.MidX, button.MidY, 96d));
            Assert.False(editor.IsEditing);

            // 正对照：点正文区确实进编辑态——上面的沉默不是输入坏了。
            using TestScene scene2 = NewScene(out DateTimeEditor editor2, "2026-11-03 14:30:45");
            editor2.OnPointerDown(new PointerPoint(80f, 10f, 96d));
            Assert.True(editor2.IsEditing);
        }

        [Fact]
        public void 二维命中点中日格_挑日写回保留时分秒并收层()
        {
            using TestScene scene = NewScene(out DateTimeEditor editor, "2026-11-03 14:30:45");
            List<object?> events = new List<object?>();
            editor.ValueChanged += v => events.Add(v);

            Assert.True(editor.OpenPopup());
            IPopupContent content = scene.Handler.Popups.Content!;

            // 点 11 月 10 日格心：管理器委托网格契约二维命中 → PickDay。
            // 负对照：摘掉管理器的网格委托，SelectAt 会按 y 算行号，点不中这一格。
            int index = CellIndexOfDay(2026, 11, 10);
            Assert.True(scene.Handler.Popups.SelectAt(CellCenter(editor, content, index)));

            // 日子改了，时分秒原样保留——日历不该把时刻抹成零点。
            Assert.Equal(new DateTime(2026, 11, 10, 14, 30, 45), editor.CurrentDateTime);
            Assert.Single(events);
            Assert.False(scene.Handler.Popups.IsOpen);
            Assert.False(editor.IsPopupOpen);
        }

        [Fact]
        public void 点月外空格不选中_弹层留着()
        {
            using TestScene scene = NewScene(out DateTimeEditor editor, "2026-11-03 14:30:45");
            Assert.True(editor.OpenPopup());
            IPopupContent content = scene.Handler.Popups.Content!;

            // 11 月 30 天，六周 42 格 → 第 41 号必是月外 trailing 空格（现场算：42-leading>30）。
            SKPoint blank = CellCenter(editor, content, 41);
            Assert.False(scene.Handler.Popups.SelectAt(blank));
            Assert.True(scene.Handler.Popups.IsOpen);
            Assert.Equal(new DateTime(2026, 11, 3, 14, 30, 45), editor.CurrentDateTime);
        }

        [Fact]
        public void 翻月箭头命中_改月不收层_通知ContentChanged()
        {
            using TestScene scene = NewScene(out DateTimeEditor editor, "2026-11-03 14:30:45");
            int changed = 0;
            scene.Handler.Popups.ContentChanged += () => changed++;

            Assert.True(editor.OpenPopup());
            IPopupContent content = scene.Handler.Popups.Content!;
            Assert.Equal("2026-11-01", content.Items[0]);

            // 点下一月箭头：翻月、不收层、通知宿主重绘。
            // 负对照：若 SelectAtPoint 对箭头返回 true，管理器会 Close，弹层就翻了月也关了。
            SKRect next = editor.GetCalendarNextArrowRect(content.SurfaceBounds);
            Assert.False(scene.Handler.Popups.SelectAt(new SKPoint(next.MidX, next.MidY)));
            Assert.True(scene.Handler.Popups.IsOpen);
            Assert.Equal("2026-12-01", content.Items[0]);
            Assert.True(changed >= 1, "翻月必须经 ContentChanged 通知宿主重绘");

            // 点上一月箭头翻回来。
            SKRect prev = editor.GetCalendarPrevArrowRect(content.SurfaceBounds);
            Assert.False(scene.Handler.Popups.SelectAt(new SKPoint(prev.MidX, prev.MidY)));
            Assert.True(scene.Handler.Popups.IsOpen);
            Assert.Equal("2026-11-01", content.Items[0]);
        }

        [Fact]
        public void 重量层路径SelectItem挑同一份日子()
        {
            using TestScene scene = NewScene(out DateTimeEditor editor, "2026-11-03 14:30:45");
            Assert.True(editor.OpenPopup());
            IPopupContent content = scene.Handler.Popups.Content!;

            // 宿主重量层点选回报下标走 SelectItem：第 9 项＝当月 10 日，与轻量层挑同一天。
            Assert.True(content.SelectItem(9));
            Assert.Equal(new DateTime(2026, 11, 10, 14, 30, 45), editor.CurrentDateTime);
        }

        [Fact]
        public void 挑当前日子不发事件_但点中一格仍收层()
        {
            using TestScene scene = NewScene(out DateTimeEditor editor, "2026-11-03 14:30:45");
            List<object?> events = new List<object?>();
            editor.ValueChanged += v => events.Add(v);

            Assert.True(editor.OpenPopup());
            IPopupContent content = scene.Handler.Popups.Content!;

            int index = CellIndexOfDay(2026, 11, 3);
            Assert.True(scene.Handler.Popups.SelectAt(CellCenter(editor, content, index)));
            Assert.Empty(events);
            Assert.False(scene.Handler.Popups.IsOpen);
        }

        [Fact]
        public void DateTimeOffset挑日保留偏移与时分秒()
        {
            using TestScene scene = NewScene(out DateTimeEditor editor, "2026-11-03 14:30:45 +08:00");
            editor.IsOffset = true;
            editor.Format = "yyyy-MM-dd HH:mm:ss zzz";

            Assert.True(editor.OpenPopup());
            IPopupContent content = scene.Handler.Popups.Content!;

            int index = CellIndexOfDay(2026, 11, 10);
            Assert.True(scene.Handler.Popups.SelectAt(CellCenter(editor, content, index)));

            DateTimeOffset? value = editor.CurrentDateTimeOffset;
            Assert.NotNull(value);
            // 偏移必须仍是 +08:00，不被换成本机时区；时分秒保留。
            Assert.Equal(TimeSpan.FromHours(8), value!.Value.Offset);
            Assert.Equal(new DateTimeOffset(2026, 11, 10, 14, 30, 45, TimeSpan.FromHours(8)), value.Value);
        }

        [Fact]
        public void 收层复位IsPopupOpen()
        {
            using TestScene scene = NewScene(out DateTimeEditor editor, "2026-11-03 14:30:45");
            Assert.True(editor.OpenPopup());
            Assert.True(editor.IsPopupOpen);

            scene.Handler.Popups.Close();
            Assert.False(editor.IsPopupOpen);
        }

        [Fact]
        public void 只读格不开层也挑不动()
        {
            using TestScene scene = NewScene(out DateTimeEditor editor, "2026-11-03 14:30:45");
            editor.IsReadOnly = true;

            Assert.False(editor.OpenPopup());
            Assert.False(editor.IsPopupOpen);
            Assert.False(scene.Handler.Popups.IsOpen);

            SKRect button = editor.CalendarButtonBounds;
            editor.OnPointerDown(new PointerPoint(button.MidX, button.MidY, 96d));
            Assert.False(scene.Handler.Popups.IsOpen);
        }

        [Fact]
        public void 没有弹层服务时点按钮不开层()
        {
            using TestScene scene = NewScene(out DateTimeEditor editor, "2026-11-03 14:30:45");
            editor.PopupService = null;

            Assert.False(editor.OpenPopup());
            Assert.False(editor.IsPopupOpen);
        }

        [Fact]
        public void 日历几何_高度与格矩形同源()
        {
            using TestScene scene = NewScene(out DateTimeEditor editor, "2026-11-03 14:30:45");
            Assert.True(editor.OpenPopup());
            IPopupContent content = scene.Handler.Popups.Content!;

            // 42 格最后一格的底边不该超出弹层内容底边。
            SKRect box = content.ContentBounds;
            SKRect last = editor.GetCalendarCellRect(41, box);
            Assert.True(last.Bottom <= box.Bottom + 0.5f,
                "最后一格底边 " + last.Bottom.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
                + " 超出弹层底边 " + box.Bottom.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
            Assert.True(last.Right <= box.Right + 0.5f);

            // 格宽为正、行列递增：第 1 格在第 0 格右边，第 7 格在第 0 格下一行。
            SKRect c0 = editor.GetCalendarCellRect(0, box);
            SKRect c1 = editor.GetCalendarCellRect(1, box);
            SKRect c7 = editor.GetCalendarCellRect(7, box);
            Assert.True(c0.Width > 0f);
            Assert.True(c1.Left > c0.Right);
            Assert.True(c7.Top > c0.Bottom);
            Assert.True(Math.Abs(c0.Left - c7.Left) < 0.01f);

            // 高度公式与内容矩形一致（同源）。
            Assert.True(Math.Abs(editor.GetCalendarHeight(box.Width) - box.Height) < 0.01f);
        }
    }
}