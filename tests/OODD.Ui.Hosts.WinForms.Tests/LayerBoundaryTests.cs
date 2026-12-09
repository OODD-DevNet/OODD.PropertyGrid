// 分层那条线：谁能动屏幕，谁不能。
//
// 这条腿的两条硬约束（规格里写死的）：
//   · 纯逻辑层（A 层）里一个框架类型都不许出现——它必须在 netstandard2.0 上编得过，
//     这样无头测试才能直接调它，不用开窗、不用消息循环、不用 STA 线程；
//   · 全框架壳（B 层）**不允许用任何 System.Drawing 的绘图 API**：
//     画面只有一个作者，就是 Skia。System.Drawing 在这里只允许当几何结构和 DC 句柄用。
//     一旦有人写了 Graphics.DrawString，画面就会分裂成两套字体度量，
//     而且那第二套永远不参与离屏自检——测试全绿，真机上字对不齐。
//
// 这两条都是**源码级**的事实，反射看不全，所以源码被拷到输出目录（LayerA/、LayerB/）之后逐文件扫。
// 扫描前先把注释与字符串剥掉：两个层的文件头都在**注释里**写着
// "System.Windows.Forms / System.Drawing 都不许出现"，不剥的话第一条断言自己就撞自己的红线。
//
// 每条"没有"的断言都配一条"确实有"：A 层扫不到框架类型，必须先证明 B 层扫得到；
// 否则"输出目录里根本没有源码"也会表现成全绿。

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;

namespace OODD.Ui.Hosts.WinForms.Tests
{
    public sealed class LayerBoundaryTests
    {
        private static readonly string[] FrameworkTypeTokens =
        {
            "System.Windows.Forms",
            "System.Drawing",
            "Microsoft.VisualBasic",
        };

        private static readonly string[] DrawingApiTokens =
        {
            "Graphics.FromImage",
            "Graphics.FromHdc",
            ".DrawString(",
            ".DrawImage(",
            ".DrawLine(",
            ".DrawRectangle(",
            ".FillRectangle(",
            ".FillEllipse(",
            "new Pen(",
            "new SolidBrush(",
            "new TextureBrush(",
            "new Font(",
            "new Bitmap(",
            "new Icon(",
            "StringFormat",
            "TextRenderer.",
            "SystemFonts.",
        };

        /// <summary>
        /// 前提：源码真的被拷到了输出目录。
        /// 没有这一条，下面所有"扫不到"的断言都只是在扫一个空目录。
        /// </summary>
        [Fact]
        public void 两层的源码都拷到了输出目录()
        {
            Assert.NotEmpty(CodeFiles("LayerA"));
            Assert.NotEmpty(CodeFiles("LayerB"));
            Assert.NotEmpty(ProjFile("LayerA"));
            Assert.NotEmpty(ProjFile("LayerB"));
        }

        /// <summary>A 层的每个文件里都没有框架类型（注释与字符串不算）。</summary>
        [Fact]
        public void 纯逻辑层里没有框架类型()
        {
            foreach (string file in CodeFiles("LayerA"))
            {
                string code = StripCommentsAndLiterals(File.ReadAllText(file));
                foreach (string token in FrameworkTypeTokens)
                {
                    Assert.False(code.Contains(token),
                        Path.GetFileName(file) + " 里出现了 " + token + "——这一层必须能被无头测试直接调用");
                }
            }
        }

        /// <summary>
        /// 正对照：框架壳里**确实**有框架类型。
        /// 这条撑住上面那条——如果扫描器扫的是空气，两条都会"通过"。
        /// </summary>
        [Fact]
        public void 正对照_框架壳里确实有框架类型()
        {
            int hits = 0;
            foreach (string file in CodeFiles("LayerB"))
            {
                string code = StripCommentsAndLiterals(File.ReadAllText(file));
                if (code.Contains("System.Windows.Forms")) hits++;
            }

            Assert.True(hits > 0, "框架壳里一个 System.Windows.Forms 都没有——那\"A 层没有\"这条断言等于没测");
        }

        /// <summary>B 层不许调用任何 System.Drawing 的绘图 API：画面只能由 Skia 产出。</summary>
        [Fact]
        public void 框架壳里没有绘图API()
        {
            foreach (string file in CodeFiles("LayerB"))
            {
                string code = StripCommentsAndLiterals(File.ReadAllText(file));
                foreach (string token in DrawingApiTokens)
                {
                    Assert.False(code.Contains(token),
                        Path.GetFileName(file) + " 里用了 " + token + "——画面必须只由 Skia 产出");
                }
            }
        }

        /// <summary>
        /// 正对照：这套扫描器抓得到绘图 API。
        /// 拿一段"违规样本"喂给它，扫不出来就说明判据本身是坏的。
        /// </summary>
        [Fact]
        public void 正对照_扫描器确实抓得到违规样本()
        {
            string offender = StripCommentsAndLiterals(
                "// g.DrawText(); 这句在注释里\nusing System.Windows.Forms;\ng.DrawString(\"x\", new Font(\"a\", 9f)); /* DrawImage */");

            Assert.True(offender.Contains(".DrawString("), "扫描器把绘图 API 漏掉了");
            Assert.True(offender.Contains("System.Windows.Forms"), "扫描器把框架类型漏掉了");
            Assert.False(offender.Contains("DrawImage"), "注释里的内容不该被算进代码");
            Assert.False(offender.Contains("g.DrawText"), "行注释里的内容不该被算进代码");
        }

        /// <summary>两层都不许碰 SkiaSharp.Views：那条路会把画面交回框架的渲染器。</summary>
        [Fact]
        public void 两层都不依赖SkiaSharp的框架视图封装()
        {
            foreach (string file in CodeFiles("LayerA").Concat(CodeFiles("LayerB")))
            {
                Assert.False(CodeOf(file).Contains("SkiaSharp.Views"),
                    Path.GetFileName(file) + " 引了 SkiaSharp.Views——本腿走\"自建 SKSurface → GDI 贴图\"");
            }

            foreach (string proj in ProjFile("LayerA").Concat(ProjFile("LayerB")))
            {
                Assert.False(File.ReadAllText(proj).Contains("PackageReference Include=\"SkiaSharp.Views"),
                    Path.GetFileName(proj) + " 引了 SkiaSharp.Views 包");
            }
        }

        /// <summary>
        /// 分界线的编译期那一半：A 层程序集引用不到 WinForms，B 层引用得到。
        /// 与源码扫描互为反证——一个看文件，一个看真实引用。
        /// </summary>
        [Fact]
        public void 程序集引用也守住同一分界()
        {
            string[] coreRefs = typeof(WinFormsPropertyGridHost).Assembly.GetReferencedAssemblies()
                                .Select(name => name.Name ?? string.Empty).ToArray();
            string[] shellRefs = typeof(WinFormsKeyMap).Assembly.GetReferencedAssemblies()
                                 .Select(name => name.Name ?? string.Empty).ToArray();

            Assert.DoesNotContain("System.Windows.Forms", coreRefs);
            Assert.DoesNotContain("System.Drawing", coreRefs);

            // 正对照：同一套比对逻辑在壳层程序集上是抓得到的。
            Assert.Contains("System.Windows.Forms", shellRefs);
        }

        /// <summary>TFM 口径：A 层只能编在 netstandard2.0，B 层必须是带 WinForms 的 Windows 目标。</summary>
        [Fact]
        public void 目标框架口径不变()
        {
            string core = File.ReadAllText(ProjFile("LayerA").Single());
            string shell = File.ReadAllText(ProjFile("LayerB").Single());

            // 认元素不认词：两层的工程文件都在**注释里**解释过对面那一层的口径，
            // 按词扫的话 A 层的注释会替 B 层认罪。
            Assert.True(core.Contains("<TargetFramework>netstandard2.0<"),
                "A 层不再是 netstandard2.0——框架类型就能溜进来了");
            Assert.False(core.Contains("<UseWindowsForms>"), "A 层不该打开 UseWindowsForms");
            Assert.True(shell.Contains("<TargetFramework>net8.0-windows<"),
                "B 层不是 Windows 目标就引用不到 WinForms");
            Assert.True(shell.Contains("<UseWindowsForms>true<"), "B 层没开 UseWindowsForms");
        }

        // ---------- 取材与剥注释 ----------

        /// <summary>输出目录里某一层的源码文件。</summary>
        /// <param name="dir">LayerA 或 LayerB。</param>
        /// <returns>绝对路径列表。</returns>
        private static IReadOnlyList<string> CodeFiles(string dir)
        {
            string path = Path.Combine(AppContext.BaseDirectory, dir);
            if (!Directory.Exists(path)) return new List<string>();
            return Directory.GetFiles(path, "*.cs").OrderBy(f => f, StringComparer.Ordinal).ToList();
        }

        /// <summary>输出目录里某一层的工程文件。</summary>
        /// <param name="dir">LayerA 或 LayerB。</param>
        /// <returns>绝对路径列表。</returns>
        private static IReadOnlyList<string> ProjFile(string dir)
        {
            string path = Path.Combine(AppContext.BaseDirectory, dir);
            if (!Directory.Exists(path)) return new List<string>();
            return Directory.GetFiles(path, "*.csproj").OrderBy(f => f, StringComparer.Ordinal).ToList();
        }

        /// <summary>读一个源文件并剥掉注释与字面量。</summary>
        /// <param name="path">文件绝对路径。</param>
        /// <returns>只剩代码的文本。</returns>
        private static string CodeOf(string path)
        {
            return StripCommentsAndLiterals(File.ReadAllText(path));
        }

        /// <summary>
        /// 剥掉行注释、块注释与字符串/字符字面量，只留下代码本身。
        /// 两层的文件头都在注释里写着被禁的命名空间，不剥就会自己撞自己的红线。
        /// </summary>
        /// <param name="source">原始源码。</param>
        /// <returns>只剩代码的文本（注释与字面量位置留一个空格）。</returns>
        private static string StripCommentsAndLiterals(string source)
        {
            StringBuilder sb = new StringBuilder(source.Length);
            int i = 0;
            while (i < source.Length)
            {
                char c = source[i];

                if (c == '/' && i + 1 < source.Length && source[i + 1] == '/')
                {
                    while (i < source.Length && source[i] != '\n') i++;
                    continue;
                }

                if (c == '/' && i + 1 < source.Length && source[i + 1] == '*')
                {
                    i += 2;
                    while (i + 1 < source.Length && !(source[i] == '*' && source[i + 1] == '/')) i++;
                    i = Math.Min(source.Length, i + 2);
                    sb.Append(' ');
                    continue;
                }

                if (c == '"' && i > 0 && source[i - 1] == '@')
                {
                    // 逐字字符串：内部的双引号成对出现。
                    sb.Length--;   // 去掉已经写进去的那个 @
                    i++;
                    while (i < source.Length)
                    {
                        if (source[i] == '"')
                        {
                            if (i + 1 < source.Length && source[i + 1] == '"') { i += 2; continue; }
                            i++;
                            break;
                        }
                        i++;
                    }
                    sb.Append(' ');
                    continue;
                }

                if (c == '"' || c == '\'')
                {
                    char quote = c;
                    i++;
                    while (i < source.Length)
                    {
                        if (source[i] == '\\' && quote == '\'') { i += 2; continue; }
                        if (source[i] == '\\' && quote == '"' && i + 1 < source.Length && source[i + 1] == '"')
                        {
                            i += 2;
                            continue;
                        }
                        if (source[i] == quote) { i++; break; }
                        i++;
                    }
                    sb.Append(' ');
                    continue;
                }

                sb.Append(c);
                i++;
            }

            return sb.ToString();
        }
    }
}
