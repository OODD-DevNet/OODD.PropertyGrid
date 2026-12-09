// WinForms 按键翻译（框架壳层）。
//
// 只做两件事：
//   1. 把 Keys 翻成内核的归一化按键（KeyAction）；
//   2. 声明哪些键由本控件自己吃掉，不走 WinForms 的对话框导航。
//
// 第 2 件不是可选的。WinForms 在把 WM_KEYDOWN 变成 KeyDown 事件**之前**先跑
// PreProcessMessage：Tab 用来跳控件、Enter 用来点默认按钮、Esc 用来点取消按钮。
// 自绘控件不接这一步的话，症状是"按 Tab 焦点跑到窗体外面去了""按 Enter 对话框被提交了"，
// 而内核明明实现了 Tab/Enter/Esc——它压根没收到按键。
// IsInputKey 是官方给的那个"这个键我要"的开关，七个宿主里只有 WinForms 需要它。
//
// 内核的归一化输入不承载字母键：Ctrl+C/V/A/Z/Y 这类组合由壳层自己认（见控件里那一段），
// 所以这张表只列功能键——把字母也塞进 KeyAction 会让另外六条腿跟着加一套没用的枚举。

using System.Windows.Forms;
using OODD.Ui;

namespace OODD.Ui.Hosts.WinForms
{
    /// <summary>WinForms 按键到归一化输入的翻译。纯函数，无状态。</summary>
    public static class WinFormsKeyMap
    {
        /// <summary>
        /// 把 <see cref="Keys.KeyCode"/> 那一段翻成归一化按键。
        /// </summary>
        /// <param name="key">WinForms 按键码（已去掉修饰键位）。</param>
        /// <param name="action">归一化按键；翻不动时是 <see cref="KeyAction.None"/>。</param>
        /// <returns>这条按键在内核里有含义则 true。</returns>
        public static bool TryMap(Keys key, out KeyAction action)
        {
            switch (key)
            {
                case Keys.Left: action = KeyAction.Left; return true;
                case Keys.Right: action = KeyAction.Right; return true;
                case Keys.Up: action = KeyAction.Up; return true;
                case Keys.Down: action = KeyAction.Down; return true;
                case Keys.Home: action = KeyAction.Home; return true;
                case Keys.End: action = KeyAction.End; return true;
                case Keys.Return: action = KeyAction.Enter; return true;
                case Keys.Escape: action = KeyAction.Escape; return true;
                case Keys.Tab: action = KeyAction.Tab; return true;
                case Keys.Back: action = KeyAction.Backspace; return true;
                case Keys.Delete: action = KeyAction.Delete; return true;
                case Keys.PageUp: action = KeyAction.PageUp; return true;
                case Keys.PageDown: action = KeyAction.PageDown; return true;
                default: action = KeyAction.None; return false;
            }
        }

        /// <summary>
        /// 这个键是否由本控件自己吃掉（不让 WinForms 拿去跳焦点/点默认按钮）。
        /// </summary>
        /// <param name="key">WinForms 按键码（已去掉修饰键位）。</param>
        /// <returns>要自己吃则 true。</returns>
        public static bool IsInputKey(Keys key)
        {
            KeyAction action;
            return TryMap(key, out action);
        }

        /// <summary>鼠标按键翻成归一化按键；未被识别的键返回 None。</summary>
        /// <param name="buttons">WinForms 的 MouseButtons（单个键）。</param>
        /// <returns>归一化按键。</returns>
        public static PointerButton ToPointerButton(MouseButtons buttons)
        {
            switch (buttons)
            {
                case MouseButtons.Left: return PointerButton.Primary;
                case MouseButtons.Right: return PointerButton.Secondary;
                case MouseButtons.Middle: return PointerButton.Middle;
                default: return PointerButton.None;
            }
        }
    }
}
