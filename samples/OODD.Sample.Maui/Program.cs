// WinUI 平台侧的 MAUI 应用：只负责把 MauiApp 交出去。
//
// 不用 MAUI 模板那套 Platforms/Windows/App.xaml：样例整棵树都是代码画的，
// 一个 XAML 文件换不来任何信息量，而 XAML 编译器在打包/非打包之间的行为差异
// 是这条腿不该付的变量。入口直接走 WinUI 的 unpackaged 方式：
// Application.Start 回调里建 MauiWinUIApplication，后者的 OnLaunched
// 把 MauiContext、Application 与第一个窗口全部装配起来。
//
// 入口不调 WinRT.ComWrappersSupport.InitializeComWrappers()：CsWinRT 2.2 其实有这个方法
// （反编译 WinRT.Runtime.dll 证实），但它救不了 D13 启动崩溃——崩在 XamlControlsResources 的
// WinRT 激活（WinUI runtime 原生层），详见 OODD.Probe.Maui/FINDINGS.md 第五节；
// 补上它仍崩，故此处不引入无效调用。

using System;
using System.Threading;
using Microsoft.Maui;
using Microsoft.Maui.Hosting;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace OODD.Sample.Maui
{
    /// <summary>WinUI 平台侧的 MAUI 应用壳。</summary>
    public sealed class MauiSampleWinUIApp : MauiWinUIApplication
    {
        /// <inheritdoc />
        protected override MauiApp CreateMauiApp()
        {
            return MauiProgram.CreateMauiApp();
        }
    }

    /// <summary>样例入口。</summary>
    internal static class Program
    {
        /// <summary>进程入口。</summary>
        /// <param name="args">命令行参数（样例不消费任何参数）。</param>
        [STAThread]
        public static void Main(string[] args)
        {
            Application.Start(p =>
            {
                DispatcherQueueSynchronizationContext context =
                    new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
                SynchronizationContext.SetSynchronizationContext(context);
                _ = new MauiSampleWinUIApp();
            });
        }
    }
}
