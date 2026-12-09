// WinUI 宿主腿的输入法桥投递策略测试。
//
// WinUiImeBridgePolicy.cs 解决的是 Phase-0 探针踩出来的坑（FINDINGS 第 6 条）：
//   桥关断时隐藏代理必须只读，否则代理的 TextChanged 与键盘还原会同时投递同一个字符，
//   "关掉输入法桥不影响 ASCII 输入"那条文看到了 "aa" 而不是 "a"——负对照变假的。
//
// 本测试把"投递互斥"写成可证伪的不变量：
//   · 桥开着 → 代理文本可投、键盘还原被拒（同一个字符只投一次）；
//   · 桥关断（代理只读）→ 代理文本被拒、键盘还原可投（负对照下 ASCII 仍进得来）；
//   · 组合中 → 两条路都拒。

using OODD.Ui.Hosts.WinUi;
using Xunit;

namespace OODD.Ui.Hosts.WinUi.Tests
{
    public sealed class ImeBridgeTests
    {
        [Fact]
        public void Defaults_BridgeEnabledProxyWritable()
        {
            var policy = new WinUiImeBridgePolicy();
            Assert.True(policy.BridgeEnabled);
            Assert.False(policy.ProxyReadOnly);
            Assert.False(policy.IsComposing);
            Assert.Equal(0, policy.DeliveredTextCount);
        }

        [Fact]
        public void BridgeOn_ProxyTextDelivered_KeyTextRejected()
        {
            var policy = new WinUiImeBridgePolicy();
            Assert.True(policy.TryDeliverProxyText("a"));
            Assert.Equal(1, policy.DeliveredTextCount);
            Assert.Equal("a", policy.DeliveredText);

            // 桥开着，同一字符若再从键盘还原投一次，就是双写——必须被拒。
            Assert.False(policy.TryDeliverKeyText("a"));
            Assert.Equal(1, policy.DeliveredTextCount);
        }

        [Fact]
        public void BridgeOff_ProxyReadOnlyAndKeyTextDelivered()
        {
            var policy = new WinUiImeBridgePolicy();
            policy.BridgeEnabled = false;
            Assert.True(policy.SyncProxyReadOnly());
            Assert.True(policy.ProxyReadOnly);

            // 负对照：代理只读，它的 TextChanged 不能再投。
            Assert.False(policy.TryDeliverProxyText("a"));
            Assert.Equal(0, policy.DeliveredTextCount);

            // 桥关断时 ASCII 只能从键盘还原进来——这条路必须通，否则负对照也把 ASCII 打死了。
            Assert.True(policy.TryDeliverKeyText("a"));
            Assert.Equal(1, policy.DeliveredTextCount);
            Assert.Equal("a", policy.DeliveredText);
        }

        [Fact]
        public void SyncProxyReadOnly_NoChangeWhenStateSame()
        {
            var policy = new WinUiImeBridgePolicy();
            Assert.False(policy.SyncProxyReadOnly()); // 已是"桥开→可写"，无变化
            policy.BridgeEnabled = false;
            Assert.True(policy.SyncProxyReadOnly());  // 变为只读，有变化
            Assert.False(policy.SyncProxyReadOnly()); // 已经只读，无变化
        }

        [Fact]
        public void Composing_BlocksBothDeliveryPaths()
        {
            var policy = new WinUiImeBridgePolicy();
            policy.SetComposing(true);
            Assert.True(policy.IsComposing);

            Assert.False(policy.TryDeliverProxyText("x"));
            Assert.False(policy.TryDeliverKeyText("x"));
            Assert.Equal(0, policy.DeliveredTextCount);
        }

        [Fact]
        public void ResetCounters_ClearsDeliveredState()
        {
            var policy = new WinUiImeBridgePolicy();
            policy.TryDeliverProxyText("a");
            Assert.Equal(1, policy.DeliveredTextCount);
            policy.ResetCounters();
            Assert.Equal(0, policy.DeliveredTextCount);
            Assert.Equal(string.Empty, policy.DeliveredText);
        }
    }
}
