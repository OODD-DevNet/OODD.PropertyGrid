// 设计令牌层：把「颜色 + 尺度 + 组件状态」拆成三层，供自绘内核与七条宿主样例共用。
//
// 参考的是组件库（TinyVue / Tiny Design 这类）的主题变量分层，不是照抄 CSS 变量名：
//   1) 基础尺度（primitive）——与主题无关的等比数列：间距 / 圆角 / 字号 / 浮起偏移。
//      TinyVue 叫 --tv-base-spacing-sm，这里叫 UiTokenScale.SpaceSm。
//   2) 语义色（semantic）——UiTheme 里那些 *Color 字段，按用途命名，不按色相命名
//      （SurfaceColor 而不是 LightBlueColor）。亮/暗/现代三套各自赋值。
//   3) 组件状态（component × state）——UiDesignTokens.Resolve(theme, state) 把语义色
//      按 hover / active / focus / disabled 组合成一组 Surface+Border+Text。
//      这就是 TinyVue 的 -bg-color-hover / -border-color-focus / -text-color-disabled。
//
// 纪律：所有令牌都是「取值」，不是「画法」。画法留在各控件的 ModernChrome 分支里，
// 旧主题（ModernChrome=false）一行新绘制都不会执行，12 张基线截图逐像素不变。

using System;
using SkiaSharp;
using OODD.Ui;

namespace OODD.Ui.Theme
{
    /// <summary>组件交互状态。控件把自己当前的状态告诉令牌层，令牌层给出该用哪组颜色。</summary>
    public enum UiComponentState
    {
        /// <summary>静止态。</summary>
        Normal = 0,

        /// <summary>指针悬停。</summary>
        Hover = 1,

        /// <summary>按下 / 已选中 / 弹层展开。</summary>
        Active = 2,

        /// <summary>键盘焦点（输入框正在编辑）。</summary>
        Focused = 3,

        /// <summary>禁用。</summary>
        Disabled = 4,
    }

    /// <summary>
    /// 基础尺度令牌：96dpi 基准的逻辑像素，与明暗主题无关。
    /// 每一组都是严格递增的等比数列，界面里不再散落 2f/4f/8f/12f 这类魔数。
    /// </summary>
    public static class UiTokenScale
    {
        // 间距：控件内边距、行内留白、卡片外边距。
        public const float SpaceXs = 2f;
        public const float SpaceSm = 4f;
        public const float SpaceMd = 8f;
        public const float SpaceLg = 12f;
        public const float SpaceXl = 16f;

        // 圆角：小控件 → 卡片 → 大弹层 → 胶囊。
        public const float RadiusSm = 4f;
        public const float RadiusMd = 8f;
        public const float RadiusLg = 12f;
        public const float RadiusPill = 999f;

        // 字号层级：辅助说明 < 正文 < 大正文 < 小节标题。
        public const float FontCaption = 10.5f;
        public const float FontBody = 13f;
        public const float FontBodyLarge = 14f;
        public const float FontTitle = 16f;

        // 焦点环：组件库里 focus 通常是「1px 实边框 + 2px 半透明外环」双层。
        public const float FocusRingWidth = 2f;
        public const float FocusRingSpread = 2f;

        // 浮起：卡片/工具条底下那一层软阴影。
        public const float ElevationOffsetY = 2f;
        public const byte ElevationAlpha = 36;
    }

    /// <summary>一组组件状态色。Resolve 的返回值，只读，不持有原生资源。</summary>
    public readonly struct UiStatePalette
    {
        /// <summary>构造一组状态色。</summary>
        /// <param name="surface">表面底色。</param>
        /// <param name="border">描边色。</param>
        /// <param name="text">文字色。</param>
        /// <param name="borderWidth">描边宽度（逻辑像素）。</param>
        public UiStatePalette(SKColor surface, SKColor border, SKColor text, float borderWidth)
        {
            Surface = surface;
            Border = border;
            Text = text;
            BorderWidth = borderWidth;
        }

        /// <summary>表面底色。</summary>
        public SKColor Surface { get; }

        /// <summary>描边色。</summary>
        public SKColor Border { get; }

        /// <summary>文字色。</summary>
        public SKColor Text { get; }

        /// <summary>描边宽度（逻辑像素）。</summary>
        public float BorderWidth { get; }
    }

    /// <summary>主题令牌解析：语义色 → 组件状态色。</summary>
    public static class UiDesignTokens
    {
        /// <summary>
        /// 按组件状态从主题里取一组颜色。纯函数，不碰画布，headless 可单测。
        /// 状态优先级由调用方决定（例如 disabled 永远压过 hover），这里只做一对一映射。
        /// </summary>
        /// <param name="theme">当前主题。</param>
        /// <param name="state">组件当前状态。</param>
        /// <returns>该状态的表面 / 描边 / 文字 / 描边宽度。</returns>
        public static UiStatePalette Resolve(UiTheme theme, UiComponentState state)
        {
            switch (state)
            {
                case UiComponentState.Disabled:
                    return new UiStatePalette(theme.StateDisabledSurfaceColor, theme.BorderSubtleColor,
                                              theme.TextDisabledColor, 1f);
                case UiComponentState.Focused:
                    return new UiStatePalette(theme.SurfaceColor, theme.FocusColor,
                                              theme.ValueColor, UiTokenScale.FocusRingWidth);
                case UiComponentState.Active:
                    return new UiStatePalette(theme.StateActiveColor, theme.AccentColor,
                                              theme.ValueColor, 1.5f);
                case UiComponentState.Hover:
                    return new UiStatePalette(theme.StateHoverColor, theme.BorderStrongColor,
                                              theme.LabelColor, 1f);
                case UiComponentState.Normal:
                default:
                    return new UiStatePalette(theme.SurfaceColor, theme.BorderSubtleColor,
                                              theme.LabelColor, 1f);
            }
        }

        /// <summary>某状态下的表面色。控件只想换底色时用这个短入口。</summary>
        /// <param name="theme">当前主题。</param>
        /// <param name="state">组件当前状态。</param>
        /// <returns>表面色。</returns>
        public static SKColor SurfaceOf(UiTheme theme, UiComponentState state)
        {
            return Resolve(theme, state).Surface;
        }

        /// <summary>圆角按尺度取，主题仍可整体覆盖（Modern 里把基准半径提到 8）。</summary>
        /// <param name="theme">当前主题。</param>
        /// <param name="small">是否取小一档的圆角。</param>
        /// <returns>圆角半径（逻辑像素）。</returns>
        public static float RadiusOf(UiTheme theme, bool small)
        {
            float baseRadius = theme.CornerRadius;
            return small ? Math.Min(UiTokenScale.RadiusSm, baseRadius) : baseRadius;
        }
    }

    /// <summary>
    /// 宿主外壳调色板：七个宿主样例的窗口底、卡片、描边、标题、副文本、强调色。
    /// 用纯 byte 常量而不是 SKColor，是因为七条腿各用各框架的 Color 类型
    /// （WPF / Avalonia / WinForms / Eto / MAUI / WinUI / Uno），只有数值能共用。
    /// 这样"同一套设计系统"是源码级事实，不是七份看起来差不多的魔数。
    /// </summary>
    public static class UiShellPalette
    {
        /// <summary>窗口底色 R。</summary>
        public const byte WindowR = 245;
        /// <summary>窗口底色 G。</summary>
        public const byte WindowG = 247;
        /// <summary>窗口底色 B。</summary>
        public const byte WindowB = 251;

        /// <summary>卡片底色 R。</summary>
        public const byte CardR = 255;
        /// <summary>卡片底色 G。</summary>
        public const byte CardG = 255;
        /// <summary>卡片底色 B。</summary>
        public const byte CardB = 255;

        /// <summary>描边色 R。</summary>
        public const byte BorderR = 203;
        /// <summary>描边色 G。</summary>
        public const byte BorderG = 213;
        /// <summary>描边色 B。</summary>
        public const byte BorderB = 225;

        /// <summary>主标题文字 R。</summary>
        public const byte TitleR = 15;
        /// <summary>主标题文字 G。</summary>
        public const byte TitleG = 23;
        /// <summary>主标题文字 B。</summary>
        public const byte TitleB = 42;

        /// <summary>次级文字 R。</summary>
        public const byte MutedR = 100;
        /// <summary>次级文字 G。</summary>
        public const byte MutedG = 116;
        /// <summary>次级文字 B。</summary>
        public const byte MutedB = 139;

        /// <summary>强调色 R。</summary>
        public const byte AccentR = 37;
        /// <summary>强调色 G。</summary>
        public const byte AccentG = 99;
        /// <summary>强调色 B。</summary>
        public const byte AccentB = 235;

        /// <summary>头部淡色带 R。</summary>
        public const byte BandR = 239;
        /// <summary>头部淡色带 G。</summary>
        public const byte BandG = 246;
        /// <summary>头部淡色带 B。</summary>
        public const byte BandB = 255;

        /// <summary>次级面板淡底 R（工具条禁用态、说明区）。</summary>
        public const byte SurfaceMutedR = 248;
        /// <summary>次级面板淡底 G。</summary>
        public const byte SurfaceMutedG = 250;
        /// <summary>次级面板淡底 B。</summary>
        public const byte SurfaceMutedB = 252;

        /// <summary>正文文字 R。</summary>
        public const byte BodyR = 51;
        /// <summary>正文文字 G。</summary>
        public const byte BodyG = 65;
        /// <summary>正文文字 B。</summary>
        public const byte BodyB = 85;

        /// <summary>字段标签文字 R。</summary>
        public const byte LabelR = 71;
        /// <summary>字段标签文字 G。</summary>
        public const byte LabelG = 85;
        /// <summary>字段标签文字 B。</summary>
        public const byte LabelB = 105;

        /// <summary>卡片圆角（各框架统一用这个数值）。</summary>
        public const double CardCornerRadius = 8d;

        /// <summary>卡片外边距（各框架统一用这个数值）。</summary>
        public const double CardMargin = 12d;
    }
}
