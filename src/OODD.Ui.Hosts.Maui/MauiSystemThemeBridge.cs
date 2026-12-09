// MAUI 宿主的系统深浅色桥：Application.RequestedTheme + RequestedThemeChanged。
//
// 平台事实（0.21.4 评估锚点）：MAUI 把"应用主题"暴露为一等 API——
// Application.Current.RequestedTheme == AppTheme.Dark 即深色，
// 变化通知走 Application.RequestedThemeChanged。桥只负责「读 + 喊」，
// 握手与换主题在基座 FollowSystemTheme（纯 A 层）完成。
//
// 已知边界：MAUI 腿本身启动即崩（D13，U1 待 dmp），本桥先保证编译与接线完备，
// 真机行为随 D13 一并验收。

using System;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using OODD.Ui.Hosting;
using OODD.Ui.Theme;

namespace OODD.Ui.Hosts.Maui
{
    /// <summary>MAUI 宿主的系统深浅色桥。入口见 <see cref="MauiPropertyGridControl.UseSystemTheme"/>。</summary>
    internal sealed class MauiSystemThemeBridge : IHostThemeProvider
    {
        private readonly UiHostBase _host;
        private bool _started;

        /// <summary>构造桥。握手落在基座身上。</summary>
        public MauiSystemThemeBridge(UiHostBase host)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
        }

        /// <summary>宿主当前是否处于深色模式。</summary>
        public bool IsDark { get; private set; }

        /// <summary>宿主主题发生变化时触发。内核据此换主题并请求重绘。</summary>
        public event Action? ThemeChanged;

        /// <summary>读当前系统状态并开始监听。Application 尚未就绪时安静返回，等下一次调用。</summary>
        public void Start()
        {
            if (!_started)
            {
                Application? app = Application.Current;
                if (app == null) return;
                IsDark = app.RequestedTheme == AppTheme.Dark;
                app.RequestedThemeChanged += OnRequestedThemeChanged;
                _started = true;
            }

            _host.FollowSystemTheme(this);
        }

        /// <summary>退订平台事件。控件销毁时必须调。</summary>
        public void Dispose()
        {
            if (!_started) return;
            _started = false;
            // 本工程含 netstandard2.0 分支（C# 10）：事件退订不能用 null 条件分配（C# 14 特性）。
            Application? app = Application.Current;
            if (app != null) app.RequestedThemeChanged -= OnRequestedThemeChanged;
        }

        private void OnRequestedThemeChanged(object? sender, AppThemeChangedEventArgs e)
        {
            bool dark = e.RequestedTheme == AppTheme.Dark;
            if (dark == IsDark) return;
            IsDark = dark;
            Action? handler = ThemeChanged;
            if (handler != null) handler();
        }
    }
}
