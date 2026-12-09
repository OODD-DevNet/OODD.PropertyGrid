// 宿主主题同步握手。
//
// 宿主知道自己是深色还是浅色（WinForms 看 SystemColors，WPF 看 Application.Current.Resources，
// Avalonia 看 Application.RequestedThemeVariant，MAUI 看 AppInfo.RequestedTheme）。
// 内核不该去问每个宿主"你是不是深色"，那等于把七份判断塞进七条腿。
//
// 握手的形状与输入契约同源：宿主只报告状态，变化时喊一声，内核据此换主题。

using System;

namespace OODD.Ui.Theme
{
    /// <summary>宿主主题提供者：宿主告诉内核自己是不是深色。</summary>
    public interface IHostThemeProvider
    {
        /// <summary>宿主当前是否处于深色模式。</summary>
        bool IsDark { get; }

        /// <summary>宿主主题发生变化时触发。内核据此换主题并请求重绘。</summary>
        event Action? ThemeChanged;
    }
}
