using System;
using System.Reflection;
using OODD.Ui;
using SkiaSharp;
using Xunit;

namespace OODD.Ui.Tests.Theme
{
    /// <summary>第二十五批：现代预设只走显式开关，旧主题仍保持逐像素基线。</summary>
    public sealed class UiThemeModernTests
    {
        [Fact]
        public void ModernPreset_EnablesChrome_WithoutMovingTheLegacySamplingColors()
        {
            UiTheme light = UiTheme.Light();
            UiTheme dark = UiTheme.Dark();
            UiTheme modern = UiTheme.Modern();

            Assert.False(light.ModernChrome);
            Assert.False(dark.ModernChrome);
            Assert.True(modern.ModernChrome);
            Assert.True(modern.CornerRadius > light.CornerRadius,
                "现代圆角=" + modern.CornerRadius + " 旧圆角=" + light.CornerRadius);

            // 截图探针按这些颜色取样；Light() 一个都不能动。
            Assert.Equal(new SKColor(221, 221, 221), light.GridLineColor);
            Assert.Equal(new SKColor(250, 250, 250), light.PanelColor);
            Assert.Equal(new SKColor(150, 150, 150), light.UnknownColor);
            Assert.NotEqual(light.AccentColor, modern.AccentColor);
        }

        [Fact]
        public void ModernPreset_UsesHandyControlBlue_AcrossAccentFocusAndGroupMarkers()
        {
            UiTheme modern = UiTheme.Modern();

            // HandyControl 明快蓝：勾选框填充、下拉箭头、焦点环、分组竖条都取这组令牌。
            // 与旧主题的 AccentColor 必须明显不同（否则"换风格"是假动作）。
            Assert.Equal(new SKColor(33, 150, 243), modern.AccentColor);
            Assert.Equal(modern.AccentColor, modern.FocusColor);
            Assert.Equal(modern.AccentColor, modern.SectionAccentColor);
            Assert.True(modern.GroupHeaderBgColor.Blue > modern.GroupHeaderBgColor.Red,
                "分组头底应偏蓝，当前=" + modern.GroupHeaderBgColor);
            Assert.True(modern.GroupHeaderChipColor.Blue > modern.GroupHeaderChipColor.Red,
                "分组胶囊应偏蓝，当前=" + modern.GroupHeaderChipColor);
        }

        [Fact]
        public void ModernPreset_KeepsBlankBandBackgroundsAboveTheNonWhiteThreshold()
        {
            UiTheme modern = UiTheme.Modern();
            Assert.True(IsBlankSafe(modern.PanelColor), "PanelColor=" + modern.PanelColor);
            Assert.True(IsBlankSafe(modern.WindowBgColor), "WindowBgColor=" + modern.WindowBgColor);
            Assert.True(IsBlankSafe(modern.StatusBgColor), "StatusBgColor=" + modern.StatusBgColor);
            Assert.True(IsBlankSafe(modern.RowStripeColor), "RowStripeColor=" + modern.RowStripeColor);
        }

        [Fact]
        public void ModernPreset_InitializesEveryModernColorToken()
        {
            UiTheme modern = UiTheme.Modern();
            string[] names =
            {
                "WindowBgColor", "ToolbarBgColor", "ToolbarBorderColor",
                "ToolbarButtonBgColor", "ToolbarButtonActiveBgColor", "ToolbarButtonTextColor",
                "GroupHeaderBgColor", "GroupHeaderChipColor", "StatusBgColor",
                "StatusTextColor", "RowSeparatorColor",
            };

            for (int i = 0; i < names.Length; i++)
            {
                FieldInfo? field = typeof(UiTheme).GetField(names[i], BindingFlags.Public | BindingFlags.Instance);
                Assert.True(field != null, "缺少视觉令牌字段：" + names[i]);
                SKColor color = (SKColor)field!.GetValue(modern)!;
                Assert.NotEqual(default(SKColor), color);
                Assert.True(color.Alpha > 0, names[i] + " alpha=" + color.Alpha);
            }
        }

        private static bool IsBlankSafe(SKColor color)
        {
            return color.Red > 247 && color.Green > 247 && color.Blue > 247;
        }
    }
}
