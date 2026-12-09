// 样例入口：起 Avalonia 的桌面生命周期。
//
// 本工程**只编译不运行**。仓库的规矩是"不许运行任何会弹窗的程序"，
// 验证一律走无头路径（tests/OODD.Ui.Hosts.Avalonia.Tests）。

using System;
using Avalonia;

namespace OODD.Sample.Avalonia
{
    /// <summary>样例入口。</summary>
    internal static class Program
    {
        /// <summary>进程入口。</summary>
        /// <param name="args">命令行参数。</param>
        /// <returns>退出码。</returns>
        [STAThread]
        public static int Main(string[] args)
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            return 0;
        }

        /// <summary>造应用。</summary>
        /// <returns>应用构造器。</returns>
        public static AppBuilder BuildAvaloniaApp()
        {
            return AppBuilder.Configure<SampleApplication>()
                .UsePlatformDetect()
                .LogToTrace();
        }
    }
}
