// 第二十三批：宿主生命周期的弹层状态同步。
//
// 判据性质：Unloaded / DetachedFromVisualTree / Window.Destroying 这些回调是各框架的
// 私有事件处理器，headless 驱动不了真实卸载事件，所以按 CtrlXHostWiringTests 的
// 同一套「源码级接线判据」口径，从拷进输出目录的壳层源码里读事实。
//
// 关机制必 FAIL：把任一腿生命周期回调里的 _host.ClosePopup() 注释掉（扫描器剥注释），
// 对应用例立刻翻红；同一份回调里的 _host.CaptureLost() 正对照照绿——红的是这一处
// 接线，不是"文件没读到"。UiHostBase.Dispose() 那条同理，关掉 Events.Popups.Close() 必红。
//
// 为什么必须收内核层：UiEventHandler.OnCaptureLost() 对「开重量层引发的失焦」留一次
// 豁免（否则焦点进弹层窗口会把刚开的层自己收掉）。卸载路径只 BlurGrid + CaptureLost
// 会被这次豁免放过，而宿主关弹层窗口又有守卫挡住回灌 → 内核残留 IsOpen=true，
// 下一次点击被弹层吞掉；ColorPopupContent 这类 IPopupDismissAware 的 _popupOpen
// 也因为收不到 OnPopupDismissed 而永远复位不了。

using System;
using System.IO;
using System.Text;
using Xunit;

namespace OODD.PropertyGrid.Tests
{
    /// <summary>宿主卸载 / 失活时是否把内核弹层状态一并收掉。</summary>
    public sealed class PopupLifecycleHostWiringTests
    {
        private static string Shell(string leg, string file)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Shell", leg, file);
            Assert.True(File.Exists(path), "壳层源码没拷进输出目录：" + path);
            return StripCommentsAndStrings(File.ReadAllText(path));
        }

        /// <summary>把某个方法的大括号体切出来，接线必须落在这个回调里，不是文件里随便哪一行。</summary>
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

        private static void AssertLifecycle(string leg, string file, string signature)
        {
            string body = Body(Shell(leg, file), signature);

            Assert.True(body.IndexOf("_host.ClosePopup()", StringComparison.Ordinal) >= 0,
                leg + "：" + signature + " 没有收内核弹层（关机制：注释掉这行该用例必红）");

            // 正对照：捕获回滚原样保留，证明读到的是卸载回调、不是文件被换掉了。
            Assert.True(body.IndexOf("_host.CaptureLost()", StringComparison.Ordinal) >= 0,
                leg + "：正对照——卸载回调里的捕获回滚丢了");
        }

        [Fact]
        public void Avalonia腿_摘树时收内核弹层()
        {
            AssertLifecycle("Avalonia", "AvaloniaPropertyGridControl.cs",
                "protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)");
        }

        [Fact]
        public void Wpf腿_卸载时收内核弹层()
        {
            AssertLifecycle("Wpf", "WpfPropertyGridControl.cs",
                "private void OnControlUnloaded(object sender, RoutedEventArgs e)");
        }

        [Fact]
        public void Eto腿_卸载时收内核弹层()
        {
            AssertLifecycle("Eto", "EtoPropertyGridControl.cs",
                "private void OnUnLoad(object? sender, EventArgs e)");
        }

        [Fact]
        public void WinUi腿_卸载时收内核弹层()
        {
            AssertLifecycle("WinUi", "WinUiPropertyGridControl.cs",
                "private void OnControlUnloaded(object sender, RoutedEventArgs e)");
        }

        [Fact]
        public void Maui腿_窗口失活时收内核弹层()
        {
            AssertLifecycle("Maui", "MauiPropertyGridControl.cs",
                "private void OnWindowStopped(object? sender, EventArgs e)");
        }

        [Fact]
        public void Maui腿_窗口销毁时收内核弹层()
        {
            AssertLifecycle("Maui", "MauiPropertyGridControl.cs",
                "private void OnWindowDestroying(object? sender, EventArgs e)");
        }

        /// <summary>七条腿的终态都走 UiHostBase.Dispose()：一处收层，全腿兜住。</summary>
        [Fact]
        public void 内核宿主终态_Dispose收内核弹层()
        {
            string body = Body(Shell("Core", "UiHostBase.cs"), "public void Dispose()");

            Assert.True(body.IndexOf("Events.Popups.Close()", StringComparison.Ordinal) >= 0,
                "Dispose 只 HidePopup() 关宿主窗口的话，内核残留 IsOpen=true（关机制：注释掉这行该用例必红）");

            // 正对照：原生资源释放与宿主收窗通知都还在。
            Assert.True(body.IndexOf("Root.Dispose()", StringComparison.Ordinal) >= 0,
                "正对照——Root.Dispose() 丢了");
            Assert.True(body.IndexOf("HidePopup()", StringComparison.Ordinal) >= 0,
                "正对照——宿主收窗通知丢了");
        }

        /// <summary>
        /// 反向正对照：普通失焦**不能**被改成无条件收层。
        /// 上一轮修的「开重量层引发的失焦豁免」就靠这条路径；谁要是把
        /// _host.ClosePopup() 顺手加到 OnLostFocus 里，弹层又会一开就自杀。
        /// </summary>
        [Fact]
        public void 普通失焦路径_只归还捕获_不越权收层()
        {
            string code = Shell("Avalonia", "AvaloniaPropertyGridControl.cs");
            string body = Body(code, "protected override void OnLostFocus(RoutedEventArgs e)");

            Assert.True(body.IndexOf("_host.CaptureLost()", StringComparison.Ordinal) >= 0,
                "正对照——失焦回调里的捕获回滚丢了");
            Assert.True(body.IndexOf("_host.ClosePopup()", StringComparison.Ordinal) < 0,
                "普通失焦被改成无条件收层，开重量层又会自杀");
        }

        /// <summary>与 CtrlXHostWiringTests 同一套扫描器：剥掉注释与字符串字面量，只留代码。</summary>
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
