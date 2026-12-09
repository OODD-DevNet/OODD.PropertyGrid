// U17 轨二立项（0.17.5）：[Range] 在 TimeSpan / DateTime / DateTimeOffset 上被静默忽略。
//
// 现状：UiEditorContext.Minimum/Maximum 只转成 double?，唯一消费者是 NumericEditor；
// 日期/时长的编辑器只管"文本长什么样"，模型层也没有写回钳制。
// 本组用例走真实的网格写回路径（编辑器提交 + 剪贴板粘贴），钉住"标了区间就必须生效"。
//
// 断言纪律：
//   · 每条"被钳制"都配一条"区间内原样写入 / 没标区间的属性原样写入"的正对照；
//   · 数值属性既有的编辑器钳制必须照旧，不能被这次Value级钳制改坏；
//   · 每条机制用例都要能在摘掉咽喉钳制后变红（收口时实测）。

using System;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Editors;
using OODD.Ui.Input;
using SkiaSharp;
using Xunit;
using PropertyDescriptor = OODD.PropertyModel.PropertyDescriptor;

namespace OODD.PropertyGrid.Tests
{
    /// <summary>非数值类型上的 [Range] 钳制验收。</summary>
    public sealed class NonNumericRangeTests
    {
        /// <summary>标了区间的日期 / 时长属性，外加两个负对照属性。</summary>
        public sealed class RangedSample
        {
            /// <summary>时长区间 1 小时 ~ 2 小时。</summary>
            [DisplayName("时长")]
            [Range(typeof(TimeSpan), "01:00:00", "02:00:00")]
            public TimeSpan Duration { get; set; } = TimeSpan.FromHours(1.5);

            /// <summary>日期区间 2020-01-01 ~ 2030-12-31。</summary>
            [DisplayName("日期")]
            [Range(typeof(DateTime), "2020-01-01", "2030-12-31")]
            public DateTime When { get; set; } = new DateTime(2026, 1, 1);

            /// <summary>带偏移的日期区间。</summary>
            [DisplayName("带偏移时刻")]
            [Range(typeof(DateTimeOffset), "2020-01-01", "2030-12-31")]
            public DateTimeOffset At { get; set; }
                = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.FromHours(8));

            /// <summary>正对照：没标区间的日期，越界也该原样写回。</summary>
            [DisplayName("自由日期")]
            public DateTime FreeDate { get; set; } = new DateTime(2026, 1, 1);

            /// <summary>正对照：数值既有钳制由 NumericEditor 负责。</summary>
            [DisplayName("压力")]
            [Range(0, 100)]
            public double Pressure { get; set; } = 25.5;
        }

        /// <summary>不碰系统剪贴板的假件。</summary>
        private sealed class FakeClipboard : IUiClipboard
        {
            /// <summary>当前文本。</summary>
            public string Text { get; private set; } = string.Empty;

            /// <inheritdoc />
            public string GetClipboardText() { return Text; }

            /// <inheritdoc />
            public void SetClipboardText(string text) { Text = text ?? string.Empty; }

            /// <summary>预置文本。</summary>
            /// <param name="text">文本。</param>
            public void Seed(string text) { Text = text ?? string.Empty; }
        }

        private static GridHarness Harness(RangedSample model)
        {
            // 六个属性 + 分类头，320 高的默认夹具物化不全；与既有夹具同一口径放大。
            return new GridHarness(model, height: 900);
        }

        private static int RowOf(GridHarness harness, string displayName)
        {
            for (int i = 0; i < harness.Grid.Rows.Count; i++)
            {
                if (!harness.Grid.Rows[i].IsGroupHeader && harness.Grid.Rows[i].DisplayName == displayName) return i;
            }

            return -1;
        }

        /// <summary>点值格并全选，进入"整体替换"的编辑态。</summary>
        private static TextEditor BeginReplace(GridHarness harness, int row)
        {
            var widget = harness.Grid.RowWidgetAt(row);
            Assert.NotNull(widget);
            var editor = widget!.Editor as TextEditor;
            Assert.NotNull(editor);

            SKRect rect = editor!.Bounds;
            float offset = harness.Grid.ScrollOffset;
            harness.Click(rect.Right - 1f, rect.Top + rect.Height * 0.5f - offset);
            editor.Cell.SelectAll();
            return editor;
        }

        private static string EditorTextAt(GridHarness harness, int row)
        {
            var widget = harness.Grid.RowWidgetAt(row);
            Assert.NotNull(widget);
            var editor = widget!.Editor as TextEditor;
            Assert.NotNull(editor);
            return editor!.Text;
        }

        [Fact]
        public void 时长_超出上界_模型与屏幕都落在上界()
        {
            var model = new RangedSample();
            using var harness = Harness(model);
            int row = RowOf(harness, "时长");
            Assert.True(row >= 0, "时长行没投影出来，这条用例没有区分度");

            BeginReplace(harness, row);
            harness.Type("05:00:00");
            harness.Key(new KeyInfo(KeyAction.Enter));

            Assert.Equal(TimeSpan.FromHours(2), model.Duration);
            // 屏幕上的值必须与模型一致，不能停在用户打的 05:00:00 上。
            Assert.Equal("2小时0分0秒", EditorTextAt(harness, row));
        }

        [Fact]
        public void 时长_低于下界_落在下界()
        {
            var model = new RangedSample();
            using var harness = Harness(model);
            int row = RowOf(harness, "时长");
            Assert.True(row >= 0);

            BeginReplace(harness, row);
            harness.Type("00:30:00");
            harness.Key(new KeyInfo(KeyAction.Enter));

            Assert.Equal(TimeSpan.FromHours(1), model.Duration);
            Assert.Equal("1小时0分0秒", EditorTextAt(harness, row));
        }

        [Fact]
        public void 时长_区间内的值原样写入_正对照()
        {
            var model = new RangedSample();
            using var harness = Harness(model);
            int row = RowOf(harness, "时长");
            Assert.True(row >= 0);

            BeginReplace(harness, row);
            harness.Type("01:30:00");
            harness.Key(new KeyInfo(KeyAction.Enter));

            Assert.Equal(TimeSpan.FromMinutes(90), model.Duration);
        }

        [Fact]
        public void 日期_超出上界_落在上界()
        {
            var model = new RangedSample();
            using var harness = Harness(model);
            int row = RowOf(harness, "日期");
            Assert.True(row >= 0, "日期行没投影出来，这条用例没有区分度");

            BeginReplace(harness, row);
            harness.Type("2040-01-01 00:00:00");
            harness.Key(new KeyInfo(KeyAction.Enter));

            Assert.Equal(new DateTime(2030, 12, 31), model.When);
        }

        [Fact]
        public void 带偏移日期_低于下界_落在下界()
        {
            var model = new RangedSample();
            using var harness = Harness(model);
            int row = RowOf(harness, "带偏移时刻");
            Assert.True(row >= 0, "带偏移时刻行没投影出来，这条用例没有区分度");

            BeginReplace(harness, row);
            harness.Type("2010-01-01 00:00:00 +08:00");
            harness.Key(new KeyInfo(KeyAction.Enter));

            // 边界文本不带偏移，解析时带本机偏移；只断言落在 2020-01-01 这一天，
            // 不把本机时区写死进期望值。
            Assert.Equal(2020, model.At.Year);
            Assert.Equal(1, model.At.Month);
            Assert.Equal(1, model.At.Day);
        }

        [Fact]
        public void 没标区间的日期_越界日期原样写回_正对照()
        {
            var model = new RangedSample();
            using var harness = Harness(model);
            int row = RowOf(harness, "自由日期");
            Assert.True(row >= 0);

            BeginReplace(harness, row);
            harness.Type("2040-01-01 00:00:00");
            harness.Key(new KeyInfo(KeyAction.Enter));

            Assert.Equal(new DateTime(2040, 1, 1), model.FreeDate);
        }

        [Fact]
        public void 粘贴越界时长_非编辑态同样钳制()
        {
            var model = new RangedSample();
            using var harness = Harness(model);
            int row = RowOf(harness, "时长");
            Assert.True(row >= 0);

            var clipboard = new FakeClipboard();
            harness.Grid.Clipboard = clipboard;
            harness.Grid.ActiveRowIndex = row;
            Assert.False(harness.Grid.IsEditing);

            clipboard.Seed("05:00:00");
            Assert.True(harness.Grid.PasteFromClipboard(), "非编辑态粘贴被丢掉了");

            Assert.Equal(TimeSpan.FromHours(2), model.Duration);
            Assert.Equal("2小时0分0秒", EditorTextAt(harness, row));
        }

        [Fact]
        public void 数值属性既有的编辑器钳制不受影响_正对照()
        {
            var model = new RangedSample();
            using var harness = Harness(model);
            int row = RowOf(harness, "压力");
            Assert.True(row >= 0);

            BeginReplace(harness, row);
            harness.Type("999");
            harness.Key(new KeyInfo(KeyAction.Enter));

            Assert.Equal(100d, model.Pressure);
        }

        [Fact]
        public void 边界是装箱好的值时同样钳制()
        {
            var descriptor = new PropertyDescriptor("Duration", typeof(TimeSpan),
                minimum: TimeSpan.FromHours(1), maximum: TimeSpan.FromHours(2));

            Assert.True(PropertyRangeClamp.TryClamp(descriptor, TimeSpan.FromHours(9), out object? clamped));
            Assert.Equal(TimeSpan.FromHours(2), clamped);
        }

        [Fact]
        public void 区间内的值不产生改动_脏值闸门()
        {
            var descriptor = new PropertyDescriptor("At", typeof(DateTimeOffset),
                minimum: "2020-01-01", maximum: "2030-12-31");
            var value = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

            Assert.False(PropertyRangeClamp.TryClamp(descriptor, value, out object? clamped));
            Assert.Equal(value, clamped);
        }

        [Fact]
        public void 坏边界文本与矛盾区间_不钳制也不改写()
        {
            var broken = new PropertyDescriptor("When", typeof(DateTime),
                minimum: "不是日期", maximum: "也不是日期");
            var moment = new DateTime(2040, 1, 1);
            Assert.False(PropertyRangeClamp.TryClamp(broken, moment, out object? same));
            Assert.Equal(moment, same);

            // 正对照：同一类描述符换成合法边界，钳制照样生效。
            var valid = new PropertyDescriptor("When", typeof(DateTime),
                minimum: "2020-01-01", maximum: "2030-12-31");
            Assert.True(PropertyRangeClamp.TryClamp(valid, moment, out object? bounded));
            Assert.Equal(new DateTime(2030, 12, 31), bounded);

            var inverted = new PropertyDescriptor("Duration", typeof(TimeSpan),
                minimum: "05:00:00", maximum: "01:00:00");
            Assert.False(PropertyRangeClamp.TryClamp(inverted, TimeSpan.FromHours(3), out object? untouched));
            Assert.Equal(TimeSpan.FromHours(3), untouched);
        }
    }
}
