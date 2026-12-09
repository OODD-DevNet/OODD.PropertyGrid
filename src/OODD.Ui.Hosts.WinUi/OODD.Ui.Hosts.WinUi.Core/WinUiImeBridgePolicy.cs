// WinUI 3 宿主适配 · 输入法代理的投递策略（纯逻辑）。
//
// 这份文件解决的是 Phase-0 探针自己踩出来的坑（tools/probes/OODD.Probe.WinUi/FINDINGS.md 第 6 条）：
//
//   隐藏代理是一颗 TextBox。桥**开着**的时候，直输的 ASCII 由它的 TextChanged 产出；
//   桥**关断**（负对照）的时候，代理必须被置为只读——只读之后它不再接受输入、
//   也就不会再产生 TextChanged，于是直输的 ASCII 只能从键盘事件（PreviewKeyDown）还原。
//
//   如果负对照里忘了把代理置为只读，两个通道会同时投递同一个字符：
//   一次来自键盘还原，一次来自代理的 TextChanged。
//   于是"关掉输入法桥不影响 ASCII 输入"这条断言看到的会是 "aa" 而不是 "a"——
//   负对照就变成了假的（"中文打不出来"可能只是因为把整条通道打死了）。
//
// 所以"代理只读"不是一个可有可无的样式开关，而是**投递互斥**的开关：
// 本类把互斥写成代码，于是"同一个字符只投递一次"是一条可以被无头测试直接断言的不变量，
// 而不是"看运气对不对"。
//
// 本文件按 netstandard2.0 的 API 面编写。

namespace OODD.Ui.Hosts.WinUi
{
    /// <summary>
    /// 输入法代理的投递策略：决定"代理的文本变更"与"键盘还原出来的字符"里，
    /// 哪一条路可以投递正文。两条路**互斥**，所以同一个字符只会被投递一次。
    /// </summary>
    public sealed class WinUiImeBridgePolicy
    {
        private int _deliveredTextCount;
        private string _deliveredText = string.Empty;

        /// <summary>
        /// 输入法桥是否开启。
        /// </summary>
        /// <remarks>
        /// 关掉它就是"输入法桥负对照"：中文必须打不出来，英文仍然能打进来。
        /// 桥关掉时隐藏代理被置为只读（见 <see cref="SyncProxyReadOnly"/>）。
        /// </remarks>
        public bool BridgeEnabled { get; set; } = true;

        /// <summary>隐藏代理当前是否只读。</summary>
        public bool ProxyReadOnly { get; private set; }

        /// <summary>是否处于输入法组合中（拼音未上屏）。</summary>
        public bool IsComposing { get; private set; }

        /// <summary>已投递的正文条数。用来断言"同一个字符只投递一次"。</summary>
        public int DeliveredTextCount
        {
            get { return _deliveredTextCount; }
        }

        /// <summary>最近一次投递的正文。</summary>
        public string DeliveredText
        {
            get { return _deliveredText; }
        }

        /// <summary>
        /// 按桥状态同步代理只读。返回值表示只读状态是否发生了变化
        /// （变了才需要去动那颗隐藏 TextBox）。
        /// </summary>
        /// <returns>只读状态是否发生了变化。</returns>
        public bool SyncProxyReadOnly()
        {
            bool readOnly = !BridgeEnabled;
            if (readOnly == ProxyReadOnly) return false;
            ProxyReadOnly = readOnly;
            return true;
        }

        /// <summary>
        /// 代理的文本变更要不要投递。
        /// </summary>
        /// <param name="text">代理里出现的文本。</param>
        /// <returns>可以投递时返回 true。</returns>
        /// <remarks>
        /// 代理只读时它**不该**产生文本；真出现了就是重复投递，必须拒掉，
        /// 否则桥关断的负对照里同一个字符会被投两遍。
        /// 组合中也不走这条：组合期由组合通道接管。
        /// </remarks>
        public bool TryDeliverProxyText(string? text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            if (ProxyReadOnly) return false;
            if (IsComposing) return false;

            _deliveredTextCount++;
            _deliveredText = text!;
            return true;
        }

        /// <summary>
        /// 键盘还原出来的字符要不要投递。
        /// </summary>
        /// <param name="text">还原出来的字符。</param>
        /// <returns>可以投递时返回 true。</returns>
        /// <remarks>
        /// 只有代理只读（桥关断）时这条路才通。桥开着的时候代理会自己产出字符，
        /// 这里再投一次就是同一个字符投两遍。
        /// </remarks>
        public bool TryDeliverKeyText(string? text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            if (!ProxyReadOnly) return false;
            if (IsComposing) return false;

            _deliveredTextCount++;
            _deliveredText = text!;
            return true;
        }

        /// <summary>置组合状态（与内核的组合状态同步）。</summary>
        /// <param name="composing">是否处于组合中。</param>
        public void SetComposing(bool composing)
        {
            IsComposing = composing;
        }

        /// <summary>把投递计数清零。做新一轮断言前调用。</summary>
        public void ResetCounters()
        {
            _deliveredTextCount = 0;
            _deliveredText = string.Empty;
        }
    }
}
