// WinUI 3 宿主的系统深浅色桥：Windows.UI.ViewManagement.UISettings。
//
// 平台事实（0.21.4 评估锚点）：WinUI 3 读系统深色走 UISettings.GetColorValue(UIColorType.Background)
// ——背景亮度低于中点即深色；变化通知走 UISettings.ColorValuesChanged。
// UISettings 的构造必须在 UI 线程（UseSystemTheme 由控件调用，天然满足）。
// 桥只负责「读 + 喊」，握手与换主题在基座 FollowSystemTheme（纯 A 层）完成。

using System;
using Windows.UI.ViewManagement;
using OODD.Ui.Hosting;
using OODD.Ui.Theme;

namespace OODD.Ui.Hosts.WinUi
{
    /// <summary>WinUI 3 宿主的系统深浅色桥。入口见 <see cref="WinUiPropertyGridControl.UseSystemTheme"/>。</summary>
    internal sealed class WinUiSystemThemeBridge : IHostThemeProvider
    {
        private readonly UiHostBase _host;
        private UISettings? _settings;
        private bool _started;

        /// <summary>构造桥。握手落在基座身上。</summary>
        public WinUiSystemThemeBridge(UiHostBase host)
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
