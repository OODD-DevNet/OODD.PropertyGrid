// 日历弹层的端到端验收：网格 → 会话 → 根对象。
//
// 内核腿（CalendarPopupTests）已经量过编辑器+管理器自己的机制，那一腿的 PopupService 是手挂的。
// 这一腿要量的是**网格自己接线**那条路：
//   · 点日历按钮 → 网格把 PopupService 挂上（PropagateEngine 每帧补发 + 按下时兜底）→ 弹层真的开；
//     接线断了的话 PopupService 恒 null，OpenPopup 直接返回 false，这一条必 FAIL。
//   · 弹层里挑一天 → 写回的是**根对象上的属性值**，不是编辑器的显示；时分秒与偏移原样保留。
//   · 只读格 → 网格按描述符把 IsReadOnly/IsEnabled 摆上，点按钮不开层。
//
// 坐标口径：内容坐标 − ScrollOffset ＝ 表面坐标。本腿用 height:900 的高网格，
// 日历模型那几行全装得下、ScrollOffset 恒 0，表面坐标与内容坐标重合，
// 按钮中心与日格矩形都直接从编辑器/弹层内容上量，不写死记忆里的数字。

using System;
using System.ComponentModel;
using SkiaSharp;
using OODD.PropertyModel;
using OODD.Ui;
using OODD.Ui.Editors;
using OODD.Ui.Layer;
using Xunit;

namespace OODD.PropertyGrid.Tests
{
    /// <summary>日历弹层的端到端验收用例。</summary>
    public sealed class CalendarPopupIntegrationTests
    {
        private static PropertyPath PathOf(string name)
        {
            return PropertyPath.Root.AppendName(name);
        }

        private static DateTimeEditor EditorOf(GridHarness harness, string name)
        {
            var editor = harness.Grid.GetEditor(PathOf(name)) as DateTimeEditor;
            Assert.NotNull(editor);
            return editor!;
        }

        private static int CellIndexOfDay(int year, int month, int day)
        {
            int leading = (int)new DateTime(year, month, 1).DayOfWeek;
            return leading + (day - 1);
        }

        private static void ClickButton(GridHarness harness, DateTimeEditor editor)
        {
            SKRect button = editor.CalendarButtonBounds;
            Assert.True(button.Width > 0f, "取证前提：按钮几何可得，Width=" + button.Width);
            harness.Click(button.MidX, button.MidY - harness.Grid.ScrollOffset);
            harness.Render();
        }

        private static SKPoint CellCenter(DateTimeEditor editor, IPopupContent content, int index)
        {
            SKRect cell = editor.GetCalendarCellRect(index, content.SurfaceBounds);
            return new SKPoint(cell.MidX, cell.MidY);
        }

        [Fact]
        public void 点日历按钮经网格接线打开弹层()
        {
            var model = new CalendarModel();
            using var harness = new GridHarness(model, height: 900);
            harness.Render();

            DateTimeEditor editor = EditorOf(harness, "When");

            // 取证前提：注册表 CreateDateTime 不挂弹层服务，挂上是网格自己的事。
            // 渲染一帧之后服务已经在编辑器上——网格接线断了的话这里恒 null，下面也开不了层。
            Assert.NotNull(editor.PopupService);

            ClickButton(harness, editor);

            Assert.True(harness.Events.Popups.IsOpen, "点日历按钮该经网格自动接线打开日历弹层");
            Assert.True(editor.IsPopupOpen);
            IPopupContent? content = harness.Events.Popups.Content;
            Assert.NotNull(content);
            Assert.IsAssignableFrom<IPopupGridContent>(content);
            Assert.Equal(30, content!.Items.Count);
            Assert.Equal(PopupMode.Lightweight, harness.Events.Popups.Mode);
        }

        [Fact]
        public void 弹层里挑一天写回根对象_保留时分秒()
        {
            var model = new CalendarModel();
            using var harness = new GridHarness(model, height: 900);
            harness.Render();

            DateTimeEditor editor = EditorOf(harness, "When");
            Assert.Equal(new DateTime(2026, 11, 3, 14, 30, 45), model.When);

            ClickButton(harness, editor);
            IPopupContent content = harness.Events.Popups.Content!;

            int index = CellIndexOfDay(2026, 11, 10);
            Assert.True(harness.Events.Popups.SelectAt(CellCenter(editor, content, index)));

            // 断言的是根对象上的属性值，不是编辑器的显示；时分秒保留。
            Assert.Equal(new DateTime(2026, 11, 10, 14, 30, 45), model.When);
            Assert.False(harness.Grid.HasError);
            Assert.False(harness.Events.Popups.IsOpen, "挑完一天该收层（单选语义）");
            Assert.False(editor.IsPopupOpen);
        }

        [Fact]
        public void DateTimeOffset挑日写回保留偏移()
        {
            var model = new CalendarModel();
            using var harness = new GridHarness(model, height: 900);
            harness.Render();

            DateTimeEditor editor = EditorOf(harness, "Stamp");
            Assert.True(editor.IsOffset, "取证前提：DateTimeOffset 属性接成带偏移编辑器");

            ClickButton(harness, editor);
            IPopupContent content = harness.Events.Popups.Content!;

            int index = CellIndexOfDay(2026, 11, 10);
            Assert.True(harness.Events.Popups.SelectAt(CellCenter(editor, content, index)));

            // 负对照：偏移仍是 +08:00。"挑日顺手把偏移换成本机时区"这一行必 FAIL。
            Assert.Equal(new DateTimeOffset(2026, 11, 10, 14, 30, 45, TimeSpan.FromHours(8)), model.Stamp);
        }

        [Fact]
        public void 重量层降级Items路径挑同一份日子()
        {
            var model = new CalendarModel();
            using var harness = new GridHarness(model, height: 900);
            harness.Render();

            DateTimeEditor editor = EditorOf(harness, "When");
            ClickButton(harness, editor);
            IPopupContent content = harness.Events.Popups.Content!;

            // 重量层宿主按 Items（当月日期文本）画竖直列表，点选回报下标走 SelectItem。
            Assert.Equal("2026-11-10", content.Items[9]);
            Assert.True(content.SelectItem(9));
            Assert.Equal(new DateTime(2026, 11, 10, 14, 30, 45), model.When);
        }

        [Fact]
        public void 翻月经网格弹层改月不收层()
        {
            var model = new CalendarModel();
            using var harness = new GridHarness(model, height: 900);
            harness.Render();

            DateTimeEditor editor = EditorOf(harness, "When");
            ClickButton(harness, editor);
            IPopupContent content = harness.Events.Popups.Content!;
            Assert.Equal("2026-11-01", content.Items[0]);

            SKRect next = editor.GetCalendarNextArrowRect(content.SurfaceBounds);
            Assert.False(harness.Events.Popups.SelectAt(new SKPoint(next.MidX, next.MidY)));
            Assert.True(harness.Events.Popups.IsOpen, "翻月不该收层");
            Assert.Equal("2026-12-01", content.Items[0]);
        }

        [Fact]
        public void 只读日期格点按钮不开层()
        {
            var model = new ReadOnlyCalendarModel();
            using var harness = new GridHarness(model, height: 900);
            harness.Render();

            DateTimeEditor editor = EditorOf(harness, "Fixed");
            Assert.True(editor.IsReadOnly, "取证前提：只读描述符把编辑器摆成只读");

            ClickButton(harness, editor);

            // 正对照见第一条：可写格点按钮开得起来——这里的沉默不是弹层机制坏了。
            Assert.False(harness.Events.Popups.IsOpen, "只读日期格不该开日历弹层");
            Assert.False(editor.IsPopupOpen);
        }

        /// <summary>日历模型：一个 DateTime、一个 DateTimeOffset。</summary>
        public sealed class CalendarModel
        {
            /// <summary>制造日期（带时分秒，挑日不该抹掉时刻）。</summary>
            [DisplayName("制造日期")]
            [Description("点右侧日历按钮挑一天，时分秒保留。")]
            public DateTime When { get; set; } = new DateTime(2026, 11, 3, 14, 30, 45);

            /// <summary>维护时间戳（带偏移，挑日不该换偏移）。</summary>
            [DisplayName("维护时间戳")]
            [Description("带时区偏移的日期时间，挑日保留偏移。")]
            public DateTimeOffset Stamp { get; set; } = new DateTimeOffset(2026, 11, 3, 14, 30, 45, TimeSpan.FromHours(8));
        }

        /// <summary>只读日历模型：get-only 属性，描述符 IsReadOnly=true。</summary>
        public sealed class ReadOnlyCalendarModel
        {
            /// <summary>不可写的日期属性。</summary>
            [DisplayName("固定日期")]
            [Description("只读的日期。")]
            public DateTime Fixed { get; } = new DateTime(2026, 11, 3, 14, 30, 45);
        }
    }
}