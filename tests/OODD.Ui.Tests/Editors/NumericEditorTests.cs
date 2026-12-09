// 数值编辑器的验收：右对齐、区间钳制、非法输入、单位后缀、格式串。
//
// 每个"关掉机制必 FAIL"的负对照都写在同一条用例里：
// 正对照证明机制在起作用，负对照证明这条用例真的有区分度——
// 只写正对照的话，断言可能压根没碰到被测的那段代码（数字往左挪了照样能过）。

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
    /// <summary>数值编辑器的验收用例。</summary>
    public class NumericEditorTests
    {
        /// <summary>值区盒子的右边缘（逻辑单位）。</summary>
        private const float BoxRight = 120f;

        /// <summary>值区盒子的下边缘（逻辑单位）。</summary>
        private const float BoxBottom = 20f;

        /// <summary>
        /// 造一个场景。focused 为 false 时不聚焦编辑器——
        /// 聚焦会画一圈焦点框，那圈框会把像素取证的墨迹边界撑到盒子边上，
        /// 右对齐就再也测不出来了。
        /// </summary>
        private static TestScene NewScene(out NumericEditor editor, string initial, bool focused)
        {
            TestScene scene = new TestScene(new LegTestHost(200, 60, 1f));
            editor = new NumericEditor("Power", initial);
            scene.Stack.AddAt(editor, new SKRect(0f, 0f, BoxRight, BoxBottom));
            scene.Layout();
            if (focused) scene.Root.SetFocus(editor);
            return scene;
        }

        /// <summary>
        /// 取整块表面上的墨迹包围盒（设备像素）。
        ///
        /// 2026-11 起编辑器常态会贴着盒子四边画一圈 1px 浅边框（"这里能编辑"的常驻视觉）。
        /// 那圈框不是被测的正文墨迹，取墨时按盒子内侧 3px 收口把它排除——
        /// 正文从 4px 起笔、后缀到 116 收笔，都在收口之内，断言语义不变。
        /// </summary>
        private static SKRectI InkBounds(LegTestHost host)
        {
            SKPixmap? pixmap = host.PeekPixels();
            if (pixmap == null) return SKRectI.Empty;

            const int inset = 3;
            int xMax = (int)BoxRight - inset;
            int yMax = (int)BoxBottom - inset;
            int left = int.MaxValue;
            int top = int.MaxValue;
            int right = int.MinValue;
            int bottom = int.MinValue;
            for (int y = inset; y < yMax; y++)
            {
                for (int x = inset; x < xMax; x++)
                {
                    SKColor c = pixmap.GetPixelColor(x, y);
                    if (c.Red > InkProbe.NonWhiteThreshold
                        && c.Green > InkProbe.NonWhiteThreshold
                        && c.Blue > InkProbe.NonWhiteThreshold)
                    {
                        continue;
                    }

                    if (x < left) left = x;
                    if (x > right) right = x;
                    if (y < top) top = y;
                    if (y > bottom) bottom = y;
                }
            }

            if (right < left) return SKRectI.Empty;
            return new SKRectI(left, top, right + 1, bottom + 1);
        }

        /// <summary>
        /// 像素正对照：右对齐的数字贴住值区右边缘。
        /// 负对照：把对齐改回左，墨迹必须离开右边缘——
        /// 对齐机制一旦失效，上面那条断言会先 FAIL。
        /// </summary>
        [Fact]
        public void 数值右对齐_墨迹贴着右边缘()
        {
            using TestScene scene = NewScene(out NumericEditor editor, "12.5", false);

            SKRectI right = InkBounds(scene.Host);
            Assert.False(right.IsEmpty, "编辑器一个墨点都没画出来，这条用例没有区分度");

            // 值区右边缘是 120，内边距 4 → 数字的推进右缘落在 116 附近。
            Assert.True(right.Right >= 110,
                "右对齐的数字没贴到右边缘：墨迹右缘 " + right.Right + "（期望 ≥ 110）");
            Assert.True(right.Left >= 80,
                "右对齐的数字却从左边起笔：墨迹左缘 " + right.Left + "（期望 ≥ 80）");

            // 负对照：强制左对齐，同一段代码不该再贴右边缘。
            editor.AlignValue = SKTextAlign.Left;
            scene.Layout();

            SKRectI left = InkBounds(scene.Host);
            Assert.True(left.Right < 100,
                "改成左对齐后墨迹仍贴在右边缘：对齐机制没被真正测到（右缘 " + left.Right + "）");
        }

        /// <summary>
        /// 区间钳制：撞到上界就停住。去掉钳制这里会变成 11。
        /// 正对照：没到上界时步进是真的。
        /// </summary>
        [Fact]
        public void 撞到上界就停住_没到界时步进照走()
        {
            using TestScene scene = NewScene(out NumericEditor editor, "10", true);
            editor.Maximum = 10d;
            editor.IsInteger = true;

            bool moved = editor.StepUp();

            Assert.False(moved, "已经到上界了，步进不该报告有变化");
            Assert.Equal("10", editor.Text);

            // 正对照：同一个编辑器，没到上界时步进是真的。
            editor.Text = "5";
            Assert.True(editor.StepUp(), "没到上界时步进被吞了");
            Assert.Equal("6", editor.Text);
        }

        /// <summary>
        /// 非法字符在输入口就被拒：缓冲区一个字符都不变。数字进得去。
        /// </summary>
        [Fact]
        public void 非法字符进不了缓冲区_数字进得去()
        {
            using TestScene scene = NewScene(out NumericEditor editor, "1", true);
            List<string> events = new List<string>();
            editor.ValueChanged += v => events.Add(v);

            scene.Handler.OnTextInput(new TextInputEvent("a"));
            scene.Handler.OnTextInput(new TextInputEvent("bc"));
            Assert.Equal("1", editor.Text);

            // 正对照：数字进得去。
            scene.Handler.OnTextInput(new TextInputEvent("2"));
            Assert.Equal("12", editor.Text);

            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Enter));
            Assert.Single(events);
            Assert.Equal("12", events[0]);
        }

        /// <summary>
        /// 提交时钳制：屏幕上的数字与写回模型的值必须一致。
        /// 用户敲了 999 而上限是 10，写回的必须是 10，屏幕上也必须显示 10。
        /// </summary>
        [Fact]
        public void 提交时钳制_屏幕上的数字与写回的值一致()
        {
            using TestScene scene = NewScene(out NumericEditor editor, "1", true);
            editor.Maximum = 10d;
            editor.IsInteger = true;
            List<string> events = new List<string>();
            editor.ValueChanged += v => events.Add(v);

            scene.Handler.OnTextInput(new TextInputEvent("9"));
            scene.Handler.OnTextInput(new TextInputEvent("9"));
            Assert.Equal("199", editor.Text);

            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Enter));

            Assert.Single(events);
            Assert.Equal("10", events[0]);
            Assert.Equal("10", editor.Text);
        }

        /// <summary>
        /// 单位后缀：后缀画在右端，数字给它让出宽度。
        /// 正对照：加了后缀之后墨迹从更左边起笔（数字被推开了），
        /// 但右缘仍然贴着盒子右缘（后缀占的就是那里）。
        /// 负对照：不带后缀时两处都不成立。
        /// </summary>
        [Fact]
        public void 单位后缀画在右端_数字给它让出宽度()
        {
            using TestScene scene = NewScene(out NumericEditor editor, "12.5", false);

            SKRectI plain = InkBounds(scene.Host);
            Assert.False(plain.IsEmpty, "编辑器一个墨点都没画出来，这条用例没有区分度");

            editor.Unit = "kW";
            scene.Layout();

            SKRectI withUnit = InkBounds(scene.Host);

            // 负对照的反面：不带后缀时数字是贴着右边缘的。
            Assert.True(plain.Right >= 110, "不带后缀时数字没贴到右边缘：右缘 " + plain.Right);

            // 加了后缀：右缘仍然是右边缘（后缀在那儿），左缘往左挪（数字让位了）。
            Assert.True(withUnit.Right >= plain.Right - 2,
                "后缀没有画在右端：右缘从 " + plain.Right + " 变成了 " + withUnit.Right);
            Assert.True(withUnit.Left <= plain.Left - 5,
                "数字没有给后缀让出宽度：左缘从 " + plain.Left + " 变成了 " + withUnit.Left);
        }

        /// <summary>格式串决定显示文本。</summary>
        [Fact]
        public void 格式串决定显示文本()
        {
            using TestScene scene = NewScene(out NumericEditor editor, "12.5", true);
            editor.Format = "0.00";

            editor.ShowValue(12.5, "12.5");
            Assert.Equal("12.50", editor.Text);
        }

        /// <summary>只读的数值编辑器不响应步进，也不接受输入。</summary>
        [Fact]
        public void 只读数值不响应步进与输入()
        {
            using TestScene scene = NewScene(out NumericEditor editor, "5", true);
            editor.IsReadOnly = true;

            Assert.False(editor.StepUp());
            Assert.Equal("5", editor.Text);

            scene.Handler.OnTextInput(new TextInputEvent("7"));
            Assert.Equal("5", editor.Text);
        }

        // ---------- 千分位分组（第二十一批） ----------

        /// <summary>
        /// 开启后显示按千分位分组；关闭后一字不差地原样。
        /// 负对照就是同一编辑器关掉开关：分组机制一旦被删，正对照那条立刻炸。
        /// </summary>
        [Fact]
        public void 开启后显示按千分位分组_关闭后原样()
        {
            using TestScene scene = NewScene(out NumericEditor editor, "0", false);
            editor.IsInteger = true;

            editor.UseThousandsSeparators = true;
            editor.ShowValue(1234567, "1234567");
            Assert.Equal("1,234,567", editor.Text);

            // 负对照：关掉开关，同一个数必须回到无分组写法。
            editor.UseThousandsSeparators = false;
            editor.ShowValue(1234567, "1234567");
            Assert.Equal("1234567", editor.Text);
        }

        /// <summary>小数部分与负号不动，只给整数段分组。</summary>
        [Fact]
        public void 小数与负号_只分整数段()
        {
            using TestScene scene = NewScene(out NumericEditor editor, "0", false);
            editor.UseThousandsSeparators = true;

            editor.ShowValue(-1234567.89, "-1234567.89");
            Assert.Equal("-1,234,567.89", editor.Text);
        }

        /// <summary>三位以内不分组，四位起才分——边界两侧各钉一条。</summary>
        [Fact]
        public void 三位以内不分组_四位起才分()
        {
            using TestScene scene = NewScene(out NumericEditor editor, "0", false);
            editor.IsInteger = true;
            editor.UseThousandsSeparators = true;

            editor.ShowValue(999, "999");
            Assert.Equal("999", editor.Text);

            editor.ShowValue(1000, "1000");
            Assert.Equal("1,000", editor.Text);
        }

        /// <summary>
        /// 开启后逗号能进缓冲区（用户能直接敲/粘贴带分组的数）；关闭后逗号在输入口被拒。
        /// 两条方向都钉：只测"进得去"的话，把放行改成无条件也照样过。
        /// </summary>
        [Fact]
        public void 开启后逗号进缓冲区_关闭后被拒()
        {
            using TestScene scene = NewScene(out NumericEditor editor, "1", true);
            editor.UseThousandsSeparators = true;

            scene.Handler.OnTextInput(new TextInputEvent(","));
            Assert.Equal("1,", editor.Text);

            // 负对照：关掉开关，逗号必须进不去，缓冲区一个字符都不变。
            using TestScene off = NewScene(out NumericEditor plain, "1", true);
            plain.UseThousandsSeparators = false;
            off.Handler.OnTextInput(new TextInputEvent(","));
            Assert.Equal("1", plain.Text);
        }

        /// <summary>
        /// 开启后写回文本也带分组：屏幕缓冲与写回事件同源（都是 "1,234,567"）。
        /// 这是同源不变量——写回若不带分组，模型层转换器那侧的剥逗号就白做了。
        /// </summary>
        [Fact]
        public void 开启后写回也带分组_屏幕与写回同源()
        {
            using TestScene scene = NewScene(out NumericEditor editor, "1", true);
            editor.IsInteger = true;
            editor.UseThousandsSeparators = true;
            List<string> events = new List<string>();
            editor.ValueChanged += v => events.Add(v);

            scene.Handler.OnTextInput(new TextInputEvent("234567"));
            Assert.Equal("1234567", editor.Text);

            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Enter));
            Assert.Single(events);
            Assert.Equal("1,234,567", events[0]);
            Assert.Equal("1,234,567", editor.Text);
        }

        /// <summary>开启后步进结果也分组；关闭后步进是原样。</summary>
        [Fact]
        public void 开启后步进结果也分组()
        {
            using TestScene scene = NewScene(out NumericEditor editor, "0", true);
            editor.IsInteger = true;
            editor.UseThousandsSeparators = true;
            List<string> events = new List<string>();
            editor.ValueChanged += v => events.Add(v);

            editor.Text = "999999";
            Assert.True(editor.StepUp());
            Assert.Equal("1,000,000", editor.Text);
            Assert.Single(events);
            Assert.Equal("1,000,000", events[0]);

            // 负对照：关掉开关，同一步步进回到无分组写法。
            editor.UseThousandsSeparators = false;
            editor.Text = "999999";
            Assert.True(editor.StepUp());
            Assert.Equal("1000000", editor.Text);
        }

        /// <summary>
        /// 格式串与分组组合：自定义格式（不自带分组）之上叠分组；
        /// 格式串已自带分组（如 "N0"）时不叠加——否则 "1,234,567" 会被再切一刀切烂。
        /// </summary>
        [Fact]
        public void 格式串组合_自带分组不叠加()
        {
            using TestScene scene = NewScene(out NumericEditor editor, "0", false);
            editor.UseThousandsSeparators = true;

            editor.Format = "0.00";
            editor.ShowValue(1234567.0, "1234567");
            Assert.Equal("1,234,567.00", editor.Text);

            // "N0" 在不变文化下本就产出 "1,234,567"，分组必须认出已有逗号、原样返回。
            editor.Format = "N0";
            editor.ShowValue(1234567.0, "1234567");
            Assert.Equal("1,234,567", editor.Text);
        }
    }
}
