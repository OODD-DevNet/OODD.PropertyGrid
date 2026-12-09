// Eto 宿主的系统深浅色桥：注册表 AppsUseLightTheme + SystemEvents.UserPreferenceChanged。
//
// 平台事实（0.21.4 评估锚点）：Eto 抽象层没有统一的主题事件，需按后端探测。
// 仓库样例写死 WinForms 后端（Eto.Platforms.WinForms），本桥即按该后端实现——
// 注册表读数与 SystemEvents 通知与 WinForms 腿同一套。
// 其它后端（Gtk / Mac）上这个桥读到的注册表值不代表系统主题，接入方自行斟酌。
//
// 本工程双 TFM（netstandard2.0;net8.0-windows）靠 csproj 的 Compile Remove 分层，
// 本文件只编 net8.0-windows（SystemEvents 不可达 netstandard2.0）。

using System;
using Microsoft.Win32;
using OODD.Ui.Hosting;
using OODD.Ui.Theme;

namespace OODD.Ui.Hosts.Eto
{
    /// <summary>Eto 宿主的系统深浅色桥（WinForms 后端）。入口见 <see cref="EtoPropertyGridControl.UseSystemTheme"/>。</summary>
    internal sealed class EtoSystemThemeBridge : IHostThemeProvider
    {
        private readonly UiHostBase _host;
        private bool _started;

        /// <summary>构造桥。握手落在基座身上。</summary>
        public EtoSystemThemeBridge(UiHostBase host)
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
