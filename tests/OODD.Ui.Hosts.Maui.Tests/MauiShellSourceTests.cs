// 壳层源码级核对：两条纪律是"源码里根本没有那行"的事实，只能扫源码。
//
//   1. MAUI 层的 Entry.TextChanged 一个订阅都没有（平台层已经转发过一次，两层都挂会自己吃字）。
//      判据：壳层里所有 .TextChanged 的订阅/退订都必须落在平台 TextBox（`box`）上。
//   2. MAUI 层的 InputTransparent 一次都没被写过（写 true 有可能让 MAUI 自己的
//      RequestFocus 拒绝聚焦，代理就抢不到输入焦点了）。
//      判据：剥掉注释之后，代码里没有任何一处对 InputTransparent 赋值。
//
// 扫描前必须先剥注释：纪律在注释里是**被解释**的（源码顶部就写着"Entry.TextChanged 一个字都不挂"），
// 不剥注释的话这两条纪律会被自己的说明文字判负。
// 剥注释用一个小的词法扫描（认字符串字面量与字符字面量），不是简单地按 "//" 切。
//
// 壳层源码由 csproj 拷进输出目录的 shell\ 子目录；这里只扫那一份，不扫整个仓库。

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Xunit;

namespace OODD.Ui.Hosts.Maui.Tests
{
    public sealed class MauiShellSourceTests
    {
        private static IReadOnlyList<string> ShellCodeLines()
        {
            string dir = Path.Combine(AppContext.BaseDirectory, "shell");
            Assert.True(Directory.Exists(dir), "壳层源码没有拷进输出目录：" + dir);

            string[] files = Directory.GetFiles(dir, "*.cs");
            Assert.True(files.Length > 0, "壳层源码目录是空的：" + dir);

            var lines = new List<string>();
            foreach (string file in files)
            {
                string[] content = File.ReadAllLines(file);
                string stripped = StripComments(string.Join("\n", content));
                string[] strippedLines = stripped.Split('\n');
                for (int i = 0; i < strippedLines.Length; i++)
                {
                    string line = strippedLines[i].TrimEnd('\r');
                    if (line.Trim().Length == 0) continue;
                    lines.Add(Path.GetFileName(file) + ":" + (i + 1) + " " + line);
                }
            }

            return lines;
        }

        /// <summary>
        /// 剥掉注释，但保留字符串字面量与字符字面量的原样。
        /// 认得三种注释：行注释 //、块注释 /* */、以及字符串里出现的 // 和 /*。
        /// </summary>
        private static string StripComments(string source)
        {
            var sb = new StringBuilder(source.Length);
            int i = 0;
            while (i < source.Length)
            {
                char c = source[i];
                char n = i + 1 < source.Length ? source[i + 1] : '\0';

                if (c == '/' && n == '/')
                {
                    while (i < source.Length && source[i] != '\n') i++;
                    continue;
                }

                if (c == '/' && n == '*')
                {
                    i += 2;
                    while (i < source.Length && !(source[i] == '*' && i + 1 < source.Length && source[i + 1] == '/')) i++;
                    i = i + 2 <= source.Length ? i + 2 : source.Length;
                    continue;
                }

                if (c == '@' && n == '"')
                {
                    // 逐字字符串：两个连续的引号表示一个引号。
                    sb.Append(c).Append(n);
                    i += 2;
                    while (i < source.Length)
                    {
                        if (source[i] == '"')
                        {
                            if (i + 1 < source.Length && source[i + 1] == '"')
                            {
                                sb.Append("\"\"");
                                i += 2;
                                continue;
                            }

                            sb.Append('"');
                            i++;
                            break;
                        }

                        sb.Append(source[i]);
                        i++;
                    }

                    continue;
                }

                if (c == '"' || c == '\'')
                {
                    char quote = c;
                    sb.Append(c);
                    i++;
                    while (i < source.Length)
                    {
                        char s = source[i];
                        if (s == '\\' && i + 1 < source.Length)
                        {
                            sb.Append(s).Append(source[i + 1]);
                            i += 2;
                            continue;
                        }

                        sb.Append(s);
                        i++;
                        if (s == quote) break;
                    }

                    continue;
                }

                sb.Append(c);
                i++;
            }

            return sb.ToString();
        }

        [Fact]
        public void 壳层没有订阅Maui层的Entry文本变化()
        {
            int checkedLines = 0;
            foreach (string line in ShellCodeLines())
            {
                if (!IsEventSubscription(line, ".TextChanged")) continue;
                checkedLines++;
                Assert.True(line.Contains("box.TextChanged"),
                    "壳层里的 .TextChanged 必须挂在平台 TextBox（box）上，不许碰 MAUI 层的 Entry：" + line);
            }

            Assert.True(checkedLines > 0, "壳层里一条 .TextChanged 订阅都没找到，扫描没生效，判据是空的。");
        }

        /// <summary>
        /// 判断这一行是不是对某个事件做了订阅/退订（例如 <c>box.TextChanged += ...</c>）。
        /// 只认 "事件名  += / -=" 这一种形态，像 <c>TextChangedEventArgs</c> 这种类型别名不算。
        /// </summary>
        private static bool IsEventSubscription(string line, string eventName)
        {
            int index = line.IndexOf(eventName, StringComparison.Ordinal);
            while (index >= 0)
            {
                int i = index + eventName.Length;
                while (i < line.Length && line[i] == ' ') i++;
                if (i + 1 < line.Length && (line[i] == '+' || line[i] == '-') && line[i + 1] == '=')
                {
                    return true;
                }

                index = line.IndexOf(eventName, index + 1, StringComparison.Ordinal);
            }

            return false;
        }

        [Fact]
        public void 壳层没有把InputTransparent置成true()
        {
            foreach (string line in ShellCodeLines())
            {
                Assert.False(HasAssignment(line, "InputTransparent"),
                    "壳层不许写 MAUI 层的 InputTransparent（聚焦可能被拒）：" + line);
            }
        }

        [Fact]
        public void 壳层确实在平台层摘钩子()
        {
            bool found = false;
            foreach (string line in ShellCodeLines())
            {
                if (line.Contains("box.TextChanged +=")) found = true;
            }

            Assert.True(found, "壳层应当在 WinUI TextBox（平台层）上挂 TextChanged。");
        }

        /// <summary>
        /// 剪贴板快捷键（U7 尾项：MAUI 腿补 Ctrl+C/V/X）的分层落点。
        ///
        /// 本工程不引用壳层（引了就要把 WinAppSDK 的打包任务拖进无头测试），
        /// 所以"VirtualKey → 三档"、"事件出口"、"派发"这三行接线只能扫源码。
        /// 语义判据在 ClipboardShortcutTests（A 层，运行期）里跑。
        ///
        /// 关掉机制就红在这里：把壳层 MauiImeProxy 里那句
        /// <c>ClipboardKeyRequested?.Invoke(clipboardKey)</c> 注释掉，第一条断言翻红；
        /// 把 <c>case Windows.System.VirtualKey.C</c> 那行注释掉，正对照那三条各翻一条。
        /// </summary>
        [Fact]
        public void 壳层把剪贴板键位交给A层派发()
        {
            IReadOnlyList<string> lines = ShellCodeLines();

            // 正对照：三档各有一条按枚举名写的翻译（不写数字常量——那是这仓踩过的坑）。
            AssertSingle("case Windows.System.VirtualKey.C: return MauiClipboardKey.Copy;", lines);
            AssertSingle("case Windows.System.VirtualKey.X: return MauiClipboardKey.Cut;", lines);
            AssertSingle("case Windows.System.VirtualKey.V: return MauiClipboardKey.Paste;", lines);

            // 接线：代理翻出来的一档要有出口，且壳层把它交给 A 层派发。
            AssertSingle("ClipboardKeyRequested?.Invoke(clipboardKey)", lines);
            AssertSingle("_host.TryHandleClipboardKey(key)", lines);
            AssertSingle("_imeProxy.ClipboardKeyRequested += OnClipboardKey;", lines);

            // Ctrl 闸门：没有闸门的话按字母 C 就往剪贴板里写了（Alt 组合留给框架菜单）。
            AssertSingle("if (ctrl && !alt)", lines);

            // 负对照：壳层自己不许碰网格的剪贴板 API——那正是"七份实现一定漂"的形态。
            foreach (string forbidden in new[] { "Grid.CopySelection", "Grid.CutSelection", "Grid.PasteFromClipboard", "Grid.ActiveValueText" })
            {
                foreach (string line in lines)
                {
                    Assert.False(line.IndexOf(forbidden, System.StringComparison.Ordinal) >= 0,
                        "剪贴板语义只能由 A 层派发到网格，壳层里不该出现 " + forbidden + "：" + line);
                }
            }
        }

        /// <summary>
        /// 粘贴那一路的顺序：先**当场**预取平台剪贴板，再派发给网格。
        /// MAUI 只有异步的 <c>Clipboard.GetTextAsync()</c>，而网格要的是同步读法
        /// （读的就是壳层那份缓存）——不先取就会贴到上一次缓存的旧值。
        /// 与 Avalonia 腿同一条路径，不是自创。
        /// </summary>
        [Fact]
        public void 壳层粘贴前先预取平台剪贴板()
        {
            string control = ShellCodeOf("MauiPropertyGridControl.cs");

            int prefetch = control.IndexOf("await RefreshClipboardCacheAsync()", System.StringComparison.Ordinal);
            int dispatch = control.IndexOf("_host.TryHandleClipboardKey(key)", System.StringComparison.Ordinal);
            Assert.True(prefetch >= 0, "壳层没有异步预取平台剪贴板（RefreshClipboardCacheAsync 没被 await）");
            Assert.True(dispatch >= 0, "壳层没有把剪贴板键位交给 A 层派发");
            Assert.True(prefetch < dispatch, "粘贴必须先预取、后派发：网格读的是预取之后的缓存");

            // 预取只挡粘贴那一档：复制/剪切不需要读。
            Assert.True(control.IndexOf("if (key == MauiClipboardKey.Paste) await RefreshClipboardCacheAsync()",
                System.StringComparison.Ordinal) >= 0, "预取必须只挂在粘贴这一档上");

            // 正对照：GetTextAsync 确实还在（预取读的是平台剪贴板，不是自造的缓存）。
            Assert.True(control.Contains("Clipboard.GetTextAsync()"), "预取读的不是平台剪贴板");
        }

        /// <summary>某一层的源码必须在输出目录里，且这一行必须恰好出现一次。</summary>
        private static void AssertSingle(string needle, IReadOnlyList<string> lines)
        {
            int hits = 0;
            foreach (string line in lines)
            {
                if (line.IndexOf(needle, System.StringComparison.Ordinal) >= 0) hits++;
            }

            Assert.True(hits == 1, "壳层里应当恰好有一处 " + needle + "，实际 " + hits + " 处");
        }

        /// <summary>某个壳层文件剥掉注释之后的代码。</summary>
        /// <param name="fileName">文件名（shell\ 子目录下）。</param>
        /// <returns>剥注释的代码。</returns>
        private static string ShellCodeOf(string fileName)
        {
            string dir = System.IO.Path.Combine(System.AppContext.BaseDirectory, "shell");
            Assert.True(Directory.Exists(dir), "壳层源码没有拷进输出目录：" + dir);

            string path = System.IO.Path.Combine(dir, fileName);
            Assert.True(File.Exists(path), "壳层源码没有拷进输出目录：" + path);
            return StripComments(File.ReadAllText(path));
        }

        /// <summary>判断某一行里有没有对某个标识符做赋值（排除 == / != / &gt;= / &lt;=）。</summary>
        private static bool HasAssignment(string line, string identifier)
        {
            int index = line.IndexOf(identifier, StringComparison.Ordinal);
            while (index >= 0)
            {
                int after = index + identifier.Length;
                if (after < line.Length && line[after] == '=')
                {
                    bool isComparison = after + 1 < line.Length && line[after + 1] == '=';
                    if (!isComparison) return true;
                }

                index = line.IndexOf(identifier, index + 1, StringComparison.Ordinal);
            }

            return false;
        }
    }
}
