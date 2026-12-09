// WinForms 宿主的系统深浅色桥：注册表 AppsUseLightTheme + SystemEvents.UserPreferenceChanged。
//
// 平台事实（0.21.4 评估锚点）：WinForms 没有直接暴露"应用深色"的 API，
// 唯一可靠的读数是 HKCU\...\Themes\Personalize\AppsUseLightTheme（0 = 深色），
// 变化通知走 SystemEvents.UserPreferenceChanged（General 类别覆盖主题切换）。
// 桥只负责「读 + 喊」，握手与换主题在基座 FollowSystemTheme（纯 A 层）完成。
//
// 生命周期：控件 Dispose 时必须 Dispose() 本桥——SystemEvents 是全局事件，
// 不退订会把控件（连同整棵内核）钉在内存里。

using System;
using Microsoft.Win32;
using OODD.Ui.Hosting;
using OODD.Ui.Theme;

namespace OODD.Ui.Hosts.WinForms
{
    /// <summary>WinForms 宿主的系统深浅色桥。入口见 <see cref="WinFormsPropertyGridControl.UseSystemTheme"/>。</summary>
    internal sealed class WinFormsSystemThemeBridge : IHostThemeProvider
    {
        private readonly UiHostBase _host;
        private bool _started;

        /// <summary>构造桥。握手落在基座身上。</summary>
        public WinFormsSystemThemeBridge(UiHostBase host)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
        }

        /// <summary>宿主当前是否处于深色模式。</summary>
        public bool IsDark { get; private set; }

        /// <summary>宿主主题发生变化时触发。内核据此换主题并请求重绘。</summary>
        public event Action? ThemeChanged;

        /// <summary>读当前系统状态并开始监听。幂等：重复调用只重新握手。</summary>
        public void Start()
        {
            if (!_started)
            {
                IsDark = ReadSystemIsDark();
                SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
                _started = true;
            }

            _host.FollowSystemTheme(this);
        }

        /// <summary>退订平台事件。控件销毁时必须调。</summary>
        public void Dispose()
        {
            if (!_started) return;
            _started = false;
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        }

        private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
        {
            // General 类别覆盖「应用深浅色」切换；其它类别（如 Locale）不理。
            if (e.Category != UserPreferenceCategory.General) return;
            bool dark = ReadSystemIsDark();
            if (dark == IsDark) return;
            IsDark = dark;
            Action? handler = ThemeChanged;
            if (handler != null) handler();
        }

        private static bool ReadSystemIsDark()
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
        }
    }
}
