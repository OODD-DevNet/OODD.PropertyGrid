// 第三十五批：键盘高亮在六条重量层宿主腿上的可见性接线。
//
// 0.37 批把方向键→内容高亮→ContentChanged 这条内链打通了，但六条腿的刷新回调
// 仍从开层时那份 PopupRequest.SelectedIndex 取行号——那是**已提交值快照**，
// 按语义键盘挪高亮时它不能动。于是"值语义对、画面停在旧行"。
// WinForms 免费正确：它直接调内核 PaintContent，画的就是内容里的高亮。
//
// 判据性质：重量层弹层窗口在 headless 下拿不到（XAML Popup / 二级窗口 / Drawable），
// 按 CtrlXHostWiringTests / PopupLifecycleHostWiringTests 的既有口径读拷进输出目录的
// 壳层源码，剥注释后切 OnPopupContentChanged 方法体：
//   ① 回调里必须问内核 DisplayedIndex（关机制：换回 request.SelectedIndex 必红）；
//   ② 正对照——原来那条"重画/重建行"的动作还在，证明读的是真回调不是空壳。
// 内核侧的高亮语义由 PopupLayerManagerTests.DisplayedIndex_* 两条行为用例守住。

using System;
using System.IO;
using System.Text;
using Xunit;

namespace OODD.PropertyGrid.Tests
{
    /// <summary>六腿重量层弹层在键盘挪高亮后是否真的把高亮画到新行。</summary>
    public sealed class PopupHighlightHostWiringTests
    {
        private const string Signature = "private void OnPopupContentChanged()";

        private static string Shell(string leg, string file)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Shell", leg, file);
            Assert.True(File.Exists(path), "壳层源码没拷进输出目录：" + path);
            return StripCommentsAndStrings(File.ReadAllText(path));
        }

        private static string Body(string code, string signature)
        {
            int at = code.LastIndexOf(signature, StringComparison.Ordinal);
            Assert.True(at >= 0, "找不到方法签名：" + signature);
            int open = code.IndexOf('{', at);
            Assert.True(open > at, "签名后面没有方法体：" + signature);

            int depth = 0;
            for (int i = open; i < code.Length; i++)
            {
                if (code[i] == '{') depth++;
                else if (code[i] == '}')
                {
                    depth--;
                    if (depth == 0) return code.Substring(open, i - open + 1);
                }
            }
            throw new InvalidOperationException("方法体没闭合：" + signature);
        }

        private static void AssertHighlight(string leg, string file, string redraw)
        {
            string body = Body(Shell(leg, file), Signature);

            Assert.True(body.IndexOf("DisplayedIndex", StringComparison.Ordinal) >= 0,
                leg + "：刷新回调没问内核当前高亮，画面会停在开层那一行（关机制：换回 SelectedIndex 必红）");
            Assert.True(body.IndexOf(redraw, StringComparison.Ordinal) >= 0,
                leg + "：正对照——重画/重建行动作丢了，读到的不是真刷新回调");
        }

        [Fact]
        public void Wpf腿_内容变化时画内核高亮()
        {
            AssertHighlight("Wpf", "WpfPropertyGridControl.cs", "BuildPopupContent(");
        }

        [Fact]
        public void Avalonia腿_内容变化时画内核高亮()
        {
            AssertHighlight("Avalonia", "AvaloniaPropertyGridControl.cs", "surface.Update(");
        }

        [Fact]
        public void Eto腿_内容变化时画内核高亮()
        {
            AssertHighlight("Eto", "EtoPropertyGridControl.cs", "popup.Refresh(");
        }

        [Fact]
        public void WinUi腿_内容变化时画内核高亮()
        {
            AssertHighlight("WinUi", "WinUiPopupLayerLogic.cs", "_window.InvalidateSurface(");
        }

        [Fact]
        public void Uno腿_内容变化时画内核高亮()
        {
            AssertHighlight("Uno", "UnoPropertyGridControl.cs", "BuildPopupRows(");
        }

        [Fact]
        public void Maui腿_内容变化时画内核高亮()
        {
            AssertHighlight("Maui", "MauiPropertyGridControl.cs", "popup.Refresh(");
        }

        /// <summary>与 PopupLifecycleHostWiringTests 同一套扫描器：剥掉注释与字符串字面量。</summary>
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
