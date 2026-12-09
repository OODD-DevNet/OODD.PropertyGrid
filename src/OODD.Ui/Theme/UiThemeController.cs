// 主题控制器：亮暗切换、宿主握手、DPI 指标。
//
// 三个职责刻意分开放：
//   1. 换主题——换的是 UiTheme 这份契约（颜色 + 逻辑度量）。
//   2. 宿主握手——宿主说深色还是浅色，控制器据此换；宿主自己变了会喊一声。
//   3. DPI——缩放只发生在指标这一层，颜色与逻辑度量不缩放。
//
// "缩放只做一次"在这里落地：控制器在 scale 变化时算一次 UiScaledMetrics，
// 之后各处拿到的都是现成的设备像素值，不再各自乘。
// 反过来说，逻辑度量（行高、列宽、缩进宽）在任何 DPI 下都必须一模一样——
// 那才是"内核只认逻辑单位"这条纪律的可测形式。

using System;
using SkiaSharp;
using OODD.Ui.Core;

namespace OODD.Ui.Theme
{
    /// <summary>主题控制器：管住当前主题、当前 DPI 与宿主主题同步。</summary>
    public sealed class UiThemeController : IDisposable
    {
        private readonly UiTheme _light = UiTheme.Light();
        private readonly UiTheme _dark = UiTheme.Dark();
        private IHostThemeProvider? _host;
        private bool _darkMode;
        private bool _disposed;

        /// <summary>构造控制器。默认浅色、100% 缩放。</summary>
        public UiThemeController()
        {
            Theme = _light;
            Metrics = new UiScaledMetrics(1f);
        }

        /// <summary>当前主题。</summary>
        public UiTheme Theme { get; private set; }

        /// <summary>当前是否处于深色模式。</summary>
        public bool IsDark
        {
            get { return _darkMode; }
        }

        /// <summary>当前 DPI 缩放系数。</summary>
        public float ScaleFactor { get; private set; } = 1f;

        /// <summary>当前 DPI 下的度量。缩放只在这里发生一次。</summary>
        public UiScaledMetrics Metrics { get; private set; }

        /// <summary>主题变化时触发。参数是换之后的主题。</summary>
        public event Action<UiTheme>? ThemeChanged;

        /// <summary>DPI 变化时触发。参数是换算之后的度量。</summary>
        public event Action<UiScaledMetrics>? MetricsChanged;

        /// <summary>切换到浅色或深色。同状态时是无操作，不发事件。</summary>
        /// <param name="dark">是否深色。</param>
        public void SetDark(bool dark)
        {
            if (_disposed) return;
            if (_darkMode == dark) return;
            _darkMode = dark;
            UiTheme next = dark ? _dark : _light;
            if (SameColors(Theme, next)) return;
            Theme = next;
            Action<UiTheme>? handler = ThemeChanged;
            if (handler != null) handler(next);
        }

        /// <summary>在浅色与深色之间切换。</summary>
        public void Toggle()
        {
            SetDark(!_darkMode);
        }

        /// <summary>
        /// 设置 DPI 缩放系数。指标在这里重算一次，各处不再各自换算。
        /// </summary>
        /// <param name="scaleFactor">缩放系数。小于等于 0 时按 1 处理。</param>
        public void SetScaleFactor(float scaleFactor)
        {
            if (_disposed) return;
            float s = scaleFactor > 0f ? scaleFactor : 1f;
            if (Math.Abs(s - ScaleFactor) < 0.0001f) return;
            ScaleFactor = s;
            Metrics = new UiScaledMetrics(s);
            Action<UiScaledMetrics>? handler = MetricsChanged;
            if (handler != null) handler(Metrics);
        }

        /// <summary>
        /// 与宿主握手。宿主当前状态立刻生效，之后宿主每次变化都会同步过来。
        /// </summary>
        /// <param name="provider">宿主主题提供者。传 null 表示断开握手。</param>
        public void SyncFrom(IHostThemeProvider? provider)
        {
            if (_disposed) return;
            if (_host != null) _host.ThemeChanged -= OnHostThemeChanged;
            _host = provider;
            if (_host != null)
            {
                _host.ThemeChanged += OnHostThemeChanged;
                SetDark(_host.IsDark);
            }
        }

        private void OnHostThemeChanged()
        {
            IHostThemeProvider? host = _host;
            if (host == null) return;
            SetDark(host.IsDark);
        }

        /// <summary>
        /// 把当前主题推给内核根对象，并请求一次重绘。
        /// </summary>
        /// <param name="root">内核根对象。</param>
        public void ApplyTo(UiRoot root)
        {
            if (root == null) throw new ArgumentNullException(nameof(root));
            root.Theme = Theme;
            root.RequestFrame();
        }

        private static bool SameColors(UiTheme a, UiTheme b)
        {
            return a.LabelColor == b.LabelColor
                && a.ValueColor == b.ValueColor
                && a.AccentColor == b.AccentColor
                && a.CaretColor == b.CaretColor
                && a.FocusColor == b.FocusColor
                && a.SelectionColor == b.SelectionColor
                && a.GridLineColor == b.GridLineColor
                && a.PanelColor == b.PanelColor
                && a.RowStripeColor == b.RowStripeColor
                && a.RowHoverColor == b.RowHoverColor
                && a.PopupBgColor == b.PopupBgColor
                && a.PassColor == b.PassColor
                && a.FailColor == b.FailColor
                && a.UnknownColor == b.UnknownColor
                && a.WindowBgColor == b.WindowBgColor
                && a.ToolbarBgColor == b.ToolbarBgColor
                && a.ToolbarBorderColor == b.ToolbarBorderColor
                && a.ToolbarButtonBgColor == b.ToolbarButtonBgColor
                && a.ToolbarButtonActiveBgColor == b.ToolbarButtonActiveBgColor
                && a.ToolbarButtonTextColor == b.ToolbarButtonTextColor
                && a.GroupHeaderBgColor == b.GroupHeaderBgColor
                && a.GroupHeaderChipColor == b.GroupHeaderChipColor
                && a.StatusBgColor == b.StatusBgColor
                && a.StatusTextColor == b.StatusTextColor
                && a.RowSeparatorColor == b.RowSeparatorColor
                && a.SurfaceColor == b.SurfaceColor
                && a.BorderSubtleColor == b.BorderSubtleColor
                && a.BorderStrongColor == b.BorderStrongColor
                && a.TextSecondaryColor == b.TextSecondaryColor
                && a.TextDisabledColor == b.TextDisabledColor
                && a.StateHoverColor == b.StateHoverColor
                && a.StateActiveColor == b.StateActiveColor
                && a.StateFocusRingColor == b.StateFocusRingColor
                && a.StateDisabledSurfaceColor == b.StateDisabledSurfaceColor
                && a.ElevationShadowColor == b.ElevationShadowColor
                && a.SectionTitleColor == b.SectionTitleColor
                && a.SectionAccentColor == b.SectionAccentColor
                && a.SectionTitleFontSize == b.SectionTitleFontSize
                && a.CaptionFontSize == b.CaptionFontSize
                && a.ModernChrome == b.ModernChrome
                && a.CornerRadius == b.CornerRadius;
        }

        /// <summary>断开握手并释放订阅。</summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_host != null)
            {
                _host.ThemeChanged -= OnHostThemeChanged;
                _host = null;
            }
        }
    }
}
