// (c) 输入法状态机（带负对照）与 (g) MAUI 专属纪律。
//
// (c)：组合串进来 → 进入组合态；提交 → 回到非组合态；
//      负对照：直接落盘的正文（英文/数字）**不进**组合态。
//
// (g)：  · 文本只交付一次：只挂平台层，MAUI 层那一路响了不起作用；
//      · 点击穿透走平台层：平台层关掉命中测试，MAUI 层的 InputTransparent 一个字节都不碰；
//      · 弹层收起后要把焦点还给主窗口的输入法代理（否则接着打的字进不来）。

using System;
using OODD.PropertyGrid.Samples;
using OODD.Ui;
using OODD.Ui.Editors;
using SkiaSharp;
using Xunit;

namespace OODD.Ui.Hosts.Maui.Tests
{
    public sealed class MauiHostImeTests
    {
        [Fact]
        public void 组合串进来_进入组合态_提交后回到非组合态()
        {
            using var fixture = new MauiHostFixture(new DeviceModel());

            fixture.Host.ImeComposition("ni", 2);
            Assert.True(fixture.Host.IsComposing, "组合串进来之后应当处于组合态。");
            Assert.Equal("ni", fixture.Host.CompositionText);

            fixture.Host.ImeCommit("你");
            Assert.False(fixture.Host.IsComposing, "提交之后应当退出组合态。");
            Assert.Equal(string.Empty, fixture.Host.CompositionText);
        }

        [Fact]
        public void 负对照_直接落盘的正文不进组合态()
        {
            using var fixture = new MauiHostFixture(new DeviceModel());

            fixture.Host.ImeText("ab");

            Assert.False(fixture.Host.IsComposing, "直接落盘的正文不进组合态。");
            Assert.Equal(string.Empty, fixture.Host.CompositionText);
        }

        [Fact]
        public void 只挂平台层_Maui层响了不起作用_平台层响一次交付一次()
        {
            using var fixture = new MauiHostFixture(new DeviceModel());
            var proxy = new FakeImeProxy();
            var relay = new MauiImeRelay(proxy, fixture.Host);
            relay.Attach();

            // 订阅层：只有平台层这一路。
            Assert.Equal(new[] { "platform" }, relay.SubscribedLayers);

            // MAUI 层那一路（Entry.TextChanged）即使响了也不该有交付。
            proxy.RaiseMauiLayerTextChanged();
            Assert.Equal(0, relay.DeliveredCount);

            // 平台层响一次 → 交付一次。
            proxy.SetTextFromPlatform("a");
            proxy.RaisePlatformTextChanged();
            Assert.Equal(1, relay.DeliveredCount);
            Assert.Equal("a", relay.LastDeliveredText);
        }

        [Fact]
        public void 端到端_一个字符只落一次_缓冲区里多一个字符而不是两个()
        {
            using var fixture = new MauiHostFixture(new DeviceModel());
            fixture.Render();
            fixture.Host.FocusGrid();

            int index = MauiGridLocator.RowIndexOf(fixture.Grid, nameof(DeviceModel.Name));
            Assert.True(index >= 0, "投影里找不到 Name 行。");
            fixture.Grid.ActiveRowIndex = index;
            Assert.True(fixture.Grid.BeginEdit(), "文本格应当能进入编辑态。");

            var editor = fixture.Grid.GetEditor(index) as TextEditor;
            Assert.True(editor != null, "Name 行的编辑器应当是文本编辑器。");
            string before = editor!.Cell.Text;

            var proxy = new FakeImeProxy();
            var relay = new MauiImeRelay(proxy, fixture.Host);
            relay.Attach();
            proxy.SetTextFromPlatform("a");
            proxy.RaisePlatformTextChanged();

            Assert.Equal(1, relay.DeliveredCount);
            Assert.Equal(before + "a", editor.Cell.Text);
        }

        [Fact]
        public void 点击穿透走平台层_不碰Maui层的InputTransparent()
        {
            using var fixture = new MauiHostFixture(new DeviceModel());
            var proxy = new FakeImeProxy();
            var relay = new MauiImeRelay(proxy, fixture.Host);

            relay.Attach();

            Assert.True(proxy.Logged("platform-hit-test=false"),
                "点击穿透必须落在平台层（WinUI TextBox 的 IsHitTestVisible）。实际日志：" + string.Join(" | ", proxy.Log));
            Assert.False(proxy.Logged("InputTransparent"),
                "不许碰 MAUI 层的 InputTransparent：置 true 有可能让 MAUI 自己的 RequestFocus 拒绝聚焦。实际日志：" + string.Join(" | ", proxy.Log));
        }

        [Fact]
        public void 弹层收起_触发焦点归还出口()
        {
            using var fixture = new MauiHostFixture(new DeviceModel());
            fixture.Render();

            bool restored = false;
            bool closed = false;
            fixture.Host.FocusRestoreRequested += () => restored = true;
            fixture.Host.PopupClosed += () => closed = true;

            SKRect value = MauiGridLocator.ValueCell(fixture.Grid, nameof(DeviceModel.Mode));
            fixture.Host.PointerDown(
                value.Left + value.Width * 0.5f,
                value.Top + value.Height * 0.5f,
                PointerButton.Primary);
            Assert.True(fixture.Host.Events.Popups.IsOpen, "点枚举值格应当打开弹层。");

            fixture.Host.ClosePopup();

            Assert.True(closed, "弹层收起必须通知宿主。");
            Assert.True(restored, "弹层收起必须触发焦点归还出口（焦点还给主窗的输入法代理）。");
        }
    }
}
