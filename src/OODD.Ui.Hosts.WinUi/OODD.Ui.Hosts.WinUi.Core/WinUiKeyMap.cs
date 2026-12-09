// WinUI 3 宿主适配 · 键位映射（纯函数，按 Win32 原始虚拟键码）。
//
// 为什么按**原始码值**而不是按 Windows.System.VirtualKey 枚举成员来写：
// WinRT 的 `Windows.System.VirtualKey` 枚举里**没有** OEM 成员
// （Oem1..Oem7 / OemPeriod / OemComma / OemMinus / OemPlus 全部 CS0117，
//  这是 Phase-0 探针 tools/probes/OODD.Probe.WinUi 实测出来的结论，
//  也在 FINDINGS.md 第 2 条里记着）。
// 于是标点只能按 Win32 的 VK_OEM_* 原始码值比：
//   0xBA ';'  0xBB '='  0xBC ','  0xBD '-'  0xBE '.'  0xBF '/'  0xC0 '`'
//   0xDB '['  0xDC '\'  0xDD ']'  0xDE '\''
//
// WinUI 的 KeyRoutedEventArgs.Key 返回的就是 Win32 虚拟键码（VirtualKey 枚举的数值
// 与 Win32 VK_* 一致：Space=32、A=65、Escape=27 都是实测值），所以把它转成 int
// 之后按原始码值比是稳的；而把标点按"枚举成员"比是根本编译不过的。
//
// 这一层放在纯逻辑工程里还有一个好处：它不依赖 WinUI 运行时，
// "标点走的是原始码值那条分支"这件事可以被无头测试直接断言
// （见 tests/OODD.Ui.Hosts.WinUi.Tests/WinUiSpecificTests.cs）。
//
// 本文件按 netstandard2.0 的 API 面编写。

using OODD.Ui;

namespace OODD.Ui.Hosts.WinUi
{
    /// <summary>WinUI 宿主适配的键位映射。输入是 Win32 原始虚拟键码，输出是内核的归一化按键。</summary>
    public static class WinUiKeyMap
    {
        // ---- Win32 虚拟键码常量（与 Windows SDK 的 VK_* 一致）----

        /// <summary>VK_BACK。</summary>
        public const int VkBack = 0x08;

        /// <summary>VK_TAB。</summary>
        public const int VkTab = 0x09;

        /// <summary>VK_RETURN。</summary>
        public const int VkReturn = 0x0D;

        /// <summary>VK_SHIFT。</summary>
        public const int VkShift = 0x10;

        /// <summary>VK_CONTROL。</summary>
        public const int VkControl = 0x11;

        /// <summary>VK_MENU（Alt）。</summary>
        public const int VkMenu = 0x12;

        /// <summary>VK_PRIOR（Page Up）。</summary>
        public const int VkPrior = 0x21;

        /// <summary>VK_NEXT（Page Down）。</summary>
        public const int VkNext = 0x22;

        /// <summary>VK_ESCAPE。</summary>
        public const int VkEscape = 0x1B;

        /// <summary>VK_END。</summary>
        public const int VkEnd = 0x23;

        /// <summary>VK_HOME。</summary>
        public const int VkHome = 0x24;

        /// <summary>VK_LEFT。</summary>
        public const int VkLeft = 0x25;

        /// <summary>VK_UP。</summary>
        public const int VkUp = 0x26;

        /// <summary>VK_RIGHT。</summary>
        public const int VkRight = 0x27;

        /// <summary>VK_DOWN。</summary>
        public const int VkDown = 0x28;

        /// <summary>VK_DELETE。</summary>
        public const int VkDelete = 0x2E;

        /// <summary>VK_SPACE。</summary>
        public const int VkSpace = 0x20;

        /// <summary>'A' 的虚拟键码。</summary>
        public const int VkA = 0x41;

        /// <summary>'Z' 的虚拟键码。</summary>
        public const int VkZ = 0x5A;

        /// <summary>'0' 的虚拟键码。</summary>
        public const int Vk0 = 0x30;

        /// <summary>'9' 的虚拟键码。</summary>
        public const int Vk9 = 0x39;

        /// <summary>VK_OEM_1（美国布局是 ';'）。</summary>
        public const int VkOem1 = 0xBA;

        /// <summary>VK_OEM_PLUS（美国布局是 '='）。</summary>
        public const int VkOemPlus = 0xBB;

        /// <summary>VK_OEM_COMMA（美国布局是 ','）。</summary>
        public const int VkOemComma = 0xBC;

        /// <summary>VK_OEM_MINUS（美国布局是 '-'）。</summary>
        public const int VkOemMinus = 0xBD;

        /// <summary>VK_OEM_PERIOD（美国布局是 '.'）。</summary>
        public const int VkOemPeriod = 0xBE;

        /// <summary>VK_OEM_2（美国布局是 '/'）。</summary>
        public const int VkOem2 = 0xBF;

        /// <summary>VK_OEM_3（美国布局是 '`'）。</summary>
        public const int VkOem3 = 0xC0;

        /// <summary>VK_OEM_4（美国布局是 '['）。</summary>
        public const int VkOem4 = 0xDB;

        /// <summary>VK_OEM_5（美国布局是 '\'）。</summary>
        public const int VkOem5 = 0xDC;

        /// <summary>VK_OEM_6（美国布局是 ']'）。</summary>
        public const int VkOem6 = 0xDD;

        /// <summary>VK_OEM_7（美国布局是 '\''）。</summary>
        public const int VkOem7 = 0xDE;

        /// <summary>
        /// 归一化按键：Win32 原始虚拟键码 → 内核的 <see cref="KeyAction"/>。
        /// </summary>
        /// <param name="rawKey">Win32 原始虚拟键码。</param>
        /// <returns>归一化按键；不是功能键时是 <c>KeyAction.None</c>。</returns>
        public static KeyAction MapKey(int rawKey)
        {
            switch (rawKey)
            {
                case VkLeft: return KeyAction.Left;
                case VkRight: return KeyAction.Right;
                case VkUp: return KeyAction.Up;
                case VkDown: return KeyAction.Down;
                case VkHome: return KeyAction.Home;
                case VkEnd: return KeyAction.End;
                case VkReturn: return KeyAction.Enter;
                case VkEscape: return KeyAction.Escape;
                case VkTab: return KeyAction.Tab;
                case VkBack: return KeyAction.Backspace;
                case VkDelete: return KeyAction.Delete;
                case VkPrior: return KeyAction.PageUp;
                case VkNext: return KeyAction.PageDown;
                default: return KeyAction.None;
            }
        }

        /// <summary>
        /// 这颗键是不是修饰键（Shift / Ctrl / Alt / Win）。修饰键本身不投递，
        /// 只用来记状态。
        /// </summary>
        /// <param name="rawKey">Win32 原始虚拟键码。</param>
        /// <returns>是否是修饰键。</returns>
        public static bool IsModifier(int rawKey)
        {
            return rawKey == VkShift || rawKey == VkControl || rawKey == VkMenu;
        }

        /// <summary>
        /// 这颗键是不是 OEM 标点键（VK_OEM_* 原始码值那一族）。
        /// </summary>
        /// <param name="rawKey">Win32 原始虚拟键码。</param>
        /// <returns>是否是 OEM 标点键。</returns>
        /// <remarks>
        /// WinRT 的 VirtualKey 枚举里没有对应成员，所以"标点走的是原始码值这条分支"
        /// 只能这样断言：先判它落在 OEM 码值集合里，再判它还原出来的字符。
        /// </remarks>
        public static bool IsOemPunctuation(int rawKey)
        {
            switch (rawKey)
            {
                case VkOem1:
                case VkOemPlus:
                case VkOemComma:
                case VkOemMinus:
                case VkOemPeriod:
                case VkOem2:
                case VkOem3:
                case VkOem4:
                case VkOem5:
                case VkOem6:
                case VkOem7:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// 把一颗键还原成它能打出来的字符（键盘布局按美国布局处理）。
        /// </summary>
        /// <param name="rawKey">Win32 原始虚拟键码。</param>
        /// <param name="shift">Shift 是否按下。</param>
        /// <returns>能打出来的字符；这颗键打不出字符时是 null。</returns>
        /// <remarks>
        /// <para>
        /// 用途只有一个：**输入法桥关断的负对照**。桥关断时隐藏代理被置为只读，
        /// 它不再产生 TextChanged，于是直输的 ASCII 只能从键盘事件还原。
        /// </para>
        /// <para>
        /// 桥开着的时候这条路**必须不投递**——否则同一个字符会被投递两遍
        /// （代理的 TextChanged 一次、键盘还原一次），"关掉桥不影响 ASCII 输入"
        /// 这条断言看到的就会是 "aa" 而不是 "a"。
        /// 这条坑是 Phase-0 探针自己踩出来的（FINDINGS.md 第 6 条）。
        /// </para>
        /// <para>
        /// 标点那一族按 **VK_OEM_* 原始码值**比（WinRT 枚举里没有这些成员）。
        /// 布局假设：美国键盘（Shift+1 = '!' 那一族）。非美国布局下标点会还原错，
        /// 这是已知限制（探针同样如此）。
        /// </para>
        /// </remarks>
        public static string? PrintableFromKey(int rawKey, bool shift)
        {
            if (rawKey >= VkA && rawKey <= VkZ)
            {
                char letter = (char)('A' + (rawKey - VkA));
                return shift ? letter.ToString() : char.ToLowerInvariant(letter).ToString();
            }

            if (rawKey >= Vk0 && rawKey <= Vk9)
            {
                if (!shift) return ((char)('0' + (rawKey - Vk0))).ToString();
                switch (rawKey)
                {
                    case 0x31: return "!";
                    case 0x32: return "@";
                    case 0x33: return "#";
                    case 0x34: return "$";
                    case 0x35: return "%";
                    case 0x36: return "^";
                    case 0x37: return "&";
                    case 0x38: return "*";
                    case 0x39: return "(";
                    case 0x30: return ")";
                    default: return null;
                }
            }

            if (rawKey == VkSpace) return " ";

            // OEM 标点：原始码值分支。
            if (!shift)
            {
                switch (rawKey)
                {
                    case VkOem1: return ";";
                    case VkOemPlus: return "=";
                    case VkOemComma: return ",";
                    case VkOemMinus: return "-";
                    case VkOemPeriod: return ".";
                    case VkOem2: return "/";
                    case VkOem3: return "`";
                    case VkOem4: return "[";
                    case VkOem5: return "\\";
                    case VkOem6: return "]";
                    case VkOem7: return "'";
                    default: return null;
                }
            }

            // Shift 那一族（美国布局）。
            switch (rawKey)
            {
                case VkOem1: return ":";
                case VkOemPlus: return "+";
                case VkOemComma: return "<";
                case VkOemMinus: return "_";
                case VkOemPeriod: return ">";
                case VkOem2: return "?";
                case VkOem3: return "~";
                case VkOem4: return "{";
                case VkOem5: return "|";
                case VkOem6: return "}";
                case VkOem7: return "\"";
                default: return null;
            }
        }
    }
}
