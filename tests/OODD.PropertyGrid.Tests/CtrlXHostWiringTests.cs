// U7 尾项：Ctrl+C / Ctrl+V 早在七腿接通，Ctrl+X（剪切）此前只有 Eto / MAUI 两腿派发。
//
// 判据性质：这五条腿的 OnKeyDown 是私有方法、按键翻译又依赖各自框架的事件对象，
// 无头环境驱动不了真按键；所以按 Eto / MAUI 两腿既有的 LayerBoundary / ShellSource
// 口径做**源码级接线判据**，语义判据在 ClipboardAndMultiValueTests.剪切_复制后把属性复位成默认值。
//
// 关机制必 FAIL：把任一腿的 X 分支注释掉（扫描器剥注释），对应用例立刻翻红，
// 而同一份源码里 C / V 两条正对照照绿——红的是这一处接线，不是"文件没读到"。

using System;
using System.IO;
using System.Text;
using Xunit;

namespace OODD.PropertyGrid.Tests
{
    /// <summary>五条宿主腿的 Ctrl+X 是否都接到网格剪切。</summary>
    public sealed class CtrlXHostWiringTests
    {
        private static string Shell(string leg, string file)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Shell", leg, file);
            Assert.True(File.Exists(path), "壳层源码没拷进输出目录：" + path);
            return StripCommentsAndStrings(File.ReadAllText(path));
        }

        private static void AssertLeg(
            string leg,
            string file,
            string gateMarker,
            string xMarker,
            string dispatchMarker,
            string cMarker,
            string vMarker)
        {
            string code = Shell(leg, file);

            int gate = code.IndexOf(gateMarker, StringComparison.Ordinal);
            int x = code.IndexOf(xMarker, StringComparison.Ordinal);
            int dispatch = code.IndexOf(dispatchMarker, StringComparison.Ordinal);

            Assert.True(gate >= 0, leg + "：找不到 Ctrl 闸门 " + gateMarker);
            Assert.True(x >= 0, leg + "：Ctrl+X 分支没接上");
            Assert.True(gate < x, leg + "：X 分支不在 Ctrl 闸门内");
            Assert.True(dispatch >= 0 && dispatch > x, leg + "：X 分支没调到剪切包装方法");

            // 正对照：同一份源码里既有的 C / V 分支照样扫得到。
            Assert.True(code.IndexOf(cMarker, StringComparison.Ordinal) >= 0, leg + "：正对照 C 分支丢了");
            Assert.True(code.IndexOf(vMarker, StringComparison.Ordinal) >= 0, leg + "：正对照 V 分支丢了");

            // 包装方法体必须落到网格唯一的剪切 API，不许壳层自己取文本 / 改模型。
            Assert.True(code.IndexOf("_host.Grid.CutSelection()", StringComparison.Ordinal) >= 0,
                leg + "：剪切没有走网格 API");
        }

        [Fact]
        public void WinForms腿_CtrlX接到网格剪切()
        {
            AssertLeg("WinForms", "WinFormsPropertyGridControl.cs",
                "if (ctrl && !alt)", "key == Keys.X", "CutActiveCell(); e.Handled",
                "key == Keys.C", "key == Keys.V");
        }

        [Fact]
        public void Wpf腿_CtrlX接到网格剪切()
        {
            AssertLeg("Wpf", "WpfPropertyGridControl.cs",
                "if (ctrl && !alt)", "e.Key == Key.X", "CutActiveCell(); e.Handled",
                "e.Key == Key.C", "e.Key == Key.V");
        }

        [Fact]
        public void Avalonia腿_CtrlX接到网格剪切()
        {
            AssertLeg("Avalonia", "AvaloniaPropertyGridControl.cs",
                "if (ctrl)", "case Key.X:", "CutToClipboard();",
                "case Key.C:", "case Key.V:");
        }

        [Fact]
        public void WinUi腿_CtrlX接到网格剪切()
        {
            AssertLeg("WinUi", "WinUiPropertyGridControl.cs",
                "if (ctrl && !shift && !alt)", "raw == (int)VirtualKey.X", "TryCutActiveCell())",
                "raw == (int)VirtualKey.C", "raw == (int)VirtualKey.V");
        }

        [Fact]
        public void Uno腿_CtrlX接到网格剪切()
        {
            AssertLeg("Uno", "UnoPropertyGridControl.cs",
                "if (_ctrl)", "case VirtualKey.X:", "CutToClipboard();",
                "case VirtualKey.C:", "case VirtualKey.V:");
        }

        /// <summary>与 EtoLayerBoundaryTests 同一套扫描器：剥掉注释与字符串字面量，只留代码。</summary>
        /// <param name="text">源码。</param>
        /// <returns>代码。</returns>
        private static string StripCommentsAndStrings(string text)
        {
            var sb = new StringBuilder(text.Length);
            bool block = false, line = false, str = false, chr = false, verbatim = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                char n = i + 1 < text.Length ? text[i + 1] : '\0';
                if (line) { if (c == '\n') { line = false; sb.Append('\n'); } continue; }
                if (block) { if (c == '*' && n == '/') { block = false; i++; } continue; }
                if (str)
                {
                    if (!verbatim && c == '\\') { i++; continue; }
                    if (verbatim && c == '"' && n == '"') { i++; continue; }
                    if (c == '"') str = false;
                    continue;
                }
                if (chr) { if (c == '\\') { i++; continue; } if (c == '\'') chr = false; continue; }

                if (c == '/' && n == '/') { line = true; i++; continue; }
                if (c == '/' && n == '*') { block = true; i++; continue; }
                if (c == '@' && n == '"') { str = true; verbatim = true; i++; continue; }
                if (c == '"') { str = true; verbatim = false; continue; }
                if (c == '\'') { chr = true; continue; }
                sb.Append(c);
            }

            return sb.ToString();
        }
    }
}
