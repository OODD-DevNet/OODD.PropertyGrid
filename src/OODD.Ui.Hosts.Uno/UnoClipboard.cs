// 剪贴板适配：把内核的两个同步出口接到这个运行时的剪贴板上。
//
// 为什么不用 Uno/WinUI 的 Windows.ApplicationModel.DataTransfer.Clipboard：
//   1) 口径不合。反编译 Uno.WinUI 5.6.99（lib/net9.0/Uno.dll）：
//      DataPackageView 只有 `IAsyncOperation<string> GetTextAsync()`，没有同步取文本的入口；
//      Clipboard.GetContent() 上还挂着 [NotImplemented("IS_UNIT_TESTS","__NETSTD_REFERENCE__")]。
//      而内核的剪贴板出口是同步的（Func<string> / Action<string>）。
//   2) 同步等异步会把 UI 线程钉死。Ctrl+C / Ctrl+V 是在按键处理栈里同步发生的，
//      也就是 UI 线程；在这里 .GetResults()/.Wait() 等 IAsyncOperation，
//      而 UI 线程被占住，完成回调永远排不进去 —— 自死锁。
//
// **这个口子只在 Skia.Wpf 头上有效**：Skia.Wpf 头的宿主层就是 WPF
// （同一个 STA 线程、同一个进程），System.Windows.Clipboard 是同步的、
// 直接读写 win32 剪贴板链，语义与内核的内存剪贴板等价，只是真落 OS 剪贴板。
//
// **它不适用于 Uno 的 Linux/macOS Skia 头**：那两个头上没有 WPF，
// System.Windows.Clipboard 这个类型根本不存在（本工程的 TFM 已是 net9.0-windows，
// 换头时必须换成对应 toolkit 的同步剪贴板接口，或者把内核的 ClipboardGet 改成异步）。
// 换头时**不要**假装这一行还能用——那是最容易在跨平台时静默失效的地方。

using System;

namespace OODD.Ui.Hosts.Uno
{
    /// <summary>
    /// win32 同步剪贴板的中转：只做"取文本 / 放文本"，异常一律吞成空串。
    /// </summary>
    /// <remarks>
    /// 仅适用于 Uno 的 **Skia.Wpf 桌面头**（宿主层是 WPF）。
    /// </remarks>
    public static class UnoClipboard
    {
        /// <summary>读剪贴板文本。没有文本时返回空串。</summary>
        /// <returns>剪贴板文本。</returns>
        public static string GetText()
        {
            try
            {
                return System.Windows.Clipboard.GetText(System.Windows.TextDataFormat.Text) ?? string.Empty;
            }
            catch (Exception)
            {
                // 剪贴板被别的进程占住（Win32 的 OPENCLIPBOARD 竞争是常态）时不能把宿主整个崩掉，
                // 也不能抛出去让 Ctrl+V 变成"未处理异常"—— 空串会让粘贴直接判 false。
                return string.Empty;
            }
        }

        /// <summary>写剪贴板文本。</summary>
        /// <param name="text">文本。</param>
        public static void SetText(string text)
        {
            try
            {
                if (string.IsNullOrEmpty(text))
                {
                    System.Windows.Clipboard.Clear();
                }
                else
                {
                    System.Windows.Clipboard.SetText(text);
                }
            }
            catch (Exception)
            {
                // 同上：复制失败只是这一格没复制上，不该让宿主崩。
            }
        }
    }
}
