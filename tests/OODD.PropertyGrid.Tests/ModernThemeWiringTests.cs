using System;
using System.IO;
using System.Text;
using Xunit;

namespace OODD.PropertyGrid.Tests
{
    /// <summary>第二十五批：现代主题必须真的从七条样例宿主腿挂进来，不能只躺在内核里。</summary>
    public sealed class ModernThemeWiringTests
    {
        [Theory]
        [InlineData("Wpf-SampleWindow.cs")]
        [InlineData("Avalonia-SampleWindow.cs")]
        [InlineData("WinForms-SampleForm.cs")]
        [InlineData("Eto-Program.cs")]
        [InlineData("Maui-SamplePage.cs")]
        [InlineData("WinUi-MainWindow.cs")]
        [InlineData("Uno-App.cs")]
        public void SampleShell_UsesModernTheme(string file)
        {
            string code = StripCommentsAndStrings(Shell(Path.Combine("Samples", file)));
            Assert.Contains("UseModernTheme()", code);
        }

        /// <summary>第二十六批：七条样例腿的外壳配色必须同源于 UiShellPalette，不能各写魔数。</summary>
        [Theory]
        [InlineData("Wpf-SampleWindow.cs")]
        [InlineData("Avalonia-SampleWindow.cs")]
        [InlineData("WinForms-SampleForm.cs")]
        [InlineData("Eto-Program.cs")]
        [InlineData("Maui-SamplePage.cs")]
        [InlineData("WinUi-MainWindow.cs")]
        [InlineData("Uno-App.cs")]
        public void SampleShell_UsesSharedDesignTokens(string file)
        {
            string code = StripCommentsAndStrings(Shell(Path.Combine("Samples", file)));
            Assert.Contains("UiShellPalette.", code);
            Assert.DoesNotContain("245, 247, 251", code);
            Assert.DoesNotContain("203, 213, 225", code);
        }

        [Fact]
        public void UiHostBase_ExposesTheModernThemeSwitch()
        {
            string code = StripCommentsAndStrings(Shell(Path.Combine("Core", "UiHostBase.cs")));
            Assert.Contains("public void UseModernTheme()", code);
            Assert.Contains("UiTheme.Modern()", code);
            Assert.Contains("Root.RequestFrame()", code);
        }

        /// <summary>第二十六批：令牌层必须真的被绘制层调用，不能只躺在 Theme 目录里当摆设。</summary>
        [Theory]
        [InlineData("PropertyGridWidget.cs")]
        [InlineData("UiValueEditor.cs")]
        public void 核心绘制_真的调用设计令牌层(string file)
        {
            string code = StripCommentsAndStrings(Shell(Path.Combine("Core", file)));
            Assert.Contains("UiDesignTokens.Resolve", code);
        }

        [Fact]
        public void 设计令牌层_四种交互态映射齐备()
        {
            string code = StripCommentsAndStrings(Shell(Path.Combine("Core", "UiDesignTokens.cs")));
            Assert.Contains("UiComponentState.Normal", code);
            Assert.Contains("UiComponentState.Hover", code);
            Assert.Contains("UiComponentState.Active", code);
            Assert.Contains("UiComponentState.Focused", code);
            Assert.Contains("UiComponentState.Disabled", code);
            Assert.Contains("UiTokenScale.FocusRingWidth", code);
        }

        [Fact]
        public void 网格与编辑器_消费状态令牌字段()
        {
            string grid = StripCommentsAndStrings(Shell(Path.Combine("Core", "PropertyGridWidget.cs")));
            string editor = StripCommentsAndStrings(Shell(Path.Combine("Core", "UiValueEditor.cs")));
            Assert.Contains("UiComponentState.Hover", grid);
            Assert.Contains("UiStatePalette", grid);
            Assert.Contains("ElevationShadowColor", grid);
            Assert.Contains("StateFocusRingColor", editor);
            Assert.Contains("UiComponentState.Disabled", editor);
        }

        private static string Shell(string relativePath)
        {
            string full = Path.Combine(AppContext.BaseDirectory, "Shell", relativePath);
            Assert.True(File.Exists(full), "源码壳没拷进测试输出：" + full);
            return File.ReadAllText(full);
        }

        // 源码级判据要剥注释/字符串：注释里写一行 UseModernTheme() 不能算真的接了线。
        private static string StripCommentsAndStrings(string text)
        {
            var sb = new StringBuilder(text.Length);
            int i = 0;
            bool line = false;
            bool block = false;
            bool str = false;
            bool verbatim = false;
            bool ch = false;

            while (i < text.Length)
            {
                char c = text[i];
                char next = i + 1 < text.Length ? text[i + 1] : '\0';

                if (line)
                {
                    if (c == '\n') { line = false; sb.Append('\n'); }
                    i++;
                    continue;
                }
                if (block)
                {
                    if (c == '*' && next == '/') { block = false; i += 2; }
                    else i++;
                    continue;
                }
                if (str)
                {
                    if (verbatim)
                    {
                        if (c == '"' && next == '"') { i += 2; continue; }
                        if (c == '"') { str = false; verbatim = false; }
                        i++;
                        continue;
                    }
                    if (c == '\\') { i += 2; continue; }
                    if (c == '"') str = false;
                    i++;
                    continue;
                }
                if (ch)
                {
                    if (c == '\\') { i += 2; continue; }
                    if (c == '\'') ch = false;
                    i++;
                    continue;
                }

                if (c == '/' && next == '/') { line = true; i += 2; continue; }
                if (c == '/' && next == '*') { block = true; i += 2; continue; }
                if (c == '@' && next == '"') { str = true; verbatim = true; i += 2; continue; }
                if (c == '"') { str = true; i++; continue; }
                if (c == '\'') { ch = true; i++; continue; }

                sb.Append(c);
                i++;
            }

            return sb.ToString();
        }
    }
}
