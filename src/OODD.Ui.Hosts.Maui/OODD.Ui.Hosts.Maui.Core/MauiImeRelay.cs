// MAUI 输入法代理的两条实测纪律，固化在纯逻辑层里（无框架依赖，可无头自检）。
//
// 纪律一：**只挂平台层**。
//   实测（tools/probes/OODD.Probe.Maui）：MAUI 层的 `Entry.TextChanged` 与平台层的
//   `TextBox.TextChanged` 不能同时挂。平台层的事件进来后，MAUI 的 EntryHandler 会先把它
//   转发成 `Entry.TextChanged`；两层都挂的话，我们在 MAUI 层清空代理文本，
//   平台层再醒来时文本已空——同一个字符的交付次数取决于两个处理器的**订阅先后**，不可靠。
//   探针的做法是只挂平台层，交付次数恒为一次。本层把它固化成"只订阅 PlatformTextChanged"，
//   MAUI 层那一路留在契约里但**不订阅**，好让无头自检能证明这件事。
//
// 纪律二：**点击穿透走平台层**。
//   实测：MAUI 8.0.82 的 `VisualElement` 没有 `IsHitTestVisible`，只有 `InputTransparent`
//   （映射到平台 `FrameworkElement.IsHitTestVisible = !InputTransparent`），
//   而 `InputTransparent=true` 有风险——MAUI 自己的 `RequestFocus` 可能据此拒绝聚焦，
//   代理就抢不到输入焦点了。探针改成平台层直接 `box.IsHitTestVisible = false`，
//   MAUI 那边完全不知情。本层只动平台层那一路，MAUI 层那一路一个字节都不碰。

using System;
using System.Collections.Generic;

namespace OODD.Ui.Hosts.Maui
{
    /// <summary>
    /// 输入法代理的宿主表面。真实实现是 MAUI 的隐藏 Entry（平台视图是 WinUI TextBox）；
    /// 无头自检用假实现。
    /// </summary>
    public interface IMauiImeProxy
    {
        /// <summary>代理当前文本。代理只是输入汇聚点，不驻留内容。</summary>
        string Text { get; set; }

        /// <summary>要求代理获得键盘焦点（输入法才有落点）。</summary>
        void Focus();

        /// <summary>
        /// 平台层（WinUI TextBox）的命中测试开关。点击穿透走这一条。
        /// </summary>
        bool PlatformHitTestVisible { get; set; }

        /// <summary>
        /// MAUI 层（VisualElement.InputTransparent）。契约里**只读**：适配层在编译期就写不了它。
        /// 理由：MAUI 8.0.82 的 VisualElement 没有 IsHitTestVisible，只有 InputTransparent，
        /// 而 InputTransparent=true 有风险——MAUI 自己的 RequestFocus 可能据此拒绝聚焦，
        /// 代理就抢不到输入焦点了。点击穿透只能走平台层。
        /// </summary>
        bool InputTransparent { get; }

        /// <summary>平台层文本变化（WinUI TextBox.TextChanged）。适配层**只订阅这一路**。</summary>
        event Action? PlatformTextChanged;

        /// <summary>
        /// MAUI 层文本变化（Entry.TextChanged）。平台层的事件已经被 MAUI 的 EntryHandler
        /// 转发过一次，订阅它等于把同一个字符数两遍。适配层**不订阅这一路**；
        /// 它留在契约里，是为了让无头自检能证明"确实没订阅"。
        /// </summary>
        event Action? MauiLayerTextChanged;
    }

    /// <summary>
    /// 输入法代理的文本投递闸门：把平台层的一个字符变成内核的一次正文输入，
    /// 并且保证**只交付一次**。
    /// </summary>
    public sealed class MauiImeRelay
    {
        private readonly IMauiImeProxy _proxy;
        private readonly MauiPropertyGridHost _host;
        private readonly List<string> _subscribed = new List<string>();
        private bool _composing;
        private bool _suppress;
        private bool _attached;
        private int _delivered;
        private string _lastDelivered = string.Empty;

        /// <summary>构造投递闸门。</summary>
        /// <param name="proxy">输入法代理的宿主表面。</param>
        /// <param name="host">纯逻辑层宿主。</param>
        public MauiImeRelay(IMauiImeProxy proxy, MauiPropertyGridHost host)
        {
            _proxy = proxy ?? throw new ArgumentNullException(nameof(proxy));
            _host = host ?? throw new ArgumentNullException(nameof(host));
        }

        /// <summary>已投递到内核的正文次数。同一个字符只该被数一次。</summary>
        public int DeliveredCount
        {
            get { return _delivered; }
        }

        /// <summary>最近一次投递出去的正文。</summary>
        public string LastDeliveredText
        {
            get { return _lastDelivered; }
        }

        /// <summary>当前是否处于输入法组合中。</summary>
        public bool IsComposing
        {
            get { return _composing; }
        }

        /// <summary>已订阅的事件层。恒为只含 "platform" 一项——这是纪律一的可核对形态。</summary>
        public IReadOnlyList<string> SubscribedLayers
        {
            get { return _subscribed; }
        }

        /// <summary>
        /// 订阅平台层那一路，并把点击穿透压到平台层。MAUI 层那一路不订阅。
        ///
        /// 两件事放在同一个入口里，是因为它们是同一条纪律的两面：
        /// "输入只从平台层进来，且平台层不吃点击"。少了任何一半，代理都会出问题。
        /// </summary>
        public void Attach()
        {
            if (_attached) return;
            _attached = true;
            _proxy.PlatformTextChanged += OnPlatformTextChanged;
            _subscribed.Add("platform");
            ApplyPlatformPassthrough();
        }

        /// <summary>退订。</summary>
        public void Detach()
        {
            if (!_attached) return;
            _attached = false;
            _proxy.PlatformTextChanged -= OnPlatformTextChanged;
            _subscribed.Remove("platform");
        }

        /// <summary>
        /// 点击穿透：只关平台层的命中测试，MAUI 层的 InputTransparent 一个字节都不碰。
        /// </summary>
        public void ApplyPlatformPassthrough()
        {
            _proxy.PlatformHitTestVisible = false;
        }

        /// <summary>平台层文本变化：把代理里的正文交给内核，然后清空代理。</summary>
        public void OnPlatformTextChanged()
        {
            if (_suppress) return;      // 是我们自己清空代理触发的，忽略
            if (_composing) return;     // 组合中的改动走组合通道，不能重复交付

            string text = _proxy.Text;
            if (string.IsNullOrEmpty(text)) return;

            _host.ImeText(text);
            _delivered++;
            _lastDelivered = text;
            ClearProxy();
        }

        /// <summary>组合开始。</summary>
        /// <param name="composing">组合串。</param>
        public void OnCompositionStarted(string composing)
        {
            _composing = true;
            _host.ImeComposition(composing ?? string.Empty, 0);
        }

        /// <summary>组合串变化。</summary>
        /// <param name="composing">组合串。</param>
        /// <param name="caretOffset">组合串内的插入符位置。</param>
        public void OnCompositionChanged(string composing, int caretOffset)
        {
            _composing = true;
            _host.ImeComposition(composing ?? string.Empty, caretOffset);
        }

        /// <summary>组合结束并上屏。</summary>
        /// <param name="text">上屏文本。</param>
        public void OnCompositionEnded(string text)
        {
            _composing = false;
            _host.ImeCommit(text ?? string.Empty);
            ClearProxy();
        }

        /// <summary>清空代理文本。代理只是输入汇聚点，不驻留内容。</summary>
        private void ClearProxy()
        {
            if (_proxy.Text.Length == 0) return;
            _suppress = true;
            try
            {
                _proxy.Text = string.Empty;
            }
            finally
            {
                _suppress = false;
            }
        }
    }
}
