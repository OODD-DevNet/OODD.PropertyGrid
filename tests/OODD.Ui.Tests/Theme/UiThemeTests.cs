// 主题层的测试。
//
// 三条验收口径：
//   1. 亮暗两套里，每个颜色字段都有非默认值——不是"整份主题由一个字段决定"。
//   2. 同一个语义色在两套里的相对亮度不同（亮度现场算，不写死）。
//   3. 度量按 DPI 只缩放一次；逻辑度量在任何 DPI 下都一样。

using System;
using System.Collections.Generic;
using System.Reflection;
using SkiaSharp;
using Xunit;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Theme;

namespace OODD.Ui.Tests
{
    /// <summary>主题测试。</summary>
    public sealed class UiThemeTests
    {
        private static List<FieldInfo> ColorFields()
        {
            List<FieldInfo> fields = new List<FieldInfo>();
            FieldInfo[] all = typeof(UiTheme).GetFields(BindingFlags.Public | BindingFlags.Instance);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].FieldType == typeof(SKColor)) fields.Add(all[i]);
            }
            return fields;
        }

        /// <summary>亮暗两套里每个颜色字段都有值。</summary>
        [Fact]
        public void EveryColorField_HasAValue_InBothThemes()
        {
            UiTheme light = UiTheme.Light();
            UiTheme dark = UiTheme.Dark();

            List<FieldInfo> fields = ColorFields();
            Assert.True(fields.Count >= 10, "颜色字段只有 " + fields.Count + " 个，主题契约不对");

            for (int i = 0; i < fields.Count; i++)
            {
                SKColor lightValue = (SKColor)fields[i].GetValue(light)!;
                SKColor darkValue = (SKColor)fields[i].GetValue(dark)!;

                Assert.NotEqual(default(SKColor), lightValue);
                Assert.NotEqual(default(SKColor), darkValue);
                Assert.True(lightValue.Alpha > 0, fields[i].Name + " 在浅色主题里是全透明的");
                Assert.True(darkValue.Alpha > 0, fields[i].Name + " 在深色主题里是全透明的");
            }
        }

        /// <summary>
        /// 深色主题不是由单个字段决定的：现场数出到底有几个颜色字段不同。
        /// </summary>
        [Fact]
        public void DarkTheme_IsNotDecidedByASingleField()
        {
            UiTheme light = UiTheme.Light();
            UiTheme dark = UiTheme.Dark();

            List<FieldInfo> fields = ColorFields();
            List<string> differing = new List<string>();
            for (int i = 0; i < fields.Count; i++)
            {
                SKColor lightValue = (SKColor)fields[i].GetValue(light)!;
                SKColor darkValue = (SKColor)fields[i].GetValue(dark)!;
                if (!lightValue.Equals(darkValue)) differing.Add(fields[i].Name);
            }

            Assert.True(differing.Count >= 2,
                "亮暗两套只有 " + differing.Count + " 个颜色字段不同（" + string.Join("、", differing)
                + "），说明深色主题是由单个字段决定的");
            Assert.True(differing.Count >= fields.Count / 2,
                "亮暗两套只差 " + differing.Count + "/" + fields.Count + " 个字段，整套主题没有真正分开");
        }

        /// <summary>
        /// 同一个语义色在两套里的相对亮度不同。亮度现场算。
        /// </summary>
        [Fact]
        public void TheSameNaturalColor_HasDifferentRelativeLuminance_InTheTwoThemes()
        {
            UiTheme light = UiTheme.Light();
            UiTheme dark = UiTheme.Dark();

            double lightPanel = UiColorMath.RelativeLuminance(light.PanelColor);
            double darkPanel = UiColorMath.RelativeLuminance(dark.PanelColor);

            Assert.True(darkPanel < lightPanel,
                "深色主题的面板亮度 " + darkPanel + " 不比浅色的 " + lightPanel + " 低");
            Assert.True(lightPanel - darkPanel > 0.5,
                "两套面板色的相对亮度只差 " + (lightPanel - darkPanel) + "，深浅色没有真的分开");

            // 所有在两套里取值不同的颜色，亮度也必须不同。
            List<FieldInfo> fields = ColorFields();
            for (int i = 0; i < fields.Count; i++)
            {
                SKColor lightValue = (SKColor)fields[i].GetValue(light)!;
                SKColor darkValue = (SKColor)fields[i].GetValue(dark)!;
                if (lightValue.Equals(darkValue)) continue;

                double ll = UiColorMath.RelativeLuminance(lightValue);
                double dl = UiColorMath.RelativeLuminance(darkValue);
                Assert.True(Math.Abs(ll - dl) > 1e-6,
                    fields[i].Name + " 在两套里的相对亮度相同（" + ll + "），深浅色没分开");
            }
        }

        /// <summary>
        /// 相对亮度是算出来的，不是查表：纯黑是 0，纯白是 1。
        /// </summary>
        [Fact]
        public void RelativeLuminance_IsComputed_NotLookedUp()
        {
            Assert.Equal(0d, UiColorMath.RelativeLuminance(SKColors.Black), 6);
            Assert.Equal(1d, UiColorMath.RelativeLuminance(SKColors.White), 6);

            // 中灰应当落在黑白之间。
            double gray = UiColorMath.RelativeLuminance(new SKColor(128, 128, 128));
            Assert.True(gray > 0d && gray < 1d, "中灰的相对亮度 " + gray + " 不在 0 与 1 之间");
        }

        /// <summary>
        /// 度量按 DPI 只缩放一次：再换算一次就变成四倍。
        /// </summary>
        [Fact]
        public void ScaledMetrics_ScaleExactlyOnce()
        {
            UiScaledMetrics metrics = new UiScaledMetrics(2f);

            Assert.Equal(UiMetrics.IndentWidth * 2f, metrics.IndentWidth, 3);
            Assert.Equal(UiMetrics.RowGap * 2f, metrics.RowGap, 3);
            Assert.Equal(UiMetrics.MinimumColumnWidth * 2f, metrics.MinimumColumnWidth, 3);

            float once = metrics.ToDevice(UiMetrics.IndentWidth);
            float twice = metrics.ToDevice(metrics.ToDevice(UiMetrics.IndentWidth));

            Assert.Equal(UiMetrics.IndentWidth * 2f, once, 3);
            Assert.Equal(once * 2f, twice, 3);
            Assert.True(Math.Abs(twice - once) > 0.001f, "再换算一次与只换算一次没有区别，这条断言没有意义");
        }

        /// <summary>逻辑度量与 DPI 无关：换 DPI 只改缩放后的度量。</summary>
        [Fact]
        public void LogicalMetrics_AreDpiIndependent()
        {
            UiScaledMetrics at100 = new UiScaledMetrics(1f);
            UiScaledMetrics at200 = new UiScaledMetrics(2f);

            Assert.Equal(UiMetrics.IndentWidth, at100.IndentWidth, 3);
            Assert.Equal(at100.IndentWidth * 2f, at200.IndentWidth, 3);
            Assert.Equal(at100.RowGap, at200.RowGap / 2f, 3);
        }

        /// <summary>
        /// 宿主握手：宿主说深色，内核就切到深色；宿主再喊一声，内核跟着切。
        /// </summary>
        [Fact]
        public void HostHandshake_AppliesTheHostsDarkFlag()
        {
            FakeHostTheme host = new FakeHostTheme { IsDark = true };
            using (UiThemeController controller = new UiThemeController())
            {
                controller.SyncFrom(host);
                Assert.True(controller.IsDark);
                Assert.Equal(UiTheme.Dark().PanelColor, controller.Theme.PanelColor);
                Assert.Equal(UiTheme.Dark().LabelColor, controller.Theme.LabelColor);

                // 宿主自己变了，内核跟着变。
                host.IsDark = false;
                host.RaiseThemeChanged();
                Assert.False(controller.IsDark);
                Assert.Equal(UiTheme.Light().PanelColor, controller.Theme.PanelColor);
                Assert.Equal(UiTheme.Light().LabelColor, controller.Theme.LabelColor);
            }
        }

        /// <summary>
        /// 主题变化要请求一帧：换了配色不重画，屏幕上还是旧颜色。
        /// </summary>
        [Fact]
        public void ApplyingTheTheme_RequestsAFrame()
        {
            using (UiTestHost host = new UiTestHost())
            using (UiRoot root = new UiRoot(host))
            using (UiThemeController controller = new UiThemeController())
            {
                int before = root.Frames.FrameRequestCount;
                controller.SetDark(true);
                controller.ApplyTo(root);

                Assert.True(root.Frames.FrameRequestCount > before,
                    "换主题没有请求帧，重画不会发生");
                Assert.Equal(UiTheme.Dark().PanelColor, root.Theme.PanelColor);
            }
        }

        /// <summary>切换主题会触发事件；切到同一个状态不发事件。</summary>
        [Fact]
        public void Toggling_NotifiesOnce()
        {
            using (UiThemeController controller = new UiThemeController())
            {
                int changes = 0;
                controller.ThemeChanged += theme => changes++;

                controller.SetDark(true);
                Assert.Equal(1, changes);

                // 负对照：已经在深色，再切深色不发事件。
                controller.SetDark(true);
                Assert.Equal(1, changes);

                controller.Toggle();
                Assert.Equal(2, changes);
                Assert.False(controller.IsDark);
            }
        }

        /// <summary>可注入的宿主主题来源。</summary>
        private sealed class FakeHostTheme : IHostThemeProvider
        {
            /// <summary>宿主当前是不是深色。</summary>
            public bool IsDark { get; set; }

            /// <summary>宿主主题变化时触发。</summary>
            public event Action? ThemeChanged;

            /// <summary>通知内核宿主主题变了。</summary>
            public void RaiseThemeChanged()
            {
                Action? handler = ThemeChanged;
                if (handler != null) handler();
            }
        }
    }
}
