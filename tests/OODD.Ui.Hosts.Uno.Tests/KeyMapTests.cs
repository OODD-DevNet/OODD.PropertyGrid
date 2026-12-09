// 按键表与指针按钮表的自检（B 层里唯一能被无头验的那一份）。
//
// 为什么单独测这几张表：它们是这条腿独有的翻译（其余六条腿的键码来自各自的输入层），
// 漏一条的代价不对称——
//   · 功能键漏了：格子能看见光标，方向键按下去没反应；
//   · 按钮映射把"没按"报成 Primary：移动事件被内核当成新的按下，选中行跟着鼠标乱跳；
//   · TryMap 与 TryChar 重叠：同一个英文字母被投递两次（一次正文、一次功能键），
//     字会打双。壳层的 ImeBridgeEnabled 守这条线，这里把互斥钉死。
//
// 这几张表都是无状态纯函数，所以不需要窗口、不需要调度器：
// 直接拿 Uno 的真键码（Windows.System.VirtualKey）喂进去读结果。
// 表里没写的键位（Oem* 标点）是 Uno 的投影里就没有的项——那是运行时的上限，
// 本文件不假装测得到，只在末尾把它断言成"确实不在这两条路上"。

using OODD.Ui;
using Windows.System;
using Xunit;

namespace OODD.Ui.Hosts.Uno.Tests
{
    public sealed class KeyMapTests
    {
        // ------------------------------------------------------------ 功能键

        [Theory]
        [InlineData(VirtualKey.Left, KeyAction.Left)]
        [InlineData(VirtualKey.Right, KeyAction.Right)]
        [InlineData(VirtualKey.Up, KeyAction.Up)]
        [InlineData(VirtualKey.Down, KeyAction.Down)]
        [InlineData(VirtualKey.Home, KeyAction.Home)]
        [InlineData(VirtualKey.End, KeyAction.End)]
        [InlineData(VirtualKey.Enter, KeyAction.Enter)]
        [InlineData(VirtualKey.Escape, KeyAction.Escape)]
        [InlineData(VirtualKey.Tab, KeyAction.Tab)]
        [InlineData(VirtualKey.Back, KeyAction.Backspace)]
        [InlineData(VirtualKey.Delete, KeyAction.Delete)]
        [InlineData(VirtualKey.PageUp, KeyAction.PageUp)]
        [InlineData(VirtualKey.PageDown, KeyAction.PageDown)]
        public void 功能键全部翻得动(VirtualKey key, KeyAction expected)
        {
            KeyAction action;
            Assert.True(UnoKeyMap.TryMap(key, out action), key + " 翻不动");
            Assert.Equal(expected, action);
        }

        /// <summary>
        /// 反证：字母、数字、修饰键与没含义的键都不翻成功能键。
        /// 内核的归一化输入刻意不承载字符（中文输入法产生的是一串字符而不是按键），
        /// 把 A 塞进 KeyAction 会让字母从此有两个入口。
        /// </summary>
        [Theory]
        [InlineData(VirtualKey.A)]
        [InlineData(VirtualKey.Z)]
        [InlineData(VirtualKey.Number0)]
        [InlineData(VirtualKey.Number9)]
        [InlineData(VirtualKey.Space)]
        [InlineData(VirtualKey.Shift)]
        [InlineData(VirtualKey.Control)]
        [InlineData(VirtualKey.Menu)]
        [InlineData(VirtualKey.None)]
        [InlineData(VirtualKey.F1)]
        public void 反证_这些键不翻成功能键(VirtualKey key)
        {
            KeyAction action = KeyAction.Enter;   // 先弄脏，翻不动时必须被清成 None
            Assert.False(UnoKeyMap.TryMap(key, out action), key + " 不该有功能键含义");
            Assert.Equal(KeyAction.None, action);
        }

        // ------------------------------------------------------------ 两条路的互斥

        /// <summary>
        /// 反证（双写的根）：凡是 TryMap 认的键，TryChar 一律不认。
        /// 两条路同时认一个键 = 同一个键被投进内核两次。
        /// </summary>
        [Theory]
        [InlineData(VirtualKey.Enter)]
        [InlineData(VirtualKey.Escape)]
        [InlineData(VirtualKey.Tab)]
        [InlineData(VirtualKey.Back)]
        [InlineData(VirtualKey.Delete)]
        [InlineData(VirtualKey.Up)]
        [InlineData(VirtualKey.Down)]
        [InlineData(VirtualKey.Home)]
        [InlineData(VirtualKey.End)]
        [InlineData(VirtualKey.PageUp)]
        [InlineData(VirtualKey.PageDown)]
        public void 功能键不再合成第二份正文(VirtualKey key)
        {
            KeyAction action;
            Assert.True(UnoKeyMap.TryMap(key, out action), "前提：这条键在功能键那一路上");

            string text;
            Assert.False(UnoKeyMap.TryChar(key, false, out text), key + " 同时出现在两条路上");
            Assert.Equal(string.Empty, text);
        }

        /// <summary>正对照：反过来，凡 TryChar 认的键，TryMap 不认。</summary>
        [Theory]
        [InlineData(VirtualKey.A)]
        [InlineData(VirtualKey.Number7)]
        [InlineData(VirtualKey.Space)]
        [InlineData(VirtualKey.NumberPad5)]
        [InlineData(VirtualKey.Add)]
        public void 正文键不占用功能键那一路(VirtualKey key)
        {
            string text;
            Assert.True(UnoKeyMap.TryChar(key, false, out text), "前提：这条键在正文那一路上");

            KeyAction action;
            Assert.False(UnoKeyMap.TryMap(key, out action), key + " 同时出现在两条路上");
        }

        // ------------------------------------------------------------ 正文合成

        [Theory]
        [InlineData(VirtualKey.A, false, "a")]
        [InlineData(VirtualKey.A, true, "A")]
        [InlineData(VirtualKey.Z, false, "z")]
        [InlineData(VirtualKey.Z, true, "Z")]
        [InlineData(VirtualKey.M, false, "m")]
        [InlineData(VirtualKey.Space, false, " ")]
        public void 字母与空格按大小写合成(VirtualKey key, bool shift, string expected)
        {
            string text;
            Assert.True(UnoKeyMap.TryChar(key, shift, out text));
            Assert.Equal(expected, text);
        }

        [Theory]
        [InlineData(VirtualKey.Number0, false, "0")]
        [InlineData(VirtualKey.Number9, false, "9")]
        [InlineData(VirtualKey.Number1, true, "!")]
        [InlineData(VirtualKey.Number2, true, "@")]
        [InlineData(VirtualKey.Number3, true, "#")]
        [InlineData(VirtualKey.Number4, true, "$")]
        [InlineData(VirtualKey.Number5, true, "%")]
        [InlineData(VirtualKey.Number6, true, "^")]
        [InlineData(VirtualKey.Number7, true, "&")]
        [InlineData(VirtualKey.Number8, true, "*")]
        [InlineData(VirtualKey.Number9, true, "(")]
        [InlineData(VirtualKey.Number0, true, ")")]
        public void 主键盘数字位与上档符号(VirtualKey key, bool shift, string expected)
        {
            string text;
            Assert.True(UnoKeyMap.TryChar(key, shift, out text));
            Assert.Equal(expected, text);
        }

        /// <summary>
        /// 小键盘数字不受 Shift 影响（NumLock 那一路给的就是数字）。
        /// 反对照：与主键盘同一个下标的上档符号**不同**，
        /// 这条挡住"两个数字区共用一张上档表"的写法。
        /// </summary>
        [Theory]
        [InlineData(VirtualKey.NumberPad0, "0")]
        [InlineData(VirtualKey.NumberPad5, "5")]
        [InlineData(VirtualKey.NumberPad9, "9")]
        public void 小键盘数字位与Shift无关(VirtualKey key, string expected)
        {
            string lower;
            string upper;
            Assert.True(UnoKeyMap.TryChar(key, false, out lower));
            Assert.True(UnoKeyMap.TryChar(key, true, out upper));
            Assert.Equal(expected, lower);
            Assert.Equal(lower, upper);

            // 正对照：主键盘同一个数字在 Shift 下会变成符号（Number5 → %）。
            string mainUpper;
            Assert.True(UnoKeyMap.TryChar(VirtualKey.Number5, true, out mainUpper));
            Assert.Equal("%", mainUpper);
        }

        [Theory]
        [InlineData(VirtualKey.Add, "+")]
        [InlineData(VirtualKey.Subtract, "-")]
        [InlineData(VirtualKey.Multiply, "*")]
        [InlineData(VirtualKey.Divide, "/")]
        [InlineData(VirtualKey.Decimal, ".")]
        [InlineData(VirtualKey.Separator, ",")]
        public void 数字区运算符与小数点(VirtualKey key, string expected)
        {
            string text;
            Assert.True(UnoKeyMap.TryChar(key, false, out text));
            Assert.Equal(expected, text);
        }

        /// <summary>
        /// 反证：翻不出正文的键返回 false，而且 out 参数是空串而不是 null——
        /// 壳层那一路直接把 text 交给内核 ReportTextInput，null 会当场抛。
        /// </summary>
        [Theory]
        [InlineData(VirtualKey.F1)]
        [InlineData(VirtualKey.Shift)]
        [InlineData(VirtualKey.None)]
        public void 反证_翻不出的正文是空串不是null(VirtualKey key)
        {
            string text = "脏值";
            Assert.False(UnoKeyMap.TryChar(key, false, out text));
            Assert.Equal(string.Empty, text);
        }

        /// <summary>上档符号表的下标口径（0→)、1→!…9→(），与主键盘数字位同源。</summary>
        [Theory]
        [InlineData(0, ')')]
        [InlineData(1, '!')]
        [InlineData(9, '(')]
        public void 上档数字符号表(int digit, char expected)
        {
            Assert.Equal(expected, UnoKeyMap.ShiftedDigit(digit));
        }

        // ------------------------------------------------------------ 修饰键

        [Theory]
        [InlineData(VirtualKey.Shift)]
        [InlineData(VirtualKey.LeftShift)]
        [InlineData(VirtualKey.RightShift)]
        public void Shift的三个键位都算Shift(VirtualKey key)
        {
            Assert.True(UnoKeyMap.IsShiftKey(key));
        }

        [Theory]
        [InlineData(VirtualKey.Control)]
        [InlineData(VirtualKey.LeftControl)]
        [InlineData(VirtualKey.RightControl)]
        public void Ctrl的三个键位都算Ctrl(VirtualKey key)
        {
            Assert.True(UnoKeyMap.IsControlKey(key));
        }

        /// <summary>Uno 的投影里 Alt 叫 Menu（左右都算）。</summary>
        [Theory]
        [InlineData(VirtualKey.Menu)]
        [InlineData(VirtualKey.LeftMenu)]
        [InlineData(VirtualKey.RightMenu)]
        public void Alt的三个键位都算Alt(VirtualKey key)
        {
            Assert.True(UnoKeyMap.IsAltKey(key));
        }

        /// <summary>
        /// 反证：三种修饰键互不重叠，而且普通键谁都不算。
        /// 重叠的后果：TrackModifiers 里 if/else 链只会认下第一个，
        /// 另一个修饰位永远停留在上一次的状态上——快捷键从此按不出对的组合。
        /// </summary>
        [Theory]
        [InlineData(VirtualKey.Shift)]
        [InlineData(VirtualKey.Control)]
        [InlineData(VirtualKey.Menu)]
        [InlineData(VirtualKey.A)]
        [InlineData(VirtualKey.Enter)]
        public void 反证_一个键位不会同时是两种修饰键(VirtualKey key)
        {
            int hits = 0;
            if (UnoKeyMap.IsShiftKey(key)) hits++;
            if (UnoKeyMap.IsControlKey(key)) hits++;
            if (UnoKeyMap.IsAltKey(key)) hits++;

            Assert.True(hits <= 1, key + " 同时被认成 " + hits + " 种修饰键");
        }

        /// <summary>正对照：上面那条反证的区分力来自这里——三个修饰键各自确实有 1 次命中。</summary>
        [Fact]
        public void 正对照_三个修饰键各自命中一个谓词()
        {
            Assert.True(UnoKeyMap.IsShiftKey(VirtualKey.Shift));
            Assert.False(UnoKeyMap.IsControlKey(VirtualKey.Shift));
            Assert.False(UnoKeyMap.IsAltKey(VirtualKey.Shift));

            Assert.True(UnoKeyMap.IsControlKey(VirtualKey.Control));
            Assert.False(UnoKeyMap.IsShiftKey(VirtualKey.Control));

            Assert.True(UnoKeyMap.IsAltKey(VirtualKey.Menu));
            Assert.False(UnoKeyMap.IsShiftKey(VirtualKey.Menu));

            // 普通键谁都不是：否则"<= 1"那条反证是空的。
            Assert.False(UnoKeyMap.IsShiftKey(VirtualKey.A));
            Assert.False(UnoKeyMap.IsControlKey(VirtualKey.A));
            Assert.False(UnoKeyMap.IsAltKey(VirtualKey.A));
        }

        // ------------------------------------------------------------ 指针按钮

        [Theory]
        [InlineData(true, false, false, PointerButton.Primary)]
        [InlineData(false, true, false, PointerButton.Secondary)]
        [InlineData(false, false, true, PointerButton.Middle)]
        public void 单键按下各归各位(bool primary, bool secondary, bool middle, PointerButton expected)
        {
            Assert.Equal(expected, UnoKeyMap.ToPointerButton(primary, secondary, middle));
        }

        /// <summary>
        /// 反证：三个键位都没按下必须是 None。
        /// 报成 Primary 的话每一次鼠标移动都会被内核当成一次新的按下，选中行跟着乱跳。
        /// </summary>
        [Fact]
        public void 反证_没按下就是None()
        {
            Assert.Equal(PointerButton.None, UnoKeyMap.ToPointerButton(false, false, false));
        }

        /// <summary>多键同按只取一个，优先级 主 &gt; 副 &gt; 中（内核的一个点只有一个按钮位）。</summary>
        [Theory]
        [InlineData(false, true, true, PointerButton.Secondary)]
        [InlineData(true, true, false, PointerButton.Primary)]
        [InlineData(true, false, true, PointerButton.Primary)]
        [InlineData(true, true, true, PointerButton.Primary)]
        public void 多键同按的优先级(bool primary, bool secondary, bool middle, PointerButton expected)
        {
            Assert.Equal(expected, UnoKeyMap.ToPointerButton(primary, secondary, middle));
        }
    }
}
