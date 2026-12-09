// 增量七：字体编辑器的内核验收。
//
// 负对照（关掉机制必 FAIL）：
//   · 去掉字号 > 0 校验 → "0" 会被写回；
//   · 去掉样式白名单 → "Weird" 会被写回；
//   · 去掉三段检查 → 族名带逗号会把字段与值全部错位；
//   · 去掉族名非空检查 → 空族名会被写回；
//   · 去掉回滚 → 校验失败后格子里留着非法文本而模型是旧值。
//
// 另有一条**交叉验证**：内核侧 FontEditor.TryParseStyleLocal 与模型层
// FontSpec.TryParseStyle / TryParse 必须对同一批文本给出完全相同的判定。
// 这两份解析各在一层（OODD.Ui 不许引用属性模型层），漂移了就是"界面放行、模型拒收"。

using System;
using Xunit;
using OODD.PropertyModel;
using OODD.Ui.Editors;

namespace OODD.Ui.Tests.Editors
{
    /// <summary>字体编辑器的验收用例。</summary>
    public class FontEditorTests
    {
        private const string Initial = "sans-serif, 12, Regular";

        private static FontEditor NewEditor(string display = Initial)
        {
            return new FontEditor("字体", display);
        }

        /// <summary>把三段式文本填进字段并提交，返回是否真的发生了写回。</summary>
        private static string? Commit(string display, Action<FontEditor>? mutate, out string? error)
        {
            var editor = NewEditor(display);
            string? committed = null;
            string? failure = null;
            editor.ValueChanged += text => committed = text;
            editor.ValidationFailed += message => failure = message;

            editor.BeginEdit();
            if (mutate != null) mutate(editor);
            editor.CommitEdit();

            error = failure;
            return committed;
        }

        [Fact]
        public void ShowValue_把三段文本拆进各字段()
        {
            var editor = NewEditor("Segoe UI, 14.5, Bold Italic");

            Assert.Equal("Segoe UI", editor.GetFieldText(0));
            Assert.Equal("14.5", editor.GetFieldText(1));
            Assert.Equal("Bold Italic", editor.GetFieldText(2));
        }

        [Fact]
        public void 合法修改_拼成三段文本写回()
        {
            string? committed = Commit(Initial, e =>
            {
                e.SetFieldText(0, "Segoe UI");
                e.SetFieldText(1, "16");
                e.SetFieldText(2, "Bold Italic");
            }, out string? error);

            Assert.Null(error);
            Assert.Equal("Segoe UI, 16, Bold Italic", committed);
        }

        [Fact]
        public void 字号为零或负数被拒且字段回滚()
        {
            var editor = NewEditor();
            string? committed = null;
            string? error = null;
            editor.ValueChanged += text => committed = text;
            editor.ValidationFailed += message => error = message;

            editor.BeginEdit();
            editor.SetFieldText(1, "0");
            editor.CommitEdit();

            Assert.Null(committed);
            Assert.False(string.IsNullOrEmpty(error), "校验失败必须给出用户能看懂的原因");
            Assert.Equal("12", editor.GetFieldText(1));    // 回滚，不留非法文本

            // 正对照：改成合法字号必须放行。
            editor.BeginEdit();
            editor.SetFieldText(1, "13");
            editor.CommitEdit();
            Assert.Equal("sans-serif, 13, Regular", committed);
        }

        [Fact]
        public void 字号非数值被基类数值校验拦下()
        {
            string? committed = Commit(Initial, e => e.SetFieldText(1, "abc"), out string? error);

            Assert.Null(committed);
            Assert.Contains("字号", error ?? string.Empty, StringComparison.Ordinal);
        }

        [Fact]
        public void 未知样式被拒且报错()
        {
            string? committed = Commit(Initial, e => e.SetFieldText(2, "Weird"), out string? error);

            Assert.Null(committed);
            Assert.Contains("样式", error ?? string.Empty, StringComparison.Ordinal);
        }

        [Fact]
        public void 空族名被拒()
        {
            string? committed = Commit(Initial, e => e.SetFieldText(0, ""), out string? error);

            Assert.Null(committed);
            Assert.Contains("族名", error ?? string.Empty, StringComparison.Ordinal);
        }

        [Fact]
        public void 族名带逗号会把段数撑破而被拒()
        {
            string? committed = Commit(Initial, e => e.SetFieldText(0, "A,B"), out string? error);

            Assert.Null(committed);
            Assert.Contains("三段", error ?? string.Empty, StringComparison.Ordinal);
        }

        [Fact]
        public void 只读格拒一切改动()
        {
            var editor = NewEditor();
            editor.IsReadOnly = true;
            string? committed = null;
            editor.ValueChanged += text => committed = text;

            editor.BeginEdit();
            editor.SetFieldText(1, "20");
            editor.CommitEdit();

            Assert.Null(committed);
        }

        [Fact]
        public void 内核与模型层的样式解析逐字一致()
        {
            string[] samples =
            {
                "Regular", "Bold", "Italic", "Bold Italic",
                "regular", "bold italic", "Italic Bold",
                "Weird", "", "  Bold  ", null!,
            };

            for (int i = 0; i < samples.Length; i++)
            {
                string sample = samples[i];
                bool a = FontEditor.TryParseStyleLocal(sample, out bool boldA, out bool italicA);
                bool b = FontSpec.TryParseStyle(sample, out bool boldB, out bool italicB);
                Assert.Equal(b, a);
                Assert.Equal(boldB, boldA);
                Assert.Equal(italicB, italicA);
            }
        }

        [Fact]
        public void 内核校验与模型层解析对同一批三段文本判定一致()
        {
            string[] samples =
            {
                "sans-serif, 12, Regular",
                "Segoe UI, 14.5, Bold Italic",
                "sans-serif, 0, Regular",
                "sans-serif, -2, Bold",
                "sans-serif, abc, Bold",
                "sans-serif, 12, Weird",
                ", 12, Regular",
                "sans-serif, 12, bold italic",
            };

            for (int i = 0; i < samples.Length; i++)
            {
                string sample = samples[i];
                FontSpec parsed;
                bool modelAccepts = FontSpec.TryParse(sample, out parsed);

                string[] parts = sample.Split(',');
                Commit(sample, e =>
                {
                    for (int f = 0; f < parts.Length && f < 3; f++) e.SetFieldText(f, parts[f].Trim());
                }, out string? error);

                // 样本本身就是上一次提交值，没改动时脏值闸门不会发 ValueChanged，
                // 所以「编辑器接不接受」只能看校验有没有报错——
                // 拿 committed 是否为 null 判会恒真，那就是假断言。
                bool editorAccepts = string.IsNullOrEmpty(error);
                Assert.True(modelAccepts == editorAccepts,
                    "样本 \"" + sample + "\" 在两层的判定不一致");
            }
        }
    }
}
