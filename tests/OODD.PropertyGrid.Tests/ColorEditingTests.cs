// 颜色的端到端验收：网格 → 会话 → 根对象。
//
// 断言的是**根对象上的属性值**，不是编辑器的显示——
// 显示对了但没写回，是这一类缺陷最常见的藏身处。
//
// 每条都带负对照：
//   · 走专用编辑器 → 对照字符串属性仍然走普通文本框（没被颜色分支误伤）；
//   · 写回 → 对照显示文本与模型层的格式化口径一致；
//   · Alpha 单独调 → 对照 RGB 三通道一个都没动。

using System;
using System.Drawing;
using SkiaSharp;
using OODD.PropertyModel;
using OODD.Ui;
using OODD.Ui.Editors;
using Xunit;

namespace OODD.PropertyGrid.Tests
{
    /// <summary>颜色的端到端验收用例。</summary>
    public sealed class ColorEditingTests
    {
        private static PropertyPath PathOf(string name)
        {
            return PropertyPath.Root.AppendName(name);
        }

        [Fact]
        public void 颜色属性用颜色编辑器_字符串属性仍然走文本框()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model);
            harness.Render();

            var editor = harness.Grid.GetEditor(PathOf("Tint"));
            Assert.IsType<ColorEditor>(editor);

            // 负对照：普通字符串属性没有被颜色分支误伤。
            Assert.IsType<TextEditor>(harness.Grid.GetEditor(PathOf("Name")));
        }

        [Fact]
        public void 改颜色真的写回根对象()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model);
            harness.Render();

            var editor = (ColorEditor)harness.Grid.GetEditor(PathOf("Tint"))!;
            Assert.Equal(Color.FromArgb(255, 32, 64, 128), model.Tint);

            Assert.True(editor.SetColor(new SKColor(255, 0, 0)));

            // 断言的是根对象上的属性值。
            Assert.Equal(Color.FromArgb(255, 255, 0, 0), model.Tint);
            Assert.False(harness.Grid.HasError);
        }

        [Fact]
        public void 调Alpha只动Alpha通道_RGB原样保留()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model);
            harness.Render();

            var editor = (ColorEditor)harness.Grid.GetEditor(PathOf("Tint"))!;

            Assert.True(editor.SetAlpha(0x80));

            // 正对照：alpha 真的写回去了。
            Assert.Equal(0x80, model.Tint.A);

            // 负对照：RGB 三通道一个都没动。
            // "SetAlpha 顺手把颜色重置了"这一条必 FAIL。
            Assert.Equal(32, model.Tint.R);
            Assert.Equal(64, model.Tint.G);
            Assert.Equal(128, model.Tint.B);
        }

        [Fact]
        public void 显示文本与模型层的格式化口径一致()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model);
            harness.Render();

            var editor = (ColorEditor)harness.Grid.GetEditor(PathOf("Tint"))!;

            // 负对照：编辑器自己拼一套格式，复制出来的文本与模型里的值就对不上。
            Assert.Equal(PropertyValueConverter.Format(model.Tint), editor.HexText);
            Assert.Equal("#ff204080", editor.HexText);
        }

        [Fact]
        public void 颜色显示不是空白()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model);
            harness.Render();

            var editor = (ColorEditor)harness.Grid.GetEditor(PathOf("Tint"))!;

            Assert.NotEqual(string.Empty, editor.HexText);
        }
    }
}
