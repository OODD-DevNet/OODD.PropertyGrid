// 0.33 批：补 0.32 缺的「握手行为」判据。
//
// 0.32 只钉住了接线完备（源码级），FollowSystemTheme 本身没有无头行为断言——
// 当时判断需要造基座测试宿主（抽象成员多）。本批发现 WinFormsHarness.Host 就是
// UiHostBase 子类且完全无头，直接拿它取证即可：provider 当前状态立刻生效，
// 之后每次 ThemeChanged 都把 Root.Theme 换成对应深浅档并请求一帧。
// 平台事件是否真的触发仍归 U11；这里测的是「平台桥已经报了主题变化」之后的握手链。

using System;
using OODD.Ui.Theme;
using Xunit;

namespace OODD.Ui.Hosts.WinForms.Tests
{
    /// <summary>基座 FollowSystemTheme 握手链的行为判据（无头）。</summary>
    public sealed class SystemThemeHandshakeTests
    {
        [Fact]
        public void 跟随前已是深色_握手立刻把内核主题换成Dark()
        {
            using var harness = new WinFormsHarness(new { Text = "x" });
            var provider = new FakeThemeProvider { IsDark = true };

            harness.Host.FollowSystemTheme(provider);

            Assert.Equal(UiTheme.Dark().PanelColor, harness.Host.Root.Theme.PanelColor);
        }

        [Fact]
        public void 握手后provider报深色_内核换主题并请求一帧()
        {
            using var harness = new WinFormsHarness(new { Text = "x" });
            var provider = new FakeThemeProvider { IsDark = false };
            harness.Host.FollowSystemTheme(provider);
            Assert.Equal(UiTheme.Light().PanelColor, harness.Host.Root.Theme.PanelColor);
            int frames = harness.Host.Root.Frames.FrameRequestCount;

            provider.SetDark(true);

            Assert.Equal(UiTheme.Dark().PanelColor, harness.Host.Root.Theme.PanelColor);
            Assert.True(harness.Host.Root.Frames.FrameRequestCount > frames, "主题换了却没请求重绘：UI 不会刷新");
        }

        [Fact]
        public void 握手后provider报回浅色_内核换回来并再请求一帧()
        {
            using var harness = new WinFormsHarness(new { Text = "x" });
            var provider = new FakeThemeProvider { IsDark = true };
            harness.Host.FollowSystemTheme(provider);
            int frames = harness.Host.Root.Frames.FrameRequestCount;

            provider.SetDark(false);

            Assert.Equal(UiTheme.Light().PanelColor, harness.Host.Root.Theme.PanelColor);
            Assert.True(harness.Host.Root.Frames.FrameRequestCount > frames, "切回浅色后没请求重绘");
        }

        [Fact]
        public void provider报同一个深浅状态_不重复换主题也不多要一帧()
        {
            using var harness = new WinFormsHarness(new { Text = "x" });
            var provider = new FakeThemeProvider { IsDark = true };
            harness.Host.FollowSystemTheme(provider);
            int frames = harness.Host.Root.Frames.FrameRequestCount;

            // 同状态调用：控制器同值早退，不发 ThemeChanged。
            provider.SetDark(true);

            Assert.Equal(UiTheme.Dark().PanelColor, harness.Host.Root.Theme.PanelColor);
            Assert.Equal(frames, harness.Host.Root.Frames.FrameRequestCount);
        }

        /// <summary>替身 provider：只记深浅状态、手动喊 ThemeChanged，不碰任何平台 API。</summary>
        private sealed class FakeThemeProvider : IHostThemeProvider
        {
            private bool _dark;

            public bool IsDark
            {
                get { return _dark; }
                set { _dark = value; }
            }

            public event Action? ThemeChanged;

            public void SetDark(bool dark)
            {
                if (_dark == dark) return;
                _dark = dark;
                Action? handler = ThemeChanged;
                if (handler != null) handler();
            }
        }
    }
}
