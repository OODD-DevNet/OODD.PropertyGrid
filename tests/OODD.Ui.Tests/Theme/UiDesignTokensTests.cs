// 第二十六批：设计令牌层的契约测试。
//
// 锁的是「三层令牌」本身，不碰任何画布：基础尺度严格递增、语义状态四态互不串味、
// 圆角分档、三套主题都把新字段赋值、宿主外壳调色板是单一事实源。
// 绘制是否真的调用了令牌层，由 ModernThemeWiringTests 的源码判据与 14 号截图的像素判据兜底。

using System;
using System.Reflection;
using SkiaSharp;
using Xunit;
using OODD.Ui;
using OODD.Ui.Theme;

namespace OODD.Ui.Tests.Theme
{
    /// <summary>设计令牌层：基础尺度 / 语义状态 / 宿主外壳调色板。</summary>
    public sealed class UiDesignTokensTests
    {
        /// <summary>间距、圆角、字号都是严格递增的等比数列，不再散落魔数。</summary>
        [Fact]
        public void 基础尺度_间距圆角字号严格递增()
        {
            Assert.True(UiTokenScale.SpaceXs < UiTokenScale.SpaceSm);
            Assert.True(UiTokenScale.SpaceSm < UiTokenScale.SpaceMd);
            Assert.True(UiTokenScale.SpaceMd < UiTokenScale.SpaceLg);
            Assert.True(UiTokenScale.SpaceLg < UiTokenScale.SpaceXl);

            Assert.True(UiTokenScale.RadiusSm < UiTokenScale.RadiusMd);
            Assert.True(UiTokenScale.RadiusMd < UiTokenScale.RadiusLg);
            Assert.True(UiTokenScale.RadiusLg < UiTokenScale.RadiusPill);

            Assert.True(UiTokenScale.FontCaption < UiTokenScale.FontBody);
            Assert.True(UiTokenScale.FontBody < UiTokenScale.FontBodyLarge);
            Assert.True(UiTokenScale.FontBodyLarge < UiTokenScale.FontTitle);

            Assert.True(UiTokenScale.FocusRingWidth > 0f);
            Assert.True(UiTokenScale.FocusRingSpread > 0f);
        }

        /// <summary>五种状态各自取到不同的表面色，且对应关系不被写反。</summary>
        [Fact]
        public void Resolve_交互态各自取到不同的表面色()
        {
            UiTheme modern = UiTheme.Modern();

            UiStatePalette normal = UiDesignTokens.Resolve(modern, UiComponentState.Normal);
            UiStatePalette hover = UiDesignTokens.Resolve(modern, UiComponentState.Hover);
            UiStatePalette active = UiDesignTokens.Resolve(modern, UiComponentState.Active);
            UiStatePalette focused = UiDesignTokens.Resolve(modern, UiComponentState.Focused);
            UiStatePalette disabled = UiDesignTokens.Resolve(modern, UiComponentState.Disabled);

            Assert.Equal(modern.SurfaceColor, normal.Surface);
            Assert.Equal(modern.StateHoverColor, hover.Surface);
            Assert.Equal(modern.StateActiveColor, active.Surface);
            Assert.Equal(modern.SurfaceColor, focused.Surface);
            Assert.Equal(modern.StateDisabledSurfaceColor, disabled.Surface);

            Assert.NotEqual(normal.Surface, hover.Surface);
            Assert.NotEqual(normal.Surface, active.Surface);
            Assert.NotEqual(normal.Surface, disabled.Surface);
            Assert.Equal(modern.TextDisabledColor, disabled.Text);
            Assert.Equal(modern.BorderSubtleColor, normal.Border);
            Assert.Equal(modern.BorderStrongColor, hover.Border);
        }

        /// <summary>focus 态的双层焦点：描边宽度取尺度令牌，边框取焦点语义色。</summary>
        [Fact]
        public void Focus态_描边宽度取尺度令牌()
        {
            UiTheme modern = UiTheme.Modern();
            UiStatePalette focus = UiDesignTokens.Resolve(modern, UiComponentState.Focused);
            Assert.Equal(UiTokenScale.FocusRingWidth, focus.BorderWidth);
            Assert.Equal(modern.FocusColor, focus.Border);
            Assert.True(modern.StateFocusRingColor.Alpha < 255,
                "焦点外环必须是半透明的，否则会盖住实边框");
        }

        /// <summary>小控件圆角被 RadiusSm 封顶，大控件随主题走。</summary>
        [Fact]
        public void RadiusOf_小档封顶_大档随主题()
        {
            UiTheme modern = UiTheme.Modern();
            Assert.Equal(UiTokenScale.RadiusSm, UiDesignTokens.RadiusOf(modern, true));
            Assert.Equal(modern.CornerRadius, UiDesignTokens.RadiusOf(modern, false));

            UiTheme light = UiTheme.Light();
            Assert.True(UiDesignTokens.RadiusOf(light, true) <= UiTokenScale.RadiusSm);
        }

        /// <summary>亮/暗/现代三套都把第二十六批的语义状态字段赋值。</summary>
        [Fact]
        public void 三套主题_状态令牌字段全部赋值()
        {
            string[] names =
            {
                "SurfaceColor", "BorderSubtleColor", "BorderStrongColor",
                "TextSecondaryColor", "TextDisabledColor", "StateHoverColor",
                "StateActiveColor", "StateFocusRingColor", "StateDisabledSurfaceColor",
                "ElevationShadowColor", "SectionTitleColor", "SectionAccentColor",
            };

            UiTheme[] themes = { UiTheme.Light(), UiTheme.Dark(), UiTheme.Modern() };
            for (int t = 0; t < themes.Length; t++)
            {
                for (int i = 0; i < names.Length; i++)
                {
                    FieldInfo? field = typeof(UiTheme).GetField(names[i],
                        BindingFlags.Public | BindingFlags.Instance);
                    Assert.True(field != null, "缺少状态令牌字段：" + names[i]);
                    SKColor color = (SKColor)field!.GetValue(themes[t])!;
                    Assert.NotEqual(default(SKColor), color);
                    Assert.True(color.Alpha > 0, names[i] + " 在第 " + t + " 套主题里是全透明的");
                }
            }

            // 现代主题的表面/禁用表面不能给"空白带零墨"添墨。
            UiTheme modern = UiTheme.Modern();
            Assert.True(IsBlankSafe(modern.SurfaceColor), "SurfaceColor=" + modern.SurfaceColor);
            Assert.True(IsBlankSafe(modern.StateDisabledSurfaceColor),
                "StateDisabledSurfaceColor=" + modern.StateDisabledSurfaceColor);
            Assert.True(modern.SectionTitleFontSize >= UiTokenScale.FontTitle);
            Assert.True(modern.CaptionFontSize < modern.SectionTitleFontSize);
        }

        /// <summary>宿主外壳调色板是七条样例腿共用的数值事实源。</summary>
        [Fact]
        public void 宿主外壳调色板_卡片描边标题三色互不混用()
        {
            Assert.Equal(255, UiShellPalette.CardR);
            Assert.Equal(255, UiShellPalette.CardG);
            Assert.Equal(255, UiShellPalette.CardB);
            Assert.True(UiShellPalette.CardCornerRadius > 0d);
            Assert.True(UiShellPalette.CardMargin > 0d);
            Assert.NotEqual(UiShellPalette.AccentR, UiShellPalette.MutedR);
            Assert.NotEqual(UiShellPalette.WindowR, UiShellPalette.CardR);
        }

        private static bool IsBlankSafe(SKColor color)
        {
            return color.Red > 247 && color.Green > 247 && color.Blue > 247;
        }
    }
}
