// WinUI 宿主腿的分层边界测试。
//
// 纪律（src/OODD.Ui.Hosts.WinUi/OODD.Ui.Hosts.WinUi.Core/WinUiPropertyGridHost.cs 文件头写明）：
//   A 层（OODD.Ui.Hosts.WinUi.Core）**不得出现任何框架类型**，且"这个程序集没有引用任何
//   WinUI/WPF 程序集"是一条**机器可判**的分界线断言——比"grep 源码里没有 Microsoft.UI." 硬得多。
//
// 本测试直接取 A 层程序集的引用表，断言它不引任何 UI 框架程序集；
// 并反向断言它确实引了 SkiaSharp / OODD.Ui（否则测试本身就空了）。

using System;
using System.Reflection;
using OODD.Ui.Hosts.WinUi;
using Xunit;

namespace OODD.Ui.Hosts.WinUi.Tests
{
    public sealed class BoundaryTests
    {
        // 这些前缀/名字代表"框架 UI 类型"——A 层一旦引了它们，分层纪律就破了。
        // 注意：只禁"Windows."（带点），避免误伤无关程序集。
        private static readonly string[] ForbiddenPrefixes =
        {
            "Microsoft.UI",
            "Windows.",
            "WinRT.",
            "Uno.",
            "Presentation",
            "System.Windows",
            "SkiaSharp.Views.Windows",
            "Microsoft.WindowsAppSDK",
        };

        [Fact]
        public void CoreAssemblyReferencesNoUiFramework()
        {
            Assembly core = typeof(WinUiPropertyGridHost).Assembly;
            AssemblyName[] refs = core.GetReferencedAssemblies();

            string? offender = null;
            foreach (AssemblyName name in refs)
            {
                string n = name.Name ?? string.Empty;
                foreach (string prefix in ForbiddenPrefixes)
                {
                    if (n.StartsWith(prefix, StringComparison.Ordinal))
                    {
                        offender = n;
                        break;
                    }
                }

                if (offender != null) break;
            }

            Assert.True(offender == null,
                "A 层程序集不应引用 UI 框架程序集，但发现了：" + (offender ?? "<none>"));
        }

        [Fact]
        public void CoreAssemblyReferencesSkiaSharpAndUi()
        {
            // 正对照：若这两条不成立，上面的"无框架引用"断言就是空判据（什么都没引也会通过）。
            Assembly core = typeof(WinUiPropertyGridHost).Assembly;
            AssemblyName[] refs = core.GetReferencedAssemblies();

            bool hasSkia = false;
            bool hasUi = false;
            foreach (AssemblyName name in refs)
            {
                string n = name.Name ?? string.Empty;
                if (n == "SkiaSharp") hasSkia = true;
                if (n.StartsWith("OODD.Ui", StringComparison.Ordinal)) hasUi = true;
            }

            Assert.True(hasSkia, "A 层必须引用 SkiaSharp（自绘内核依赖）");
            Assert.True(hasUi, "A 层必须引用 OODD.Ui（纯逻辑内核）");
        }
    }
}
