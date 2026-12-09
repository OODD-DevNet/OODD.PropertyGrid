// WinUI 3 宿主适配 · 剪贴板快照（纯逻辑）。
//
// 为什么需要它：WinUI 的剪贴板**读**是异步的（Clipboard.GetTextAsync /
// DataPackageView.GetTextAsync），而内核契约里的剪贴板读是**同步**的
// （IUiClipboard.GetClipboardText() 返回 string）。
// 阻抗失配的处置是：订阅 Clipboard.ContentChanged，预取一份快照，
// 同步读走这份快照。Phase-0 探针就是这么做的（tools/probes/OODD.Probe.WinUi/MainWindow.cs）。
//
// **这条弥合有一个真实的窗口期，必须写在这里，也必须写在框架壳的预取方法上：**
//   外部程序改了剪贴板之后，要到 Clipboard.ContentChanged 事件触发、预取完成，
//   这中间的**一段时间**里快照还是旧内容。此刻按 Ctrl+V 粘到的是**上一份**内容。
//   这不是实现偷懒，是同步契约 + 异步 API 的固有结果：内核契约里没有异步口子，
//   宿主只能自己发明弥合，七条腿就会发明七种（见 FINDINGS.md 第 1 条）。
//   本腿的处置是：把"快照"这个语义显式写出来，并让快照带一个版本号，
//   宿主可以在预取回来时判断快照是否已经过期。
//
// 本文件按 netstandard2.0 的 API 面编写。

namespace OODD.Ui.Hosts.WinUi
{
    /// <summary>剪贴板快照：同步读的那一侧看到的永远是"上一次预取到的内容"。</summary>
    public sealed class WinUiClipboardCache
    {
        private string _text = string.Empty;
        private int _generation;

        /// <summary>快照里的文本。</summary>
        public string Text
        {
            get { return _text; }
        }

        /// <summary>快照的版本号。每更新一次 +1。</summary>
        public int Generation
        {
            get { return _generation; }
        }

        /// <summary>是否已经预取到过至少一次内容。</summary>
        public bool HasSnapshot { get; private set; }

        /// <summary>
        /// 用预取到的内容更新快照。
        /// </summary>
        /// <param name="text">预取到的文本。</param>
        public void Update(string? text)
        {
            _text = text ?? string.Empty;
            _generation++;
            HasSnapshot = true;
        }

        /// <summary>清空快照（剪贴板里没有文本时）。</summary>
        public void Clear()
        {
            _text = string.Empty;
            _generation++;
            HasSnapshot = true;
        }
    }
}
