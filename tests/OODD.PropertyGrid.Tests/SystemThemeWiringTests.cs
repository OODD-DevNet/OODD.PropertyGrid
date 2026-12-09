// 0.32 批：七腿系统深浅色接线的「关机制必 FAIL」判据。
//
// 0.17.5 立项、0.21.4 完成范围评估的「七腿不同步系统深色」在本批接线：
// 基座 UiHostBase.FollowSystemTheme(IHostThemeProvider) 是纯 A 层握手胶水
// （provider 变化 → 控制器换主题 → 推 Root 并请求一帧）；
// 七条腿的 B 层各有一个桥类实现 IHostThemeProvider——「读系统深色 + 订阅平台事件」。
//
// 为什么是源码级：桥的 IsDark 来自注册表 / UISettings / Application.RequestedTheme，
// 值取决于测试机器的系统主题，行为断言不稳定；平台事件是否真的触发更是只能真机验。
// 所以本文件只钉住**接线完备**这套不随机器变的事实：
//   ① 每条腿的桥实现 IHostThemeProvider、真的调 FollowSystemTheme、退订路径存在；
//   ② 每条腿的桥用自己平台的主题 API 订阅变化（关机制：删掉订阅该腿必红）；
//   ③ 每条腿的控件有 UseSystemTheme 入口、构造自家桥、销毁时释放桥；
//   ④ 基座握手胶水真实存在（SyncFrom + ApplyTo，不是空壳）。
//
// 行为边界（诚实记录）：FollowSystemTheme 的无头行为断言需要基座测试宿主
// （抽象成员多，本批不造）；控制器 SyncFrom/ApplyTo 两端的行为由内核
// UiThemeController 既有测试覆盖；平台事件真触发、开着弹层中途变色是否跟着换，归 U11。
// 默认不启用（默认主题仍是 UiTheme.Light()，旧截图门禁与调用方不受影响）。

using System;
using System.IO;
using System.Text;
using Xunit;

namespace OODD.PropertyGrid.Tests
{
    /// <summary>七腿系统深浅色桥与基座握手胶水的接线判据。</summary>
    public sealed class SystemThemeWiringTests
    {
        private static string Shell(string file)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Shell", file);
            Assert.True(System.IO.File.Exists(path), "接线判据需要的源码没拷进输出目录：" + path);
            return StripCommentsAndStrings(System.IO.File.ReadAllText(path));
        }

        [Theory]
        [InlineData("WinForms", "WinForms\\WinFormsSystemThemeBridge.cs", "WinForms\\WinFormsPropertyGridControl.cs", "SystemEvents.UserPreferenceChanged")]
        [InlineData("Wpf", "Wpf\\WpfSystemThemeBridge.cs", "Wpf\\WpfPropertyGridControl.cs", "SystemEvents.UserPreferenceChanged")]
        [InlineData("Eto", "Eto\\EtoSystemThemeBridge.cs", "Eto\\EtoPropertyGridControl.cs", "SystemEvents.UserPreferenceChanged")]
        [InlineData("Avalonia", "Avalonia\\AvaloniaSystemThemeBridge.cs", "Avalonia\\AvaloniaPropertyGridControl.cs", "ActualThemeVariantChanged")]
        [InlineData("Maui", "Maui\\MauiSystemThemeBridge.cs", "Maui\\MauiPropertyGridControl.cs", "RequestedThemeChanged")]
        [InlineData("WinUi", "WinUi\\WinUiSystemThemeBridge.cs", "WinUi\\WinUiPropertyGridControl.cs", "ColorValuesChanged")]
        [InlineData("Uno", "Uno\\UnoSystemThemeBridge.cs", "Uno\\UnoPropertyGridControl.cs", "ColorValuesChanged")]
        public void 七腿桥_实现提供者_订阅自家平台事件_控件有入口并释放(
            string leg, string bridgeFile, string controlFile, string platformApi)
        {
            string bridge = Shell(bridgeFile);
            string control = Shell(controlFile);

            // ① 桥实现提供者，握手真的落在基座胶水上。
            Assert.True(bridge.IndexOf("IHostThemeProvider", StringComparison.Ordinal) >= 0,
                leg + " 桥没有实现 IHostThemeProvider");
            Assert.True(bridge.IndexOf("FollowSystemTheme(this)", StringComparison.Ordinal) >= 0,
                leg + " 桥没有把自身交给基座握手（关机制：删掉握手该腿必红）");

            // ② 平台主题 API 的订阅真的存在。
            Assert.True(bridge.IndexOf(platformApi, StringComparison.Ordinal) >= 0,
                leg + " 桥没有订阅平台主题 API " + platformApi + "（关机制：删掉订阅该腿必红）");
            Assert.True(bridge.IndexOf(" -= ", StringComparison.Ordinal) >= 0,
                leg + " 桥没有退订路径：全局事件不退订会把控件钉在内存里");

            // ③ 控件入口、构造自家桥、销毁释放。
            Assert.True(control.IndexOf("UseSystemTheme()", StringComparison.Ordinal) >= 0,
                leg + " 控件没有 UseSystemTheme 入口（关机制：删掉入口该腿必红）");
            Assert.True(control.IndexOf("new " + leg + "SystemThemeBridge(_host)", StringComparison.Ordinal) >= 0,
                leg + " 控件没有构造自家的系统主题桥");
            Assert.True(control.IndexOf("_systemTheme?.Dispose()", StringComparison.Ordinal) >= 0,
                leg + " 控件销毁时没有释放系统主题桥");
        }

        [Fact]
        public void 基座握手胶水_真的做同步与推送_不是空壳()
        {
            string baseHost = Shell("Core\\UiHostBase.cs");

            Assert.True(baseHost.IndexOf("public void FollowSystemTheme(IHostThemeProvider provider)", StringComparison.Ordinal) >= 0,
                "基座没有 FollowSystemTheme(IHostThemeProvider) 签名（关机制：删掉签名该用例必红）");
            Assert.True(baseHost.IndexOf("_themeController.SyncFrom(provider)", StringComparison.Ordinal) >= 0,
                "握手没有先 SyncFrom：provider 的当前状态不会生效");
            Assert.True(baseHost.IndexOf("ApplyTo(Root)", StringComparison.Ordinal) >= 0,
                "握手没有 ApplyTo(Root)：主题换不出内核");
            Assert.True(baseHost.IndexOf("ThemeChanged += OnFollowedThemeChanged", StringComparison.Ordinal) >= 0,
                "握手没有订阅控制器的 ThemeChanged：provider 后续变化不会推给 Root");
        }

        /// <summary>
        /// 0.33 批：0.21.4 点名的 Uno 外壳两处硬编码白——弹层内容背景与下拉行底色，
        /// 深色下必白。收编到 UiTheme 的 SurfaceColor / StateActiveColor / LabelColor 后，
        /// 源码里不能再出现 Microsoft.UI.Colors.White / Black。
        /// </summary>
        [Fact]
        public void Uno原生外壳_不再有硬编码白黑()
        {
            string uno = Shell("Uno\\UnoPropertyGridControl.cs");

            Assert.True(uno.IndexOf("Microsoft.UI.Colors.White", StringComparison.Ordinal) < 0,
                "Uno 弹层/下拉仍有硬编码白（关机制：把 SurfaceColor 改回 Colors.White 该用例必红）");
            Assert.True(uno.IndexOf("Microsoft.UI.Colors.Black", StringComparison.Ordinal) < 0,
                "Uno 下拉文字仍有硬编码黑");
            Assert.True(uno.IndexOf("_host.Root.Theme.SurfaceColor", StringComparison.Ordinal) >= 0,
                "Uno 弹层表面没有跟随内核主题 SurfaceColor");
            Assert.True(uno.IndexOf("ToPlatform(", StringComparison.Ordinal) >= 0,
                "正对照——SKColor → 平台色转换丢了");
        }

        /// <summary>与 SearchIndexWiringTests 同一套扫描器：剥掉注释与字符串字面量，只留代码。</summary>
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
