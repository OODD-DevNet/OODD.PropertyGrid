// 样例入口：起 WPF 的应用生命周期。
//
// 本工程**只编译不运行**：仓库的规矩是"不许运行任何会弹窗的程序"，
// WPF 这条腿的行为判据全部走无头路径（tests/OODD.Ui.Hosts.Wpf.Tests）。
//
// 不走 App.xaml：整棵树用代码构造，与探针（tools/probes/OODD.Probe.Wpf）同一条纪律。
// XAML 装载期的失败模式（资源与模板解析）编译期和单测都拦不住，
// 样例不该把这类变量带进验收。

using System;
using System.Windows;

namespace OODD.Sample.Wpf
{
    /// <summary>样例入口。</summary>
    internal static class Program
    {
        /// <summary>进程入口。</summary>
        /// <param name="args">命令行参数（样例不消费任何参数）。</param>
        /// <returns>退出码。</returns>
        [STAThread]
        public static int Main(string[] args)
        {
            SampleApplication app = new SampleApplication();
            app.Run();
            return 0;
        }
    }
}
