// 增量五：多字段编辑器的内核验收。
//
// 守的是"多字段机制"本身——字段拆分、光标在字段间跳转、提交时把字段拼成
// 逗号文本、脏判定门、只读、以及区间的 Min ≤ Max 校验。
//
// 负对照（每一条都证明"关掉机制就 FAIL"）：
//   · 不拆分 → ShowValue 不会把 "3, 4" 拆进两个字段；
//   · 不跳转 → Tab 不会把活动字段从 0 切到 1；
//   · 不拼文本 → 提交拿不到 "5, 9"；
//   · 脏判定失效 → 没改也写回（模型被无意义地翻一遍）；
//   · 校验失效 → Min > Max 也能写回（区间被写反）；
//   · 只读失效 → 只读行照样能改。

using System;
using System.Drawing;
using SkiaSharp;
using Xunit;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Editors;
using OODD.Ui.Input;
using OODD.Ui.Tests.Input;

namespace OODD.Ui.Tests.Editors
{
    /// <summary>多字段编辑器的内核验收用例。</summary>
    public class MultiFieldEditorTests
    {
        private static TestScene NewScene(out PointEditor editor, string displayText, bool focused)
        {
            var scene = new TestScene(new LegTestHost(220, 60, 1f));
            editor = new PointEditor(string.Empty, displayText);
            scene.Stack.AddAt(editor, new SKRect(0, 0, 220, 60));
            scene.Layout();
            if (focused) scene.Root.SetFocus(editor);
            return scene;
        }

        [Fact]
        public void ShowValue_把逗号文本拆进各字段()
        {
            using var scene = NewScene(out var editor, "3, 4", false);

            // 正对照：两个字段分别是 "3" 与 "4"。
            Assert.Equal("3", editor.GetFieldText(0));
            Assert.Equal("4", editor.GetFieldText(1));
        }

        [Fact]
        public void ShowValue_字段数量不匹配时多余字段不动()
        {
            using var scene = NewScene(out var editor, "3", false);

            // 负对照：只给一段文本，第二个字段必须保留初始占位，而不是被抹成空。
            Assert.Equal("3", editor.GetFieldText(0));
            Assert.Equal("0", editor.GetFieldText(1));
        }

        [Fact]
        public void 提交_把各字段拼成逗号文本并写回()
        {
            using var scene = NewScene(out var editor, "3, 4", false);
            string? committed = null;
            editor.ValueChanged += text => committed = text;

            editor.BeginEdit();
            editor.SetFieldText(0, "5");
            editor.SetFieldText(1, "9");
            bool committedOk = editor.CommitEdit();

            Assert.True(committedOk);
            Assert.Equal("5, 9", committed);
        }

        [Fact]
        public void 脏判定_未改动不写回()
        {
            using var scene = NewScene(out var editor, "3, 4", false);
            int calls = 0;
            editor.ValueChanged += _ => calls++;

            editor.BeginEdit();
            // 字段内容与已提交基线一致，不应该有任何写回。
            editor.SetFieldText(0, "3");
            editor.SetFieldText(1, "4");
            editor.CommitEdit();

            Assert.Equal(0, calls);
        }

        [Fact]
        public void 字段导航_Tab切到下一个字段()
        {
            using var scene = NewScene(out var editor, "3, 4", false);
            editor.BeginEdit();

            Assert.Equal(0, editor.ActiveFieldIndex);

            // 正对照：Tab 必须把活动字段从 0 切到 1。
            Assert.True(editor.OnKey(new KeyInfo(KeyAction.Tab)));
            Assert.Equal(1, editor.ActiveFieldIndex);

            // 负对照：无导航语义的按键（如 None）不得改变活动字段，且应返回 false 让网格接管。
            Assert.False(editor.OnKey(new KeyInfo(KeyAction.None)));
            Assert.Equal(1, editor.ActiveFieldIndex);
        }

        [Fact]
        public void 文本输入_进入活动字段()
        {
            using var scene = NewScene(out var editor, "3, 4", false);
            editor.BeginEdit();

            // 直接走编辑器输入接口，验证字符落在活动字段里。
            Assert.True(editor.OnTextInput("7"));
            Assert.Contains("7", editor.GetFieldText(0));
        }

        [Fact]
        public void 只读_禁止编辑且不写回()
        {
            using var scene = NewScene(out var editor, "3, 4", false);
            editor.IsReadOnly = true;

            // 进入编辑必须被拒。
            editor.BeginEdit();
            Assert.False(editor.IsEditing);

            // 即便强行操作，输入与提交都必须无效果、不写回。
            Assert.False(editor.OnTextInput("9"));
            int calls = 0;
            editor.ValueChanged += _ => calls++;
            editor.SetFieldText(0, "9");
            Assert.False(editor.CommitEdit());
            Assert.Equal(0, calls);
            Assert.Equal("3", editor.GetFieldText(0));
        }

        [Fact]
        public void 指针点中_进入编辑并选中靠右字段()
        {
            using var scene = NewScene(out var editor, "3, 4", false);
            scene.Layout();

            // 点在一个远超两个字段宽度的位置：落空时取最近字段，应选中最后一个字段。
            Assert.True(editor.OnPointerDown(new PointerPoint(1000f, 30f, 1.0, PointerButton.Primary)));
            Assert.True(editor.IsEditing);
            Assert.Equal(1, editor.ActiveFieldIndex);

            // 点在一个很靠左的位置：应选中第一个字段。
            Assert.True(editor.OnPointerDown(new PointerPoint(-100f, 30f, 1.0, PointerButton.Primary)));
            Assert.Equal(0, editor.ActiveFieldIndex);
        }

        [Fact]
        public void 区间编辑器_Min大于Max禁止提交_有效才允许()
        {
            var scene = new TestScene(new LegTestHost(220, 60, 1f));
            var editor = new RangeEditor(string.Empty, "10, 90");
            scene.Stack.AddAt(editor, new SKRect(0, 0, 220, 60));
            scene.Layout();
            string? committed = null;
            editor.ValueChanged += text => committed = text;

            string? rejection = null;
            editor.ValidationFailed += message => rejection = message;

            // 负对照：Min > Max 必须被校验挡住，绝不能写回，而且要说清为什么。
            editor.BeginEdit();
            editor.SetFieldText(0, "50");
            editor.SetFieldText(1, "20");
            editor.CommitEdit();
            Assert.Null(committed);
            Assert.NotNull(rejection);
            Assert.True(rejection!.IndexOf("Min", StringComparison.Ordinal) >= 0);

            // 校验失败后字段回滚到已提交值，不让非法文本赖在格子里。
            Assert.Equal("10", editor.GetFieldText(0));
            Assert.Equal("90", editor.GetFieldText(1));

            // 正对照：重新进入编辑、给出合法区间，应当放行写回。
            editor.BeginEdit();
            editor.SetFieldText(0, "50");
            editor.SetFieldText(1, "99");
            editor.CommitEdit();
            Assert.Equal("50, 99", committed);
        }

        [Fact]
        public void 矩形编辑器_四个字段都拆出来()
        {
            var scene = new TestScene(new LegTestHost(220, 60, 1f));
            var editor = new RectangleEditor(string.Empty, "1, 2, 3, 4");
            scene.Stack.AddAt(editor, new SKRect(0, 0, 220, 60));
            scene.Layout();

            Assert.Equal(4, editor.FieldCount);
            Assert.Equal("1", editor.GetFieldText(0));
            Assert.Equal("2", editor.GetFieldText(1));
            Assert.Equal("3", editor.GetFieldText(2));
            Assert.Equal("4", editor.GetFieldText(3));
        }

        [Fact]
        public void 数值字段_非法文本提交被拒并报错()
        {
            using var scene = NewScene(out var editor, "3, 4", false);
            string? committed = null;
            string? rejection = null;
            editor.ValueChanged += text => committed = text;
            editor.ValidationFailed += message => rejection = message;

            editor.BeginEdit();
            editor.SetFieldText(0, "abc");
            editor.CommitEdit();

            // 负对照：IsNumber 若没人消费，"abc, 4" 就会一路写回模型。
            Assert.Null(committed);
            Assert.NotNull(rejection);
            Assert.Equal("3", editor.GetFieldText(0));
        }

        [Fact]
        public void 数值字段_输入只收数值字符_逗号被挡()
        {
            using var scene = NewScene(out var editor, "3, 4", false);
            editor.BeginEdit();

            // 逗号会让 CombinedText 被 SplitComma 拆成三段，字段与值全部错位。
            Assert.False(editor.OnTextInput("a,b"));
            Assert.Equal("3", editor.GetFieldText(0));

            // 正对照：数值字符照收（含科学计数法要用的 e）。
            Assert.True(editor.OnTextInput("5e"));
            Assert.True(editor.GetFieldText(0).IndexOf("5e", StringComparison.Ordinal) >= 0);
        }

        [Fact]
        public void 失焦即提交_未决编辑不丢值()
        {
            using var scene = NewScene(out var editor, "3, 4", false);
            string? committed = null;
            editor.ValueChanged += text => committed = text;

            editor.BeginEdit();
            editor.SetFieldText(0, "8");
            editor.FocusOut();

            // 负对照：没有 OnFocusOut 的实现，改完直接点走这一笔就没了。
            Assert.Equal("8, 4", committed);
            Assert.False(editor.IsEditing);
        }

        [Fact]
        public void 编辑态焦点框与光标_不依赖编辑器自己的焦点()
        {
            // 网格里焦点永远在网格上，编辑器 IsFocused 恒为 false。
            // 旧门控写的是 IsFocused && _editing，于是焦点框与光标一次都画不出来
            // ——2026-11-04 在 TextEditor 上刚修过同一个坑。
            using var rest = NewScene(out var idle, "3, 4", false);
            Assert.False(idle.IsFocused);
            rest.Layout();
            int idleInk = CountInk(rest.Host);
            Assert.True(idleInk > 0, "未编辑态连文字都没画出来，这条像素用例没有区分度");

            using var active = NewScene(out var editor, "3, 4", false);
            Assert.False(editor.IsFocused);
            editor.BeginEdit();
            active.Layout();

            int editingInk = CountInk(active.Host);
            Assert.True(editingInk > idleInk,
                "进编辑态后墨点没有增加：焦点框/光标又被 IsFocused 门控吃掉了（静止 " + idleInk + " / 编辑 " + editingInk + "）");
        }

        [Fact]
        public void 向量编辑器_两个浮点字段拆分与提交()
        {
            var scene = new TestScene(new LegTestHost(220, 60, 1f));
            var editor = new VectorEditor(string.Empty, "1.25, -3.5");
            scene.Stack.AddAt(editor, new SKRect(0, 0, 220, 60));
            scene.Layout();
            string? committed = null;
            editor.ValueChanged += text => committed = text;

            Assert.Equal(2, editor.FieldCount);
            Assert.Equal("1.25", editor.GetFieldText(0));
            Assert.Equal("-3.5", editor.GetFieldText(1));

            editor.BeginEdit();
            editor.SetFieldText(1, "9.75");
            editor.CommitEdit();
            Assert.Equal("1.25, 9.75", committed);
        }

        /// <summary>数整块表面上的非白像素（阈值与内核测试一致）。</summary>
        private static int CountInk(LegTestHost host)
        {
            SKPixmap? pixmap = host.PeekPixels();
            if (pixmap == null) return 0;
            int count = 0;
            for (int y = 0; y < pixmap.Height; y++)
            {
                for (int x = 0; x < pixmap.Width; x++)
                {
                    SKColor c = pixmap.GetPixelColor(x, y);
                    if (c.Red <= 247 || c.Green <= 247 || c.Blue <= 247) count++;
                }
            }

            return count;
        }
    }
}
