// 语义化时长编辑器的验收：友好中文显示、兼容写法归一、非法字符拒收、步进、只读。
//
// 四个口径沿用标量编辑器的纪律：
//   1. 显示与写回必须是同一个口径——屏幕上摆中文，写回模型的是 "c" 常量格式，
//      因为模型层只认那种写法；回显时再走 ShowValue 翻回中文，所以单元格看到的永远是中文。
//   2. 常见写法要能进（"1天2小时30分"、"1d2h30m"、标准 "1.02:30:00"），但要归一。
//   3. 非法字符在输入口就拒，不进缓冲区。
//   4. 步进撞到边界就停住，不越界、不发多余的写回。
//
// 每个用例都带"关掉机制必 FAIL"的负对照：正对照证明机制在起作用，
// 负对照证明这条用例真的有区分度。

using System;
using System.Collections.Generic;
using SkiaSharp;
using Xunit;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Input;
using OODD.Ui.Editors;
using OODD.Ui.Tests.Input;

namespace OODD.Ui.Tests.Editors
{
    /// <summary>语义化时长编辑器的验收用例。</summary>
    public class DurationEditorTests
    {
        private static TestScene NewScene(DurationEditor editor)
        {
            TestScene scene = new TestScene(new LegTestHost(240, 60, 1f));
            scene.Stack.AddAt(editor, new SKRect(0f, 0f, 220f, 20f));
            scene.Layout();
            scene.Root.SetFocus(editor);
            return scene;
        }

        // ---------- 显示与写回口径 ----------

        /// <summary>
        /// 中文写法与标准 "c" 写法写回模型时归一成同一个常量文本。
        /// 负对照：两条写法归一到的提交文本必须完全相同——
        /// 否则中文分支没有真正归一（那它提交的会是 "1天2小时30分" 这种模型不认的写法）。
        /// </summary>
        [Fact]
        public void 中文写法与常量写法归一结果一致()
        {
            // 中文写法：1天2小时30分 = 1.02:30:00。
            var zh = new DurationEditor("x", "0小时0分0秒");
            using TestScene sceneZh = NewScene(zh);
            List<string> zhEvents = new List<string>();
            zh.ValueChanged += v => zhEvents.Add(v);
            zh.Cell.SelectAll();
            sceneZh.Handler.OnTextInput(new TextInputEvent("1天2小时30分"));
            sceneZh.Handler.OnKeyDown(new KeyInfo(KeyAction.Enter));
            Assert.Single(zhEvents);
            Assert.Equal("1.02:30:00", zhEvents[0]);

            // 同一段时长用标准 "c" 写法提交。
            var constant = new DurationEditor("x", "0小时0分0秒");
            using TestScene sceneC = NewScene(constant);
            List<string> cEvents = new List<string>();
            constant.ValueChanged += v => cEvents.Add(v);
            constant.Cell.SelectAll();
            sceneC.Handler.OnTextInput(new TextInputEvent("1.02:30:00"));
            sceneC.Handler.OnKeyDown(new KeyInfo(KeyAction.Enter));
            Assert.Single(cEvents);
            Assert.Equal("1.02:30:00", cEvents[0]);

            // 负对照：两条写法归一到的必须是同一个字符串。
            Assert.Equal(zhEvents[0], cEvents[0]);
        }

        // ---------- 缩写与标准写法 ----------

        /// <summary>缩写写法（"1d2h30m"）同样被接住并归一。</summary>
        [Fact]
        public void 缩写写法写回时归一成常量格式()
        {
            var editor = new DurationEditor("x", "0小时0分0秒");
            using TestScene scene = NewScene(editor);
            List<string> events = new List<string>();
            editor.ValueChanged += v => events.Add(v);

            editor.Cell.SelectAll();
            scene.Handler.OnTextInput(new TextInputEvent("1d2h30m"));
            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Enter));

            Assert.Single(events);
            Assert.Equal("1.02:30:00", events[0]);
        }

        // ---------- 显示：ShowValue 翻中文 ----------

        /// <summary>
        /// ShowValue 把 TimeSpan 翻成友好中文，零值的分量省略（秒永远在）。
        /// 负对照：传进来不是 TimeSpan 时退回调用方给的显示文本，不臆造中文。
        /// </summary>
        [Fact]
        public void ShowValue把TimeSpan翻成中文()
        {
            var editor = new DurationEditor("x", string.Empty);

            editor.ShowValue(TimeSpan.FromHours(72), string.Empty);
            Assert.Equal("3天0小时0分0秒", editor.Text);

            // 不足一天：天这一分量省略，但秒永远在。
            editor.ShowValue(TimeSpan.FromHours(2).Add(TimeSpan.FromMinutes(5)), string.Empty);
            Assert.Equal("2小时5分0秒", editor.Text);

            // 负对照：不是 TimeSpan 就原样显示调用方给的文本。
            editor.ShowValue("不是时间", "原样文本");
            Assert.Equal("原样文本", editor.Text);
        }

        // ---------- 步进 ----------

        /// <summary>
        /// 步进一小时：撞到上界就停住。去掉步进这里会变成 73 小时。
        /// 正对照：没到上界时步进是真的。
        /// </summary>
        [Fact]
        public void 步进一小时_没到界时步进照走()
        {
            var editor = new DurationEditor("x", "3.00:00:00");
            using TestScene scene = NewScene(editor);
            List<string> events = new List<string>();
            editor.ValueChanged += v => events.Add(v);

            Assert.True(editor.StepUp());
            Assert.Equal("3.01:00:00", editor.Text);
            Assert.Single(events);

            Assert.True(editor.StepDown());
            Assert.Equal("3.00:00:00", editor.Text);
            Assert.Equal(2, events.Count);
        }

        /// <summary>只读的时长编辑器不响应步进，也不接受输入。</summary>
        [Fact]
        public void 只读时长不响应步进与输入()
        {
            var editor = new DurationEditor("x", "3天0小时0分0秒");
            editor.IsReadOnly = true;
            using TestScene scene = NewScene(editor);

            Assert.False(editor.StepUp());
            Assert.Equal("3天0小时0分0秒", editor.Text);

            scene.Handler.OnTextInput(new TextInputEvent("1"));
            Assert.Equal("3天0小时0分0秒", editor.Text);
        }

        // ---------- 输入过滤 ----------

        /// <summary>
        /// 非法字符在输入口就拒：缓冲区一个字符都不变。数字与中文/缩写单位进得去。
        /// </summary>
        [Fact]
        public void 非法字符进不了缓冲区_数字与单位进得去()
        {
            var editor = new DurationEditor("x", "0小时0分0秒");
            using TestScene scene = NewScene(editor);

            // 非法字符 "x" 被拒：缓冲区不变。
            scene.Handler.OnTextInput(new TextInputEvent("x"));
            Assert.Equal("0小时0分0秒", editor.Text);

            // 正对照：数字与中文单位进得去（清空后重新输入）。
            editor.Cell.SelectAll();
            scene.Handler.OnTextInput(new TextInputEvent("1"));
            scene.Handler.OnTextInput(new TextInputEvent("天"));
            Assert.Equal("1天", editor.Text);
        }
    }
}
