// Avalonia 宿主的系统深浅色桥：Application.ActualThemeVariant + ActualThemeVariantChanged。
//
// 平台事实（0.21.4 评估锚点）：Avalonia 工程整体是 netstandard2.0（无独立 Core 分层），
// Microsoft.Win32.SystemEvents 不可达；框架自带的 ThemeVariant 体系是唯一无障碍路径——
// Application.Current.ActualThemeVariant == ThemeVariant.Dark 即系统（或应用）深色，
// 变化通知走 Application.ActualThemeVariantChanged。桥只负责「读 + 喊」，
// 握手与换主题在基座 FollowSystemTheme（纯 A 层）完成。

using System;
using Avalonia;
using Avalonia.Styling;
using OODD.Ui.Hosting;
using OODD.Ui.Theme;

namespace OODD.Ui.Hosts.Avalonia
{
    /// <summary>Avalonia 宿主的系统深浅色桥。入口见 <see cref="AvaloniaPropertyGridControl.UseSystemTheme"/>。</summary>
    internal sealed class AvaloniaSystemThemeBridge : IHostThemeProvider
    {
        private readonly UiHostBase _host;
        private bool _started;

        /// <summary>构造桥。握手落在基座身上。</summary>
        public AvaloniaSystemThemeBridge(UiHostBase host)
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
                IsDark = app.ActualThemeVariant == ThemeVariant.Dark;
                app.ActualThemeVariantChanged += OnVariantChanged;
                _started = true;
            }

            _host.FollowSystemTheme(this);
        }

        /// <summary>退订平台事件。控件销毁时必须调。</summary>
        public void Dispose()
        {
            if (!_started) return;
            _started = false;
            // 本工程 netstandard2.0（C# 10）：事件退订不能用 null 条件分配（C# 14 特性）。
            Application? app = Application.Current;
            if (app != null) app.ActualThemeVariantChanged -= OnVariantChanged;
        }

        private void OnVariantChanged(object? sender, EventArgs e)
        {
            bool dark = Application.Current?.ActualThemeVariant == ThemeVariant.Dark;
            if (dark == IsDark) return;
            IsDark = dark;
            Action? handler = ThemeChanged;
            if (handler != null) handler();
        }
    }
}
