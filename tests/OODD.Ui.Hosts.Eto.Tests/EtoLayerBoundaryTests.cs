// Eto 腿的源码级边界验收。
//
// 有些事实反射看不见，只能读源码：
//   · A 层里有没有框架类型（决定了它能不能在没有 Eto 运行时的进程里被测）；
//   · DPI 是不是只从 RealScale 取（WinForms 后端的 Screen.Scale / Screen.DPI 是假值）；
//   · 贴图走的是不是 (source, destination) 那一条重载；
//   · 位图的锁是不是在 DrawImage 之前就释放了（14.1 的首帧崩溃根因）。
//
// 扫描前必须剥掉注释与字符串：这几个文件的头注释里**特地写着**那些不许出现的名字，
// 不剥的话断言会撞自己。每条"没有"的断言都配一条正对照（B 层扫得到框架类型），
// 以及一条前提断言（源码确实被拷到了输出目录）——否则扫空目录也会全绿。

using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace OODD.Ui.Hosts.Eto.Tests
{
    /// <summary>Eto 腿的源码级边界。</summary>
    public sealed class EtoLayerBoundaryTests
    {
        private static string Source(string layer, string fileName)
        {
            string path = Path.Combine(AppContext.BaseDirectory, layer, fileName);
            Assert.True(File.Exists(path), "源码没被拷到输出目录：" + path);
            return File.ReadAllText(path);
        }

        private static string Code(string layer, string fileName)
        {
            return StripCommentsAndStrings(Source(layer, fileName));
        }

        [Fact]
        public void 源码确实被拷到了输出目录()
        {
            // 这一条是下面所有"扫不到"断言的前提：目录空了也会全绿。
            foreach (string name in new[] { "EtoHostGeometry.cs", "EtoPropertyGridHost.cs" })
                Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, "LayerA", name)));
            foreach (string name in new[] { "EtoPropertyGridControl.cs", "EtoHostDpi.cs", "EtoSurfaceBlitter.cs", "EtoBitmapSurface.cs" })
                Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, "LayerB", name)));
        }

        [Fact]
        public void A层不含任何框架类型_B层确实含()
        {
            string[] tokens = { "Eto.Forms", "Eto.Drawing", "System.Windows.Forms", "System.Drawing" };

            foreach (string name in new[] { "EtoHostGeometry.cs", "EtoPropertyGridHost.cs" })
            {
                string code = Code("LayerA", name);
                foreach (string token in tokens)
                    Assert.False(code.IndexOf(token, StringComparison.Ordinal) >= 0,
                        "A 层的 " + name + " 里出现了框架类型 " + token);
            }

            // 正对照：同一套扫描器在 B 层扫得到，否则上面的"扫不到"没有意义。
            string shell = Code("LayerB", "EtoPropertyGridControl.cs");
            Assert.True(shell.IndexOf("Eto.Forms", StringComparison.Ordinal) >= 0);
        }

        [Fact]
        public void DPI只读RealScale_不碰那两个假值()
        {
            string code = Code("LayerB", "EtoHostDpi.cs");
            Assert.True(code.IndexOf("RealScale", StringComparison.Ordinal) >= 0);
            Assert.False(code.IndexOf("Screen.Scale", StringComparison.Ordinal) >= 0);
            Assert.False(code.IndexOf("Screen.DPI", StringComparison.Ordinal) >= 0);
        }

        [Fact]
        public void 贴图只能走源矩形目标矩形那条重载()
        {
            string code = Code("LayerB", "EtoSurfaceBlitter.cs");
            Assert.Matches(new Regex(@"DrawImage\s*\(\s*image\s*,\s*source\s*,\s*destination\s*\)"), code);

            // 负对照：两参那条重载按位图自身 DPI 换算物理尺寸，200% 下只画半幅。
            Assert.DoesNotMatch(new Regex(@"DrawImage\s*\(\s*image\s*,\s*\d"), code);
        }

        [Fact]
        public void 位图先解锁再贴图_拷贝与锁释放都还在()
        {
            string code = Code("LayerB", "EtoBitmapSurface.cs");

            // 旧"零拷贝"把 Eto 位图长期 Lock 着交给 Skia 直接写，首帧必崩。
            // 现行实现：Skia 有自己的 SKBitmap，拷贝进 Eto 位图后立刻释放 BitmapData。
            Assert.True(code.IndexOf("new SKBitmap(", StringComparison.Ordinal) >= 0);
            Assert.False(code.IndexOf("SKSurface.Create", StringComparison.Ordinal) >= 0);
            Assert.True(code.IndexOf("Marshal.Copy", StringComparison.Ordinal) >= 0);
            Assert.True(code.IndexOf("finally", StringComparison.Ordinal) >= 0);
            Assert.True(code.IndexOf("data.Dispose()", StringComparison.Ordinal) >= 0);

            // 顺序：先拷贝（含解锁），再贴图。反了就是"锁着贴"，真机首帧崩溃。
            int copy = code.IndexOf("CopyIntoEtoBitmap(skia, bitmap, copy)", StringComparison.Ordinal);
            int blit = code.IndexOf("EtoSurfaceBlitter.Blit", StringComparison.Ordinal);
            Assert.True(copy >= 0 && blit > copy, "贴图必须发生在像素拷贝（并解锁）之后");
        }

        /// <summary>
        /// 剪贴板快捷键（U7 尾项：Eto 腿补 Ctrl+C/V/X）的分层落点。
        ///
        /// 判据是"接线在不在"，语义判据在 ClipboardShortcutTests 里跑：
        ///   · 壳层的 KeyDown 必须把字母键交给 A 层派发（<c>_host.TryHandleClipboardKey</c>），
        ///     而不是自己 new 一份"取当前格文本 + 塞剪贴板"；
        ///   · 翻译表按 Eto 的枚举名写在 EtoKeyMap 里，不写数字；
        ///   · 派发前面必须有 Ctrl 闸门——没有闸门的话按字母 C 就往剪贴板里写了。
        ///
        /// 关掉机制就红在这里：把 EtoPropertyGridControl.OnKeyDown 里那句
        /// <c>_host.TryHandleClipboardKey(clipboardKey)</c> 注释掉，第一条断言立刻翻红
        /// （扫描器剥注释，注释掉的行不再算数）。
        /// </summary>
        [Fact]
        public void 壳层的剪贴板键位交给A层派发()
        {
            string shell = Code("LayerB", "EtoPropertyGridControl.cs");

            // 正对照：接线两行都在，且顺序是"先翻译、后派发"。
            int map = shell.IndexOf("EtoKeyMap.ToClipboardKey(e.Key)", StringComparison.Ordinal);
            int dispatch = shell.IndexOf("_host.TryHandleClipboardKey(clipboardKey)", StringComparison.Ordinal);
            Assert.True(map >= 0, "壳层没有把按键翻成剪贴板键位（EtoKeyMap.ToClipboardKey 没被调用）");
            Assert.True(dispatch >= 0, "壳层没有把剪贴板键位交给 A 层派发（网格 API 够不到）");
            Assert.True(dispatch > map, "派发必须发生在翻译之后");

            // Ctrl 闸门（Alt 组合留给框架菜单，与 WPF / WinForms 两条同步腿同判据）。
            int gate = shell.IndexOf("e.Control && !e.Alt", StringComparison.Ordinal);
            Assert.True(gate >= 0 && gate < map, "剪贴板键位前面没有 Ctrl 闸门");

            // 负对照：壳层自己不许碰网格的剪贴板 API，也不许自己读 Eto 的 Clipboard 取值——
            // 那正是"七份实现一定漂"的形态（U7 就是来收这个的）。
            foreach (string forbidden in new[] { "Grid.CopySelection", "Grid.CutSelection", "Grid.PasteFromClipboard", "Grid.ActiveValueText" })
            {
                Assert.False(shell.IndexOf(forbidden, StringComparison.Ordinal) >= 0,
                    "剪贴板语义只能由 A 层派发到网格，壳层里不该出现 " + forbidden);
            }

            // 翻译表：按 Eto 的枚举名写三档，不写数字常量。
            string map3 = Code("LayerB", "EtoKeyMap.cs");
            Assert.True(map3.IndexOf("case Keys.C: return EtoClipboardKey.Copy;", StringComparison.Ordinal) >= 0);
            Assert.True(map3.IndexOf("case Keys.X: return EtoClipboardKey.Cut;", StringComparison.Ordinal) >= 0);
            Assert.True(map3.IndexOf("case Keys.V: return EtoClipboardKey.Paste;", StringComparison.Ordinal) >= 0);

            // 正对照（同一套扫描器在别处扫得到东西）：A 层里那三档动作确实指向网格 API。
            string logic = Code("LayerA", "EtoPropertyGridHost.cs");
            Assert.True(logic.IndexOf("_grid.CopySelection()", StringComparison.Ordinal) >= 0);
            Assert.True(logic.IndexOf("_grid.PasteFromClipboard()", StringComparison.Ordinal) >= 0);
            Assert.True(logic.IndexOf("_grid.CutSelection()", StringComparison.Ordinal) >= 0);
        }

        /// <summary>剥掉注释与字符串字面量，只留代码。</summary>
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
