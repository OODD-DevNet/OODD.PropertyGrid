// WinUI 3 宿主样例的入口。
//
// 整棵可视树在 C# 里搭，因此没有 App.xaml，入口是手写的 [STAThread] Main。
// 无 App.xaml 的 WinUI 3 桌面应用标准启动口径（见 tools/probes/OODD.Probe.WinUi）：
//   ComWrappers + DispatcherQueue 同步上下文，Application.Start 在 UI 线程上把 App 立起来。
//
// 本工程**只编译不运行**（仓库规矩：不许运行任何会弹窗的程序），
// 验证一律走 tests/OODD.Ui.Hosts.WinUi.Tests 的无头路径。

using System;
using System.Threading;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using OODD.Sample.WinUi;

namespace OODD.Sample.WinUi
{
    /// <summary>样例入口。</summary>
    public static class Program
    {
        /// <summary>进程入口。</summary>
        [STAThread]
        public static void Main(string[] args)
        {
            WinRT.ComWrappersSupport.InitializeComWrappers();
            Application.Start(delegate
            {
                DispatcherQueueSynchronizationContext context =
                    new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
                SynchronizationContext.SetSynchronizationContext(context);
                App app = new App();
                GC.KeepAlive(app);
            });
        }
    }

    /// <summary>样例应用。</summary>
    public sealed class App : Application
    {
        /// <summary>应用启动。</summary>
        protected override void OnLaunched(LaunchActivatedEventArgs args)
        {
            MainWindow window = new MainWindow();
            window.Activate();
        }
    }
}
