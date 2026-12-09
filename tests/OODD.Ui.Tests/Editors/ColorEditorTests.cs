// 颜色编辑器的验收。
//
// 每条机制都配了负对照：
//   · 色块像素 → 正对照取像素比数值；负对照改色后像素必须变。
//     如果色块画的是"大概是这个颜色"（混合、近似、拿主题色凑），
//     像素比对这一行必 FAIL。
//   · Hex 双向 → 打字与挑色两条路都要落到同一个规范形式。
//   · Alpha 单独可调 → 调 Alpha 时 RGB 三通道一个都不许动。
//   · 脏值闸门 → 值没变不发事件。
//
// 一条容易踩的坑：SKSurface 用的是 **Premul** 预乘 alpha。
// 取像素拿到的 RGBA 是预乘后的值，alpha < 255 时 RGB 会被按比例缩小。
// 所以像素比对只在 alpha = 255 时做严格断言；alpha 另有一条断言比对 alpha 通道。

using System;
using System.Collections.Generic;
using SkiaSharp;
using Xunit;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Editors;
using OODD.Ui.Input;
using OODD.Ui.Tests.Input;

namespace OODD.Ui.Tests.Editors
{
    /// <summary>颜色编辑器的验收用例。</summary>
    public class ColorEditorTests
    {
        /// <summary>被测场景：编辑器 + 场景。</summary>
        private sealed class Fixture : IDisposable
        {
            internal Fixture(string initial)
            {
                Scene = new TestScene(new LegTestHost());
                Editor = new ColorEditor("色", initial);
                Scene.Stack.AddAt(Editor, new SKRect(0f, 0f, 160f, 20f));
                Scene.Layout();
            }

            internal ColorEditor Editor { get; }

            internal TestScene Scene { get; }

            public void Dispose()
            {
                Scene.Dispose();
            }
        }

        /// <summary>取场景里某一点的像素颜色。</summary>
        private static SKColor PixelAt(TestScene scene, float x, float y)
        {
            SKPixmap? pixels = scene.Host.PeekPixels();
            Assert.NotNull(pixels);
            return pixels!.GetPixelColor((int)x, (int)y);
        }

        [Fact]
        public void SwatchPixels_EqualTheColorExactly()
        {
            using Fixture f = new Fixture("#ff204080");

            // 重画一帧，让色块真的落到像素上。
            f.Scene.Layout();

            SKRect swatch = f.Editor.SwatchBounds;
            float cx = swatch.Left + swatch.Width * 0.5f;
            float cy = swatch.Top + swatch.Height * 0.5f;
            SKColor pixel = PixelAt(f.Scene, cx, cy);

            // 正对照：屏幕上那一块像素**就是**颜色值。
            // 画成近似色、混合色、主题色，这里必 FAIL。
            Assert.Equal(0x20, pixel.Red);
            Assert.Equal(0x40, pixel.Green);
            Assert.Equal(0x80, pixel.Blue);
            Assert.Equal(0xff, pixel.Alpha);
        }

        [Fact]
        public void ChangingTheColor_ChangesTheSwatchPixels()
        {
            using Fixture f = new Fixture("#ff000000");

            f.Scene.Layout();
            SKRect swatch = f.Editor.SwatchBounds;
            float cx = swatch.Left + swatch.Width * 0.5f;
            float cy = swatch.Top + swatch.Height * 0.5f;

            SKColor before = PixelAt(f.Scene, cx, cy);
            Assert.Equal(0x00, before.Red);

            // 负对照：改色之后像素必须变。
            // 色块画的是"上一次的颜色"或者根本没接上值，这两行必 FAIL。
            Assert.True(f.Editor.SetColor(new SKColor(0x00, 0xff, 0x00)));
            f.Scene.Layout();

            SKColor after = PixelAt(f.Scene, cx, cy);
            Assert.Equal(0x00, after.Red);
            Assert.Equal(0xff, after.Green);
            Assert.Equal(0x00, after.Blue);
        }

        [Fact]
        public void 色块不再盖住正文_插入符起点让出整条色块()
        {
            using Fixture f = new Fixture("#ff204080");
            f.Scene.Layout();

            SKRect swatch = f.Editor.SwatchBounds;
            Assert.True(swatch.Width > 0f, "取证前提：色块几何可得，Width=" + swatch.Width);

            // 插入符在缓冲区下标 0 的 x 就是正文起点（ColorEditor 左对齐）。
            // 机制关掉（ValueInsetLeft 恒 0）时正文回到 Bounds.Left+4，正好在色块底下——
            // "#" 和第一位十六进制被色块整体盖掉，这条必红。
            // 把插入符送到下标 0：CaretLogicalRect 报的是"插入符在哪"，
            // 默认停在整个文本末尾；而 Home 键只在编辑态生效，先 BeginEdit 再归零，
            // 少了任何一步测到的都不是正文起点（负对照当初就是这样空转的）。
            f.Editor.BeginEdit();
            f.Editor.OnKey(new KeyInfo(KeyAction.Home));
            SKRect caret = f.Editor.CaretLogicalRect;
            Assert.True(caret.Left >= swatch.Right - 0.5f,
                "正文起点 Left=" + caret.Left.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
                + " 色块 Right=" + swatch.Right.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
                + "：开头字符被色块盖住，用户看到的不是完整 Hex");
        }

        [Fact]
        public void Alpha_IsAdjustableOnItsOwn_WithoutTouchingRgb()
        {
            using Fixture f = new Fixture("#ff204080");
            ColorEditor editor = f.Editor;

            // 正对照：Alpha 单独可调。
            Assert.True(editor.SetAlpha(0x80));
            Assert.Equal(0x80, editor.Alpha);

            // 负对照：RGB 三通道一个都没动。
            // "SetAlpha 顺手把颜色重置了"或"SetAlpha 走的是整值替换"，这三行必 FAIL。
            Assert.Equal(0x20, editor.Color.Red);
            Assert.Equal(0x40, editor.Color.Green);
            Assert.Equal(0x80, editor.Color.Blue);

            // 边界：0 与 255 都得夹得住。
            Assert.True(editor.SetAlpha(-10));
            Assert.Equal(0, editor.Alpha);
            Assert.True(editor.SetAlpha(999));
            Assert.Equal(255, editor.Alpha);
        }

        [Fact]
        public void AlphaBar_Drag_SetsAlphaAndKeepsRgb()
        {
            using Fixture f = new Fixture("#ff204080");
            ColorEditor editor = f.Editor;
            f.Scene.Layout();

            SKRect bar = editor.AlphaBarBounds;
            Assert.True(bar.Width > 0f);
            Assert.True(bar.Height > 0f);

            // 点在条的正中间 → alpha 约 128。
            float midX = bar.Left + bar.Width * 0.5f;
            float midY = bar.Top + bar.Height * 0.5f;
            Assert.True(editor.BeginAlphaDrag(new PointerPoint(midX, midY, 96d)));
            Assert.InRange(editor.Alpha, 120, 136);

            // 负对照：拖 Alpha 不许动 RGB。
            Assert.Equal(0x20, editor.Color.Red);
            Assert.Equal(0x40, editor.Color.Green);
            Assert.Equal(0x80, editor.Color.Blue);

            // 拖到最左 → alpha 归 0。
            Assert.True(editor.ContinueAlphaDrag(new PointerPoint(bar.Left, midY, 96d)));
            Assert.Equal(0, editor.Alpha);

            editor.EndAlphaDrag();
        }

        [Fact]
        public void AlphaBar_Drag_OutsideTheBar_DoesNothing()
        {
            using Fixture f = new Fixture("#ff204080");
            ColorEditor editor = f.Editor;
            f.Scene.Layout();

            SKRect bar = editor.AlphaBarBounds;

            // 点在条外面：不是拖 Alpha，不许改值。
            Assert.False(editor.BeginAlphaDrag(new PointerPoint(bar.Left - 20f, bar.Top, 96d)));
            Assert.Equal(255, editor.Alpha);
        }

        [Fact]
        public void HexText_IsTheCanonicalForm_AfterPickingAColor()
        {
            using Fixture f = new Fixture("#ff000000");
            ColorEditor editor = f.Editor;

            // 挑调色板上的一个色 → Hex 文本跟着改。
            Assert.True(editor.PickSwatch(5));   // 第 5 号是纯红 (255,0,0)
            Assert.Equal("#ffff0000", editor.HexText);
            Assert.Equal(0xff, editor.Color.Red);
            Assert.Equal(0x00, editor.Color.Green);
            Assert.Equal(0x00, editor.Color.Blue);
        }

        [Fact]
        public void HexText_IsTheCanonicalForm_AfterTyping()
        {
            using Fixture f = new Fixture("#ff000000");
            ColorEditor editor = f.Editor;

            // 打字那条路：写短形式，刷新后归一成八位形式。
            // "#abc" 每位自己复制一份 → "#aabbcc"（与模型层同一口径）。
            editor.ShowValue(null, "#abc");
            Assert.Equal("#ffaabbcc", editor.HexText);
        }

        [Fact]
        public void PickingAColor_KeepsTheCurrentAlpha()
        {
            using Fixture f = new Fixture("#ff000000");
            ColorEditor editor = f.Editor;

            Assert.True(editor.SetAlpha(0x40));

            // 负对照：挑一个颜色不该把用户的透明度悄悄抹掉。
            // "SetColor 顺手把 alpha 重置成 255"这里必 FAIL。
            Assert.True(editor.PickSwatch(5));
            Assert.Equal(0x40, editor.Alpha);
            Assert.Equal("#40ff0000", editor.HexText);
        }

        [Fact]
        public void WritingTheSameColor_SendsNoEvent()
        {
            using Fixture f = new Fixture("#ff000000");
            ColorEditor editor = f.Editor;
            List<string?> events = new List<string?>();
            editor.ValueChanged += v => events.Add(v);

            // 脏值闸门：同一个颜色再设一次，不发事件。
            // 不设闸门的写法这里会多出一条事件。
            Assert.False(editor.SetColor(new SKColor(0x00, 0x00, 0x00)));
            Assert.False(editor.SetAlpha(255));
            Assert.Empty(events);

            // 真的变了才发。
            Assert.True(editor.SetColor(new SKColor(0x00, 0xff, 0x00)));
            Assert.Single(events);
        }

        [Fact]
        public void ReadOnly_RejectsEveryChange()
        {
            using Fixture f = new Fixture("#ff000000");
            ColorEditor editor = f.Editor;
            editor.IsReadOnly = true;

            // 只读格：色块、Alpha 一个都不许动。
            Assert.False(editor.SetColor(new SKColor(0xff, 0x00, 0x00)));
            Assert.False(editor.SetAlpha(0x10));
            Assert.Equal(0x00, editor.Color.Red);
            Assert.Equal(255, editor.Alpha);
        }

        [Fact]
        public void NonHexInput_IsRejectedAtTheInputGate()
        {
            using Fixture f = new Fixture("#ff000000");
            ColorEditor editor = f.Editor;

            // 颜色名不收："red" 在不同运行时上解析结果不一样。
            Assert.False(editor.OnTextInput("red"));
            Assert.False(editor.OnTextInput("z"));
            Assert.True(editor.OnTextInput("a"));
        }

        [Fact]
        public void Parsing_AcceptsThreeSixAndEightDigitForms()
        {
            SKColor color;
            byte alpha;

            Assert.True(ColorEditor.ParseHex("#abc", out color, out alpha));
            Assert.Equal(0xaa, color.Red);
            Assert.Equal(0xbb, color.Green);
            Assert.Equal(0xcc, color.Blue);
            Assert.Equal(255, alpha);

            Assert.True(ColorEditor.ParseHex("#204080", out color, out alpha));
            Assert.Equal(0x20, color.Red);
            Assert.Equal(255, alpha);

            Assert.True(ColorEditor.ParseHex("#80204080", out color, out alpha));
            Assert.Equal(0x80, alpha);
            Assert.Equal(0x20, color.Red);

            // 长度不对一律失败。
            Assert.False(ColorEditor.ParseHex("#12345", out color, out alpha));
            Assert.False(ColorEditor.ParseHex("", out color, out alpha));
        }
    }
}
