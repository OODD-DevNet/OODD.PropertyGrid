// Uno 按键翻译（框架壳层，B 层）。
//
// 从 UnoPropertyGridControl 里摘出来单独成文件，理由与 WinForms 腿的
// WinFormsKeyMap 一模一样：这张表是**这条腿独有的翻译**，漏一条的代价不对称，
// 而它本身是无状态的纯函数——放在控件里就只能靠"开个窗口点两下"来验，
// 放在这里就能被无头测试逐行钉住（见 tests/OODD.Ui.Hosts.Uno.Tests/KeyMapTests.cs）。
//
// 与 WinForms 腿的两点差别（都是这个运行时的形状决定的）：
//   1. 键码来自 Windows.System.VirtualKey（Uno 的 WinRT 投影），不是 System.Windows.Forms.Keys；
//   2. 这里**没有** IsInputKey 那一条：那是 WinForms 独有的 PreProcessMessage 开关。
//      Uno 的对应机制是 AddHandler(..., handledEventsToo: true)——
//      代理 TextBox 会把功能键标成已处理，控件仍要收得到，见壳层构造函数。
//
// 内核的归一化输入不承载字母键：字母/数字走 TryChar（桥关断时的合成通路）
// 或原生代理的 TextChanged（桥接通时的正文），功能键才走 TryMap。
// 两条路必须互斥，否则同一个英文字母会被投递两次——壳层的 ImeBridgeEnabled 守这条线。

using OODD.Ui;
using Windows.System;

namespace OODD.Ui.Hosts.Uno
{
    /// <summary>Uno 的 VirtualKey 到归一化输入的翻译。纯函数，无状态。</summary>
    public static class UnoKeyMap
    {
        /// <summary>
        /// 把功能键翻成归一化按键。
        /// </summary>
        /// <param name="key">Uno 给的虚拟键码。</param>
        /// <param name="action">归一化按键；翻不动时是 <see cref="KeyAction.None"/>。</param>
        /// <returns>这条按键在内核里有含义则 true。</returns>
        public static bool TryMap(VirtualKey key, out KeyAction action)
        {
            switch (key)
            {
                case VirtualKey.Left: action = KeyAction.Left; return true;
                case VirtualKey.Right: action = KeyAction.Right; return true;
                case VirtualKey.Up: action = KeyAction.Up; return true;
                case VirtualKey.Down: action = KeyAction.Down; return true;
                case VirtualKey.Home: action = KeyAction.Home; return true;
                case VirtualKey.End: action = KeyAction.End; return true;
                case VirtualKey.Enter: action = KeyAction.Enter; return true;
                case VirtualKey.Escape: action = KeyAction.Escape; return true;
                case VirtualKey.Tab: action = KeyAction.Tab; return true;
                case VirtualKey.Back: action = KeyAction.Backspace; return true;
                case VirtualKey.Delete: action = KeyAction.Delete; return true;
                case VirtualKey.PageUp: action = KeyAction.PageUp; return true;
                case VirtualKey.PageDown: action = KeyAction.PageDown; return true;
                default: action = KeyAction.None; return false;
            }
        }

        /// <summary>
        /// 指针按钮位标志翻成归一化按钮。
        /// </summary>
        /// <param name="primary">主键（左）是否按下。</param>
        /// <param name="secondary">副键（右）是否按下。</param>
        /// <param name="middle">中键是否按下。</param>
        /// <returns>归一化按钮。</returns>
        /// <remarks>
        /// 优先级是 主 &gt; 副 &gt; 中，**且只返回一个**：内核的 PointerPoint 只有一个按钮位。
        /// 多键同按（拖动中又按右键）时取主键，因为网格上所有"按下"语义都挂在主键上。
        /// 三个都不成立时必须是 None——把"没按"报成 Primary 的话，
        /// 移动事件会被内核当成一次新的按下，选中行会跟着鼠标乱跳。
        /// </remarks>
        public static PointerButton ToPointerButton(bool primary, bool secondary, bool middle)
        {
            if (primary) return PointerButton.Primary;
            if (secondary) return PointerButton.Secondary;
            if (middle) return PointerButton.Middle;
            return PointerButton.None;
        }

        /// <summary>
        /// 按键合成字符：只覆盖 Uno 的 VirtualKey 投影里确实存在的键位。
        /// </summary>
        /// <param name="key">Uno 给的虚拟键码。</param>
        /// <param name="shift">Shift 是否按下。</param>
        /// <param name="text">合成出的正文；翻不出时是空串。</param>
        /// <returns>这条键位有正身则 true。</returns>
        /// <remarks>
        /// 该投影（Windows.System.VirtualKey，Uno 5.6.99）没有 Oem* 系列的标点项，
        /// 所以标点不在这条路上合成——这是运行时的上限，不是壳层偷工。
        /// 只在**输入法桥关断**时被调用（负对照那条路）；桥接通时正文来自原生代理，
        /// 这里再合成一份就是双写。
        /// </remarks>
        public static bool TryChar(VirtualKey key, bool shift, out string text)
        {
            text = string.Empty;
            if (key == VirtualKey.Space) { text = " "; return true; }

            if (key >= VirtualKey.A && key <= VirtualKey.Z)
            {
                char c = (char)('A' + (int)(key - VirtualKey.A));
                text = shift ? c.ToString() : char.ToLowerInvariant(c).ToString();
                return true;
            }

            if (key >= VirtualKey.Number0 && key <= VirtualKey.Number9)
            {
                int d = (int)(key - VirtualKey.Number0);
                text = shift ? ShiftedDigit(d).ToString() : d.ToString();
                return true;
            }

            if (key >= VirtualKey.NumberPad0 && key <= VirtualKey.NumberPad9)
            {
                text = ((char)('0' + (int)(key - VirtualKey.NumberPad0))).ToString();
                return true;
            }

            switch (key)
            {
                case VirtualKey.Add: text = "+"; return true;
                case VirtualKey.Multiply: text = "*"; return true;
                case VirtualKey.Subtract: text = "-"; return true;
                case VirtualKey.Divide: text = "/"; return true;
                case VirtualKey.Decimal: text = "."; return true;
                case VirtualKey.Separator: text = ","; return true;
                default: return false;
            }
        }

        /// <summary>这个键位是不是 Shift（左右都算）。</summary>
        /// <param name="key">Uno 给的虚拟键码。</param>
        /// <returns>是 Shift 则 true。</returns>
        public static bool IsShiftKey(VirtualKey key)
        {
            return key == VirtualKey.Shift
                || key == VirtualKey.LeftShift
                || key == VirtualKey.RightShift;
        }

        /// <summary>这个键位是不是 Ctrl（左右都算）。</summary>
        /// <param name="key">Uno 给的虚拟键码。</param>
        /// <returns>是 Ctrl 则 true。</returns>
        public static bool IsControlKey(VirtualKey key)
        {
            return key == VirtualKey.Control
                || key == VirtualKey.LeftControl
                || key == VirtualKey.RightControl;
        }

        /// <summary>这个键位是不是 Alt（Uno 的投影里 Alt 叫 Menu，左右都算）。</summary>
        /// <param name="key">Uno 给的虚拟键码。</param>
        /// <returns>是 Alt 则 true。</returns>
        public static bool IsAltKey(VirtualKey key)
        {
            return key == VirtualKey.Menu
                || key == VirtualKey.LeftMenu
                || key == VirtualKey.RightMenu;
        }

        /// <summary>Shift 状态下的主键盘数字位上档符号（与 US 键盘布局一致）。</summary>
        /// <param name="digit">0~9。</param>
        /// <returns>上档符号。</returns>
        public static char ShiftedDigit(int digit)
        {
            const string shifted = ")!@#$%^&*(";
            return shifted[digit];
        }
    }
}
