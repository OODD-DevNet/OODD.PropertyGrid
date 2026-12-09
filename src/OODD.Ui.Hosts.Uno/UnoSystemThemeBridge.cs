// Uno 宿主的系统深浅色桥：Windows.UI.ViewManagement.UISettings（Uno 的 WinUI 兼容 API）。
//
// 平台事实（0.21.4 评估锚点）：Uno 腿在 Windows 上跑 Skia.Wpf 头，
// 读系统深色与 WinUI 3 同一套 UISettings.GetColorValue(UIColorType.Background)，
// 变化通知走 UISettings.ColorValuesChanged。桥只负责「读 + 喊」，
// 握手与换主题在基座 FollowSystemTheme（纯 A 层）完成。
//
// 顺带记录：Uno 腿 B 层还有两处硬编码 Colors.White / 行底色（0.21.4 点名），
// 深色下必白——属弹层/外壳适配，本批只接主题跟随通道，外壳收编另行处理。

using System;
using Windows.UI.ViewManagement;
using OODD.Ui.Hosting;
using OODD.Ui.Theme;

namespace OODD.Ui.Hosts.Uno
{
    /// <summary>Uno 宿主的系统深浅色桥。入口见 <see cref="UnoPropertyGridControl.UseSystemTheme"/>。</summary>
    internal sealed class UnoSystemThemeBridge : IHostThemeProvider
    {
        private readonly UiHostBase _host;
        private UISettings? _settings;
        private bool _started;

        /// <summary>构造桥。握手落在基座身上。</summary>
        public UnoSystemThemeBridge(UiHostBase host)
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
                _settings = new UISettings();
                IsDark = ReadIsDark();
                _settings.ColorValuesChanged += OnColorValuesChanged;
                _started = true;
            }

            _host.FollowSystemTheme(this);
        }

        /// <summary>退订平台事件。控件销毁时必须调。</summary>
        public void Dispose()
        {
            if (!_started) return;
            _started = false;
            if (_settings != null) _settings.ColorValuesChanged -= OnColorValuesChanged;
        }

        private void OnColorValuesChanged(UISettings sender, object args)
        {
            bool dark = ReadIsDark();
            if (dark == IsDark) return;
            IsDark = dark;
            Action? handler = ThemeChanged;
            if (handler != null) handler();
        }

        private bool ReadIsDark()
        {
            UISettings? settings = _settings;
            if (settings == null) return false;
            Windows.UI.Color background = settings.GetColorValue(UIColorType.Background);
            return background.R + background.G + background.B < 384;
        }
    }
}
