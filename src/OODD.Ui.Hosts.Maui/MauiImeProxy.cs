// 输入法代理：一颗隐藏的 MAUI Entry，平台视图是 WinUI TextBox。
//
// 三条实测纪律（tools/probes/OODD.Probe.Maui 实测，见 FINDINGS 第 7/8 条）：
//
//  1. **只挂平台层**。
//     平台 `TextBox.TextChanged` 进来后，MAUI 的 EntryHandler 会先把它转发成 `Entry.TextChanged`。
//     两层都挂的话，我们在 MAUI 层清空代理文本，平台层再醒来时文本已空——
//     同一个字符的交付次数取决于两个处理器的**订阅先后**，不可靠。
//     所以本文件只订阅平台层：TextChanged / TextCompositionStarted / TextCompositionChanged /
//     TextCompositionEnded / PreviewKeyDown / PreviewKeyUp 全部挂在 WinUI TextBox 上，
//     MAUI 层的 `Entry.TextChanged` 一个字都不挂。
//
//  2. **点击穿透走平台层**。
//     MAUI 8.0.82 的 `VisualElement` 没有 `IsHitTestVisible`（实测反编译 ViewHandler.MapInputTransparent），
//     只有 `InputTransparent`，而 `InputTransparent=true` 有风险——MAUI 自己的 RequestFocus
//     可能据此拒绝聚焦，代理就抢不到输入焦点了。所以穿透在平台层做：
//     `box.IsHitTestVisible = false`，MAUI 那边完全不知情，聚焦路径不受影响。
//
//  3. **代理只是输入汇聚点，不驻留内容**。
//     交付完就把代理文本清空（清空动作本身会再触发一次平台 TextChanged，靠 _suppress 挡掉）。
//
// 命名空间分两层（实测）：SKCanvasView / SKGLView 在 SkiaSharp.Views.Maui.Controls；
// SKPaintSurfaceEventArgs / SKTouchEventArgs / SKTouchAction / SKMouseButton 在 SkiaSharp.Views.Maui。

using System;
using Microsoft.Maui.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using OODD.Ui;
using WinKeyRoutedEventArgs = Microsoft.UI.Xaml.Input.KeyRoutedEventArgs;
using WinPoint = Windows.Foundation.Point;
using WinTextBox = Microsoft.UI.Xaml.Controls.TextBox;
using WinTextChangedEventArgs = Microsoft.UI.Xaml.Controls.TextChangedEventArgs;

namespace OODD.Ui.Hosts.Maui
{
    /// <summary>
    /// 隐藏的输入法代理。只做一件事：把平台 TextBox 的输入事件变成内核认得的归一化事件。
    /// </summary>
    internal sealed class MauiImeProxy : IMauiImeProxy
    {
        private readonly Entry _entry;
        private WinTextBox? _box;
        private bool _hooked;

        /// <summary>构造代理。</summary>
        /// <param name="entry">那颗隐藏的 MAUI Entry。</param>
        public MauiImeProxy(Entry entry)
        {
            _entry = entry ?? throw new ArgumentNullException(nameof(entry));
        }

        /// <summary>平台层文本变化。适配层只订阅这一路。</summary>
        public event Action? PlatformTextChanged;

        /// <summary>
        /// MAUI 层文本变化。真实实现**不订阅**它（平台层已经被 EntryHandler 转发过一次）；
        /// 留在契约里是为了让无头自检能证明"确实没订阅"。
        ///
        /// 这里的 add/remove 是空的，而且是**故意**空的：真实实现根本不接受 MAUI 层的订阅，
        /// 于是"只挂平台层"这条纪律由类型本身保证，不靠人来记得别订阅。
        /// </summary>
        public event Action? MauiLayerTextChanged
        {
            add { }
            remove { }
        }

        /// <summary>组合开始。</summary>
        public event Action<string>? CompositionStarted;

        /// <summary>组合串变化。</summary>
        public event Action<string, int>? CompositionChanged;

        /// <summary>组合结束并上屏。</summary>
        public event Action<string>? CompositionEnded;

        /// <summary>功能键按下。</summary>
        public event Action<KeyInfo>? KeyDownRequested;

        /// <summary>
        /// 剪贴板键位按下（Ctrl+C / Ctrl+X / Ctrl+V）。
        /// 内核的归一化输入里没有字母键，所以这三档不走 <see cref="KeyDownRequested"/>，
        /// 由壳层直接交给 A 层的 <c>TryHandleClipboardKey</c> 打到网格 API 上。
        /// </summary>
        public event Action<MauiClipboardKey>? ClipboardKeyRequested;

        /// <summary>功能键抬起。</summary>
        public event Action<KeyInfo>? KeyUpRequested;

        /// <summary>代理拿到键盘焦点。</summary>
        public event Action? GotFocusRequested;

        /// <summary>代理失去键盘焦点。</summary>
        public event Action? LostFocusRequested;

        /// <summary>代理当前文本。</summary>
        public string Text
        {
            get
            {
                WinTextBox? box = _box;
                if (box != null) return box.Text ?? string.Empty;
                return _entry.Text ?? string.Empty;
            }
            set
            {
                WinTextBox? box = _box;
                if (box != null)
                {
                    box.Text = value ?? string.Empty;
                    return;
                }
                _entry.Text = value ?? string.Empty;
            }
        }

        /// <summary>平台层的命中测试开关。点击穿透走这一条。</summary>
        public bool PlatformHitTestVisible
        {
            get
            {
                WinTextBox? box = _box;
                return box == null || box.IsHitTestVisible;
            }
            set
            {
                WinTextBox? box = _box;
                if (box == null) return;
                box.IsHitTestVisible = value;
            }
        }

        /// <summary>
        /// MAUI 层的 InputTransparent。契约里只读：适配层**不许**动它
        ///（置 true 可能让 MAUI 自己的 RequestFocus 拒绝聚焦）。
        /// </summary>
        public bool InputTransparent
        {
            get { return _entry.InputTransparent; }
        }

        /// <summary>要求代理获得键盘焦点。</summary>
        public void Focus()
        {
            try
            {
                _entry.Focus();
            }
            catch
            {
                // 代理还没进可视树，聚焦失败；下一帧再来。
            }
        }

        /// <summary>
        /// 试着把平台 TextBox 摘出来挂上钩子。Entry 的平台视图要等它进了可视树才建好，
        /// 所以每帧试一次，成功就摘钩子。
        /// </summary>
        /// <returns>本次是否刚刚摘到平台视图并挂上钩子。</returns>
        public bool TryHookPlatform()
        {
            if (_hooked) return false;
            if (_entry.Handler?.PlatformView is not WinTextBox box) return false;

            _hooked = true;
            _box = box;

            // 注意：这里**不**直接改 box.IsHitTestVisible。
            // 点击穿透是策略，策略归 MauiImeRelay（纯逻辑层，可无头核对）所有：
            // 宿主摘到平台视图后调 MauiImeRelay.ApplyPlatformPassthrough()，
            // 由它来写 PlatformHitTestVisible。MAUI 侧的 InputTransparent 一个字节都不碰。
            box.PreviewKeyDown += OnPreviewKeyDown;
            box.PreviewKeyUp += OnPreviewKeyUp;
            box.TextChanged += OnTextChanged;
            box.TextCompositionStarted += OnCompositionStarted;
            box.TextCompositionChanged += OnCompositionChanged;
            box.TextCompositionEnded += OnCompositionEnded;
            box.GotFocus += OnGotFocus;
            box.LostFocus += OnLostFocus;

            return true;
        }

        /// <summary>摘钩子。</summary>
        public void UnhookPlatform()
        {
            WinTextBox? box = _box;
            if (box == null) return;
            box.PreviewKeyDown -= OnPreviewKeyDown;
            box.PreviewKeyUp -= OnPreviewKeyUp;
            box.TextChanged -= OnTextChanged;
            box.TextCompositionStarted -= OnCompositionStarted;
            box.TextCompositionChanged -= OnCompositionChanged;
            box.TextCompositionEnded -= OnCompositionEnded;
            box.GotFocus -= OnGotFocus;
            box.LostFocus -= OnLostFocus;
            _box = null;
            _hooked = false;
        }

        // ---------- 平台事件 ----------

        private void OnTextChanged(object sender, WinTextChangedEventArgs e)
        {
            PlatformTextChanged?.Invoke();
        }

        private void OnCompositionStarted(object sender, TextCompositionStartedEventArgs e)
        {
            CompositionStarted?.Invoke(SafeSubstring(Text, e.StartIndex, e.Length));
        }

        private void OnCompositionChanged(object sender, TextCompositionChangedEventArgs e)
        {
            CompositionChanged?.Invoke(SafeSubstring(Text, e.StartIndex, e.Length), e.StartIndex);
        }

        private void OnCompositionEnded(object sender, TextCompositionEndedEventArgs e)
        {
            CompositionEnded?.Invoke(SafeSubstring(Text, e.StartIndex, e.Length));
        }

        private void OnGotFocus(object sender, RoutedEventArgs e)
        {
            GotFocusRequested?.Invoke();
        }

        private void OnLostFocus(object sender, RoutedEventArgs e)
        {
            LostFocusRequested?.Invoke();
        }

        // WinUI 3 的 KeyRoutedEventArgs 不带 Modifiers 属性（那是 KeyboardAccelerator 的），
        // 修饰键状态只能自己跟着按下/抬起记——这是这条腿实测过的口径，别猜。
        private bool _shiftDown;
        private bool _ctrlDown;
        private bool _altDown;

        private void OnPreviewKeyDown(object sender, WinKeyRoutedEventArgs e)
        {
            bool shift = _shiftDown;
            bool ctrl = _ctrlDown;
            bool alt = _altDown;

            if (IsShiftKey(e.Key)) { _shiftDown = true; shift = true; }
            if (IsCtrlKey(e.Key)) { _ctrlDown = true; ctrl = true; }
            if (IsAltKey(e.Key)) { _altDown = true; alt = true; }

            // 纯修饰键本身不投递，交给系统改状态即可。
            if (IsShiftKey(e.Key) || IsCtrlKey(e.Key) || IsAltKey(e.Key)) return;

            // 剪贴板三件套：Alt 组合留给框架菜单，判据与 WPF / WinForms 两条同步腿一致。
            // 这一档在 MapKey 里恒为 KeyAction.None（内核的归一化输入不承载字母键），
            // 不在这里截下来就会被下面那句 return 直接丢掉——表现是"Ctrl+C 没反应"。
            if (ctrl && !alt)
            {
                MauiClipboardKey clipboardKey = MapClipboardKey(e.Key);
                if (clipboardKey != MauiClipboardKey.None)
                {
                    ClipboardKeyRequested?.Invoke(clipboardKey);
                    e.Handled = true;
                    return;
                }
            }

            KeyAction action = MapKey(e.Key);
            if (action == KeyAction.None) return;

            // 功能键一律转成归一化键并吞掉，绝不让它改动代理文本框
            //（否则方向键会把代理里的字挪走）。
            KeyDownRequested?.Invoke(new KeyInfo(action, shift, ctrl, alt));
            e.Handled = true;
        }

        private void OnPreviewKeyUp(object sender, WinKeyRoutedEventArgs e)
        {
            bool shift = _shiftDown;
            bool ctrl = _ctrlDown;
            bool alt = _altDown;

            if (IsShiftKey(e.Key)) { _shiftDown = false; shift = false; }
            if (IsCtrlKey(e.Key)) { _ctrlDown = false; ctrl = false; }
            if (IsAltKey(e.Key)) { _altDown = false; alt = false; }

            KeyAction action = MapKey(e.Key);
            if (action == KeyAction.None) return;
            KeyUpRequested?.Invoke(new KeyInfo(action, shift, ctrl, alt));
        }

        private static bool IsShiftKey(Windows.System.VirtualKey k) { return k == Windows.System.VirtualKey.Shift; }
        private static bool IsCtrlKey(Windows.System.VirtualKey k) { return k == Windows.System.VirtualKey.Control; }
        private static bool IsAltKey(Windows.System.VirtualKey k) { return k == Windows.System.VirtualKey.Menu; }

        /// <summary>
        /// Ctrl 组合下的字母键 → 剪贴板键位。表按平台的 <c>VirtualKey</c> 枚举名写，
        /// 不写数字常量（照抄别的键码表会静默映射错且不报错，见 Eto 腿同一硬纪律）。
        /// 这里只做翻译，**不写剪贴板语义**——该调哪个网格 API 由 A 层定。
        /// </summary>
        /// <param name="key">平台的按键。</param>
        /// <returns>剪贴板键位；非剪贴板键返回 <see cref="MauiClipboardKey.None"/>。</returns>
        private static MauiClipboardKey MapClipboardKey(Windows.System.VirtualKey key)
        {
            switch (key)
            {
                case Windows.System.VirtualKey.C: return MauiClipboardKey.Copy;
                case Windows.System.VirtualKey.X: return MauiClipboardKey.Cut;
                case Windows.System.VirtualKey.V: return MauiClipboardKey.Paste;
                default: return MauiClipboardKey.None;
            }
        }

        private static KeyAction MapKey(Windows.System.VirtualKey key)
        {
            switch (key)
            {
                case Windows.System.VirtualKey.Left: return KeyAction.Left;
                case Windows.System.VirtualKey.Right: return KeyAction.Right;
                case Windows.System.VirtualKey.Up: return KeyAction.Up;
                case Windows.System.VirtualKey.Down: return KeyAction.Down;
                case Windows.System.VirtualKey.Home: return KeyAction.Home;
                case Windows.System.VirtualKey.End: return KeyAction.End;
                case Windows.System.VirtualKey.Enter: return KeyAction.Enter;
                case Windows.System.VirtualKey.Escape: return KeyAction.Escape;
                case Windows.System.VirtualKey.Tab: return KeyAction.Tab;
                case Windows.System.VirtualKey.Back: return KeyAction.Backspace;
                case Windows.System.VirtualKey.Delete: return KeyAction.Delete;
                case Windows.System.VirtualKey.PageUp: return KeyAction.PageUp;
                case Windows.System.VirtualKey.PageDown: return KeyAction.PageDown;
                default: return KeyAction.None;
            }
        }

        internal static string SafeSubstring(string? s, int start, int length)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            if (start < 0) start = 0;
            if (start > s.Length) start = s.Length;
            if (length < 0) length = 0;
            if (start + length > s.Length) length = s.Length - start;
            return s.Substring(start, length);
        }
    }
}
