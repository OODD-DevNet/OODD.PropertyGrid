// 样例入口：起一个 WinForms 桌面消息循环。
//
// 本工程**只编译不运行**。仓库的规矩是"不许运行任何会弹窗的程序"，
// 这条腿的验证全走无头路径（tests/OODD.Ui.Hosts.WinForms.Tests）。
//
// DPI 感受性必须在创建任何句柄之前声明，而且这条腿对它是**依赖**而不是装饰：
// 本控件按"客户区面积＝设备像素"来接线（见 WinFormsHostGeometry），
// 进程不感知 DPI 时 Windows 会把整张窗体位图拉伸，Skia 画好的 1px 线会被拉成 1.5px 的糊边。
// 声明走 Application.SetHighDpiMode，不走 app.manifest——两者互斥，
// 清单先设过时这个调用直接返回 false（探针实测，tools/probes/OODD.Probe.WinForms/FINDINGS.md 第 1 条）。

using System;
using System.Windows.Forms;

namespace OODD.Sample.WinForms
{
    /// <summary>样例入口。</summary>
    internal static class Program
    {
        /// <summary>进程入口。</summary>
        [STAThread]
        public static void Main()
        {
            bool applied = Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);

            // 返回值不是装饰：PerMonitorV2 没生效时 Control.DeviceDpi 只会是主屏的系统 DPI，
            // 缩放口径就从"这台机器的真实比例"退化成"开机那一刻的比例"。
            if (!applied)
            {
                Console.Error.WriteLine(
                    "SetHighDpiMode(PerMonitorV2) 未生效（当前生效模式=" + Application.HighDpiMode + "）。" +
                    "多半是清单里已经声明过 dpiAwareness——两者互斥，去掉一个。");
            }

            Application.EnableVisualStyles();
            Application.Run(new SampleForm());
        }
    }
}
