// Uno 宿主样例的进程入口。
//
// 表面与运行时选择（逐条依据见 tools/probes/OODD.Probe.Uno/README.md，全部经反编译核实）：
//   - 运行时：Uno.WinUI.Runtime.Skia.Wpf —— Uno 在 Windows 上的 Skia 自绘桌面头。
//   - 入口 API：Uno.UI.Runtime.Skia.SkiaHostBuilder.Create().App(...).UseWindows().Build().Run()
//     （SkiaHostBuilder / HostBuilder.UseWindows 来自 Uno.WinUI.Runtime.Skia[.Wpf]）。
//
// 本工程**只编译不运行**（仓库规矩：不许运行任何会弹窗的程序），
// 验证一律走 tests/OODD.Ui.Hosts.Uno.Tests 的无头路径。

using System;
using Uno.UI.Runtime.Skia;

namespace OODD.Sample.Uno
{
    /// <summary>样例入口。</summary>
    public static class Program
    {
        /// <summary>进程入口。</summary>
        [STAThread]
        public static void Main(string[] args)
        {
            SkiaHost host = SkiaHostBuilder.Create()
                .App(() => new App())
                .UseWindows()
                .Build();

            host.Run();
        }
    }
}
