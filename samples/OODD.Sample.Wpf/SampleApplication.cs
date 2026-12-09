// 应用对象：只做"造窗口 + 退出时回收"。
//
// 回收这一句不是可选项：WpfPropertyGridControl 里挂着 DispatcherTimer、
// WPF Popup 与内核的常驻画笔/文本引擎，控件从视觉树上摘掉并不会自动走到 Dispose
// （壳层文件里那条注释就是这么写的）。样例演示的是"正确接法"，所以窗口关闭时显式释放。

using System;
using System.Windows;

namespace OODD.Sample.Wpf
{
    /// <summary>样例应用。</summary>
    public sealed class SampleApplication : Application
    {
        private SampleWindow? _window;

        /// <inheritdoc />
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            ShutdownMode = ShutdownMode.OnMainWindowClose;
            _window = new SampleWindow();
            MainWindow = _window;
            _window.Show();
        }

        /// <inheritdoc />
        protected override void OnExit(ExitEventArgs e)
        {
            _window?.DisposeHost();
            _window = null;
            base.OnExit(e);
        }
    }
}
