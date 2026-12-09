// Eto 宿主适配 · 按键与指针映射（**框架壳层**）。
//
// 这一层出现 Eto 类型是允许的：它只做"Eto 枚举 → 内核归一化枚举"的翻译，
// 不含任何判断逻辑——判断全在内核（OODD.Ui.Input）里。
//
// 一条硬纪律：**映射表必须按 Eto 自己的枚举名写**。
// Eto 的 Keys 是手写枚举（ilspycmd -t Eto.Forms.Keys 反编译实证）：
//
//     Enter = 0x47    Escape = 0x48    Tab = 0x41    Backspace = 0x3C
//     Home  = 0x35    End    = 0x39    Delete = 0x38
//     Up    = 0x3D    Down   = 0x3E    Left   = 0x3F    Right = 0x40
//
// 它与 System.Windows.Forms.Keys、与 Win32 虚拟键码（VK_RETURN=0x0D、VK_ESCAPE=0x1B、
// VK_TAB=0x09、VK_BACK=0x08）**完全不同**。照抄 Win32 常量会静默映射错：
// 0x0D 在 Eto 里是"MediaTrackNext"这种无关键，于是方向键变成别的键，
// 而且不报错——这类错最难查，所以表只能按枚举名写。

using Eto.Forms;
using OODD.Ui;

namespace OODD.Ui.Hosts.Eto
{
    /// <summary>
    /// Eto 的按键/指针枚举 → 内核的归一化枚举。
    /// </summary>
    public static class EtoKeyMap
    {
        /// <summary>
        /// Eto 功能键 → 内核 <see cref="KeyAction"/>。
        /// </summary>
        /// <param name="key">Eto 的按键。</param>
        /// <returns>
        /// 归一化动作。<see cref="KeyAction.None"/> 表示"这不是功能键"——
        /// 可打印字符走 <c>TextInput</c> 通道（内核的归一化输入刻意不承载字符）。
        /// </returns>
        public static KeyAction ToKeyAction(Keys key)
        {
            switch (key)
            {
                case Keys.Left: return KeyAction.Left;
                case Keys.Right: return KeyAction.Right;
                case Keys.Up: return KeyAction.Up;
                case Keys.Down: return KeyAction.Down;
                case Keys.Home: return KeyAction.Home;
                case Keys.End: return KeyAction.End;
                case Keys.Enter: return KeyAction.Enter;
                case Keys.Escape: return KeyAction.Escape;
                case Keys.Tab: return KeyAction.Tab;
                case Keys.Backspace: return KeyAction.Backspace;
                case Keys.Delete: return KeyAction.Delete;
                case Keys.PageUp: return KeyAction.PageUp;
                case Keys.PageDown: return KeyAction.PageDown;
                default: return KeyAction.None;
            }
        }

        /// <summary>
        /// Eto 的鼠标键 → 内核 <see cref="PointerButton"/>。
        /// </summary>
        /// <param name="buttons">Eto 的鼠标键。</param>
        /// <returns>归一化按键。</returns>
        public static PointerButton ToPointerButton(MouseButtons buttons)
        {
            switch (buttons)
            {
                case MouseButtons.Primary: return PointerButton.Primary;
                case MouseButtons.Alternate: return PointerButton.Secondary;
                case MouseButtons.Middle: return PointerButton.Middle;
                default: return PointerButton.None;
            }
        }

        /// <summary>
        /// Eto 的字母键（按住 Ctrl 时）→ 剪贴板键位。
        /// </summary>
        /// <param name="key">Eto 的按键，允许带着修饰位。</param>
        /// <returns>剪贴板键位；<see cref="EtoClipboardKey.None"/> 表示这不是剪贴板键。</returns>
        /// <remarks>
        /// <para>
        /// 这里只做枚举翻译，**不写任何剪贴板语义**："这一档该调哪个网格 API"在 A 层的
        /// <see cref="EtoPropertyGridHost.TryHandleClipboardKey"/>，与其余六腿同一条路径。
        /// </para>
        /// <para>
        /// 先抹修饰位再比：<c>Eto.Forms.Keys</c> 是 [Flags]，键身在 0x001~0x0FF，
        /// 修饰位在 0x1000 以上（Shift=0x1000、Alt=0x2000、Control=0x4000、
        /// ModifierMask=0xF000、KeyMask=0xFFF，ilspycmd 从 Eto 2.10.0 的 netstandard2.0 资产里实证）。
        /// 后端把修饰位直接或进 <c>e.Key</c> 时，不抹位就是
        /// <c>(Keys.C | Keys.Control) != Keys.C</c>（3|0x4000 ≠ 3），快捷键**静默失效**。
        /// 表本身照样按枚举名写（文件头那条硬纪律），抹位只是"取键身"。
        /// </para>
        /// </remarks>
        public static EtoClipboardKey ToClipboardKey(Keys key)
        {
            switch (key & Keys.KeyMask)
            {
                case Keys.C: return EtoClipboardKey.Copy;
                case Keys.X: return EtoClipboardKey.Cut;
                case Keys.V: return EtoClipboardKey.Paste;
                default: return EtoClipboardKey.None;
            }
        }

        /// <summary>
        /// 这段文字是不是"没有输入法参与"的纯 ASCII。
        /// </summary>
        /// <param name="text">正文。</param>
        /// <returns>是否全是非 ASCII 码位之外的可打印字符。</returns>
        /// <remarks>
        /// Eto 的 WinForms 后端把 <c>TextInput</c> 从 swf 的 <c>KeyPress</c>（也就是 WM_CHAR）里发出来，
        /// 于是**英文直输和 IME 提交后的汉字挤在同一条通道上**，宿主没法从事件本身区分两者。
        /// 只能靠码位分：0x80 以上一律算输入法产物（含全角标点），宁可算严不误放。
        /// 这条判定只用于"报告给上层看"，不参与是否放行的决策——
        /// 放行与否由内核的编辑器决定，宿主不复制一套提交逻辑。
        /// </remarks>
        public static bool IsPlainAscii(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] >= (char)0x80) return false;
            }
            return true;
        }
    }
}
