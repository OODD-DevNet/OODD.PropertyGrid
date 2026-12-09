// Eto 腿的行为验收：A 层（纯逻辑宿主）能不能把内核接到表面上。
//
// 每条"没有/不改变"的断言都配了同一块表面/同一个计数器上的正对照：
//   · 渲染前零墨 ←→ 渲染后有墨；
//   · 空闲零帧   ←→ 交互后立刻要一帧；
//   · 空文本不改 ←→ 提交通道确实把字符送进编辑器。
// 关掉对应机制（不画、不请求帧、不接 ImeText）时，配对的另一半必然翻红。

using System;
using Eto.Forms;
using OODD.Ui;
using OODD.Ui.Editors;
using Xunit;

namespace OODD.Ui.Hosts.Eto.Tests
{
    /// <summary>Eto 腿的行为与映射验收。</summary>
    public sealed class EtoBehaviourTests
    {
        [Fact]
        public void 渲染一帧之后画面上有墨()
        {
            using var harness = new EtoHarness(new EtoProbeModel());

            // 负对照：同一块表面还没画过一帧时必须一个墨点都没有。
            // 少了这一条，"渲染什么都没干"也会让下面的 > 0 变成空断言。
            Assert.Equal(0, harness.Ink());

            harness.Render();

            Assert.True(harness.Ink() > 0, "画完一帧仍无墨——A 层没有把内核画面搬到表面上");
        }

        [Fact]
        public void 画布没有预乘缩放_由基座乘且只乘一次()
        {
            using var harness = new EtoHarness(new EtoProbeModel());

            // Eto 绘制回调给的是 GDI+ Graphics，缩放不在 CTM 里；
            // 若这里返回 true，基座就不再乘，200% 下整幅画面会缩成四分之一。
            Assert.False(harness.Host.IsCanvasPreScaled);

            harness.Render(2f);
            Assert.True(harness.Ink() > 0, "200% 下也必须出墨");
        }

        [Fact]
        public void 交互之后要求重绘_空闲不请求()
        {
            using var harness = new EtoHarness(new EtoProbeModel());
            harness.Render();
            harness.RepaintRequests = 0;

            // 负对照：空闲时既不交互也不动画，不该再排一次绘制。
            harness.Render();
            Assert.Equal(0, harness.RepaintRequests);

            // 正对照：一次行导航立刻推一次"请宿主排绘制"。
            harness.Host.KeyDown(new KeyInfo(KeyAction.Down));
            Assert.Equal(1, harness.RepaintRequests);
        }

        [Fact]
        public void 一轮之内的多次输入只推一次重绘请求()
        {
            using var harness = new EtoHarness(new EtoProbeModel());
            harness.Render();
            harness.RepaintRequests = 0;

            harness.Host.KeyDown(new KeyInfo(KeyAction.Down));
            harness.Host.KeyDown(new KeyInfo(KeyAction.Up));
            harness.Host.PointerDown(10f, 10f, PointerButton.Primary);
            harness.Host.PointerUp(10f, 10f, PointerButton.None);

            Assert.Equal(1, harness.RepaintRequests);
        }

        [Fact]
        public void ImeText是提交通道_空文本不进内核()
        {
            using var harness = new EtoHarness(new EtoProbeModel());
            harness.Render();

            // 焦点要先落到网格上（真实宿主拿到键盘焦点时调的就是 FocusGrid）：
            // 没有焦点时归一化按键不会进入网格，活动行仍是 -1，后面拿不到编辑器。
            harness.Host.FocusGrid();

            // 先选中一行再进入编辑态：非编辑态的字符输入本来就该被网格丢掉。
            harness.Host.KeyDown(new KeyInfo(KeyAction.Down));
            harness.Host.KeyDown(new KeyInfo(KeyAction.Enter));
            var channel = harness.Grid.GetEditor(harness.Grid.ActiveRowIndex) as IUiValueChannel;
            Assert.NotNull(channel);
            string before = channel!.DisplayText;

            harness.Host.ImeText(string.Empty);
            Assert.Equal(before, channel.DisplayText);

            // 正对照：提交一个字符，当前格的显示文本必须变。
            harness.Host.ImeText("7");
            Assert.NotEqual(before, channel.DisplayText);
            Assert.True(channel.DisplayText.IndexOf("7", StringComparison.Ordinal) >= 0);
        }

        [Fact]
        public void Eto没有组合区通道_显式降级为未组合()
        {
            using var harness = new EtoHarness(new EtoProbeModel());

            // 负对照：本腿不假装能显示拼音组合区，IsComposing 恒为 false。
            harness.Host.ImeComposition("pin", 3);
            Assert.False(harness.Host.IsComposing);
        }

        [Fact]
        public void 剪贴板出口读写接得上()
        {
            using var harness = new EtoHarness(new EtoProbeModel());

            Assert.Equal(string.Empty, harness.Host.GetClipboardText());

            harness.Host.SetClipboardText("copied");
            Assert.Equal("copied", harness.Clipboard);
            Assert.Equal("copied", harness.Host.GetClipboardText());
        }

        [Fact]
        public void 键映射按Eto枚举名写_不照抄Win32虚拟键码()
        {
            // 正对照：功能键映射到内核动作。
            Assert.Equal(KeyAction.Enter, EtoKeyMap.ToKeyAction(Keys.Enter));
            Assert.Equal(KeyAction.Escape, EtoKeyMap.ToKeyAction(Keys.Escape));
            Assert.Equal(KeyAction.Left, EtoKeyMap.ToKeyAction(Keys.Left));
            Assert.Equal(KeyAction.PageDown, EtoKeyMap.ToKeyAction(Keys.PageDown));

            // 负对照（这条最关键）：0x0D 是 Win32 的 VK_RETURN，
            // 但在 Eto 的 Keys 里它是别的键。照抄 Win32 常量会让"回车"静默映射错。
            Assert.Equal(KeyAction.None, EtoKeyMap.ToKeyAction((Keys)0x0D));
        }

        [Fact]
        public void 指针映射三种按键_未知按键落到None()
        {
            Assert.Equal(PointerButton.Primary, EtoKeyMap.ToPointerButton(MouseButtons.Primary));
            Assert.Equal(PointerButton.Secondary, EtoKeyMap.ToPointerButton(MouseButtons.Alternate));
            Assert.Equal(PointerButton.Middle, EtoKeyMap.ToPointerButton(MouseButtons.Middle));
            Assert.Equal(PointerButton.None, EtoKeyMap.ToPointerButton(MouseButtons.None));
        }

        [Fact]
        public void ASCII判定_汉字与空串都不算纯ASCII()
        {
            Assert.True(EtoKeyMap.IsPlainAscii("abc123"));
            Assert.False(EtoKeyMap.IsPlainAscii("中"));
            Assert.False(EtoKeyMap.IsPlainAscii(string.Empty));
        }

        [Fact]
        public void 坐标换算只做一次_换两次必然偏()
        {
            Assert.Equal(100f, EtoHostGeometry.ToLogicalX(200f, 2d));
            Assert.Equal(200f, EtoHostGeometry.ToDeviceX(100f, 2d));
            Assert.Equal(21, EtoHostGeometry.ToDevicePixels(10.5f, 2d));
            Assert.Equal(192d, EtoHostGeometry.ToDpi(2d));

            // 负对照：换两次会再折半。这正是"DPI 换算只能有一处"的可机检证据。
            float twice = EtoHostGeometry.ToLogicalX(EtoHostGeometry.ToLogicalX(200f, 2d), 2d);
            Assert.Equal(50f, twice);
            Assert.NotEqual(100f, twice);
        }

        [Fact]
        public void 平台未初始化时缩放归一到100百分比()
        {
            Assert.Equal(1.0d, EtoHostGeometry.NormalizeScale(0d));
            Assert.Equal(1.0d, EtoHostGeometry.NormalizeScale(-1d));

            // 正对照：取得到真实缩放时原样保留，不能被"归一"抹掉。
            Assert.Equal(1.5d, EtoHostGeometry.NormalizeScale(1.5d));
        }
    }
}
