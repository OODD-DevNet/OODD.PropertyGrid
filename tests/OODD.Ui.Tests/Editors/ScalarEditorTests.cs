// 标量类型编辑器的验收：日期时间、时间跨度、GUID、Uri。
//
// 四条口径贯穿这一组：
//   1. 显示与写回必须是同一个格式串——屏幕上摆一种、模型里存另一种，
//      用户回头再改一次就会发现值变了。
//   2. 常见写法要能进（"2026/11/3"、"1d2h30m"），但要归一。
//   3. 非法字符在输入口就拒，不进缓冲区。
//   4. 步进撞到边界就停住，不越界、不发多余的写回。

using System;
using System.Collections.Generic;
using System.Globalization;
using SkiaSharp;
using Xunit;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Input;
using OODD.Ui.Editors;
using OODD.Ui.Tests.Input;

namespace OODD.Ui.Tests.Editors
{
    /// <summary>标量类型编辑器的验收用例。</summary>
    public class ScalarEditorTests
    {
        private static TestScene NewScene(TextEditor editor)
        {
            TestScene scene = new TestScene(new LegTestHost(240, 60, 1f));
            scene.Stack.AddAt(editor, new SKRect(0f, 0f, 220f, 20f));
            scene.Layout();
            scene.Root.SetFocus(editor);
            return scene;
        }

        // ---------- 日期时间 ----------

        [Fact]
        public void 日期时间按格式串显示与写回()
        {
            var editor = new DateTimeEditor("x", "2024-03-01 08:30:00");
            using TestScene scene = NewScene(editor);
            List<string> events = new List<string>();
            editor.ValueChanged += v => events.Add(v);

            editor.ShowValue(new DateTime(2024, 3, 1, 8, 30, 0), "2024-03-01 08:30:00");
            Assert.Equal("2024-03-01 08:30:00", editor.Text);

            editor.Cell.SelectAll();
            scene.Handler.OnTextInput(new TextInputEvent("2025-06-07 09:15:00"));
            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Enter));

            Assert.Single(events);
            Assert.Equal("2025-06-07 09:15:00", events[0]);
            Assert.Equal("2025-06-07 09:15:00", editor.Text);
        }

        [Fact]
        public void 日期时间接受常见写法并归一()
        {
            var editor = new DateTimeEditor("x", "2024-03-01 00:00:00");
            using TestScene scene = NewScene(editor);
            List<string> events = new List<string>();
            editor.ValueChanged += v => events.Add(v);

            editor.Cell.SelectAll();
            scene.Handler.OnTextInput(new TextInputEvent("2026/11/3"));
            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Enter));

            // 归一成格式串那一种：写回模型的值与屏幕上摆的必须是同一个口径。
            Assert.Single(events);
            Assert.Equal("2026-11-03 00:00:00", events[0]);
            Assert.Equal("2026-11-03 00:00:00", editor.Text);
        }

        [Fact]
        public void 日期时间步进一天_撞到上界就停住()
        {
            var editor = new DateTimeEditor("x", "2024-03-01 00:00:00");
            using TestScene scene = NewScene(editor);
            List<string> events = new List<string>();
            editor.ValueChanged += v => events.Add(v);

            Assert.True(editor.StepUp());
            Assert.Equal("2024-03-02 00:00:00", editor.Text);
            Assert.Single(events);

            // 负对照：撞到 DateTime 的上界就停住，不越界、不多发写回。
            editor.ShowValue(DateTime.MaxValue, DateTime.MaxValue.ToString("yyyy-MM-dd HH:mm:ss"));
            int before = events.Count;
            Assert.False(editor.StepUp());
            Assert.Equal(before, events.Count);
        }

        [Fact]
        public void 日期时间拒掉非法字符()
        {
            var editor = new DateTimeEditor("x", "2024");
            using TestScene scene = NewScene(editor);

            scene.Handler.OnTextInput(new TextInputEvent("x"));
            Assert.Equal("2024", editor.Text);

            // 正对照：数字与日期分隔符进得去。
            scene.Handler.OnTextInput(new TextInputEvent("2"));
            Assert.Equal("20242", editor.Text);
        }

        [Fact]
        public void 带偏移的日期时间保留偏移()
        {
            var editor = new DateTimeEditor("x", "2024-03-01 08:00:00 +08:00");
            editor.IsOffset = true;
            editor.Format = "yyyy-MM-dd HH:mm:ss zzz";
            using TestScene scene = NewScene(editor);
            List<string> events = new List<string>();
            editor.ValueChanged += v => events.Add(v);

            editor.ShowValue(new DateTimeOffset(2024, 3, 1, 8, 0, 0, TimeSpan.FromHours(8)), "");
            Assert.Equal("2024-03-01 08:00:00 +08:00", editor.Text);

            editor.Cell.SelectAll();
            scene.Handler.OnTextInput(new TextInputEvent("2025-06-07 09:15:00 +08:00"));
            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Enter));

            Assert.Single(events);
            Assert.Equal("2025-06-07 09:15:00 +08:00", events[0]);
        }

        /// <summary>
        /// 结构化取带偏移的值时，偏移必须来自文本里写的那一段，不是本机时区。
        /// 期望值现场量取：先读本机偏移，再挑一个与它**不同**的偏移写进文本——
        /// 否则在 +08:00 的机器上，"丢掉文本偏移、贴本机偏移"那条错路也能碰巧过。
        /// </summary>
        [Fact]
        public void 结构化取带偏移值时_偏移取自文本而不是本机时区()
        {
            TimeSpan local = DateTimeOffset.Now.Offset;
            TimeSpan typed = local == TimeSpan.FromHours(8) ? TimeSpan.FromHours(-5) : TimeSpan.FromHours(8);
            string sign = typed < TimeSpan.Zero ? "-" : "+";
            string text = "2025-06-07 09:15:00 " + sign
                + typed.Duration().ToString(@"hh\:mm", CultureInfo.InvariantCulture);

            var editor = new DateTimeEditor("x", text);
            editor.IsOffset = true;
            editor.Format = "yyyy-MM-dd HH:mm:ss zzz";

            // 正对照先跑：同一份文本走 DateTime 通道解析得动。
            // 放在偏移断言之后就没意义了——机制关掉时测试会先红在偏移上，根本走不到这里，
            // 于是"文本非法所以没值"这条替代解释永远排除不掉。
            Assert.NotNull(editor.CurrentDateTime);

            DateTimeOffset? value = editor.CurrentDateTimeOffset;
            Assert.NotNull(value);
            Assert.Equal(typed, value!.Value.Offset);
            // 墙上时间不被换算：文本写的是 09:15，取回来也必须是 09:15。
            Assert.Equal(9, value.Value.Hour);
            Assert.Equal(15, value.Value.Minute);
        }

        // ---------- 时间跨度 ----------

        [Fact]
        public void 时间跨度认人写的写法并归一()
        {
            var editor = new TimeSpanEditor("x", "3.00:00:00");
            using TestScene scene = NewScene(editor);
            List<string> events = new List<string>();
            editor.ValueChanged += v => events.Add(v);

            editor.Cell.SelectAll();
            scene.Handler.OnTextInput(new TextInputEvent("1d2h30m"));
            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Enter));

            Assert.Single(events);
            Assert.Equal("1.02:30:00", events[0]);
            Assert.Equal("1.02:30:00", editor.Text);
        }

        [Fact]
        public void 时间跨度步进一小时()
        {
            var editor = new TimeSpanEditor("x", "3.00:00:00");
            using TestScene scene = NewScene(editor);
            List<string> events = new List<string>();
            editor.ValueChanged += v => events.Add(v);

            Assert.True(editor.StepUp());
            Assert.Equal("3.01:00:00", editor.Text);
            Assert.Single(events);

            Assert.True(editor.StepDown());
            Assert.Equal("3.00:00:00", editor.Text);
        }

        [Fact]
        public void 时间跨度拒掉含空格的写法()
        {
            var editor = new TimeSpanEditor("x", "3.00:00:00");
            using TestScene scene = NewScene(editor);

            scene.Handler.OnTextInput(new TextInputEvent(" "));
            Assert.Equal("3.00:00:00", editor.Text);
        }

        // ---------- GUID ----------

        [Fact]
        public void GUID按规范写法显示()
        {
            var editor = new GuidEditor("x", "6f9619ff-8b86-d011-b42d-00cf4fc964ff");
            using TestScene scene = NewScene(editor);

            editor.ShowValue(new Guid("6f9619ff-8b86-d011-b42d-00cf4fc964ff"), "6f9619ff-8b86-d011-b42d-00cf4fc964ff");
            Assert.Equal("6F9619FF-8B86-D011-B42D-00CF4FC964FF", editor.Text);
        }

        [Fact]
        public void GUID拒掉非十六进制字符()
        {
            var editor = new GuidEditor("x", "6F9619FF-8B86-D011-B42D-00CF4FC964FF");
            using TestScene scene = NewScene(editor);

            scene.Handler.OnTextInput(new TextInputEvent("z"));
            Assert.Equal("6F9619FF-8B86-D011-B42D-00CF4FC964FF", editor.Text);

            // 正对照：十六进制数字与连字符进得去。
            scene.Handler.OnTextInput(new TextInputEvent("A"));
            Assert.Equal("6F9619FF-8B86-D011-B42D-00CF4FC964FFA", editor.Text);
        }

        // ---------- Uri ----------

        [Fact]
        public void Uri拒掉含空白的写法()
        {
            var editor = new UriEditor("x", "http://127.0.0.1:8080/report");
            using TestScene scene = NewScene(editor);

            scene.Handler.OnTextInput(new TextInputEvent(" "));
            Assert.Equal("http://127.0.0.1:8080/report", editor.Text);
        }

        [Fact]
        public void Uri写回时归一()
        {
            var editor = new UriEditor("x", "http://127.0.0.1:8080/report");
            using TestScene scene = NewScene(editor);
            List<string> events = new List<string>();
            editor.ValueChanged += v => events.Add(v);

            editor.Cell.SelectAll();
            scene.Handler.OnTextInput(new TextInputEvent("http://a.example/x"));
            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Enter));

            Assert.Single(events);
            Assert.Equal("http://a.example/x", events[0]);
        }
    }
}
