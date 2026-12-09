// 按键表的自检：Keys → 归一化按键，以及"这个键本控件要不要"。
//
// 为什么单独测这一张表：它是这条腿独有的翻译（其余六条腿的键码来自各自的输入层），
// 而且漏一条的代价不对称——
//   · 功能键漏了：格子能看见光标，方向键按下去没反应；
//   · IsInputKey 漏了：Tab/Enter/Esc 被 WinForms 的对话框导航截走，内核压根收不到。
// 后者最阴：网格看起来"正常工作"，只是永远切不了行。

using System.Windows.Forms;
using OODD.Ui;
using Xunit;

namespace OODD.Ui.Hosts.WinForms.Tests
{
    public sealed class KeyMapTests
    {
        [Theory]
        [InlineData(Keys.Left, KeyAction.Left)]
        [InlineData(Keys.Right, KeyAction.Right)]
        [InlineData(Keys.Up, KeyAction.Up)]
        [InlineData(Keys.Down, KeyAction.Down)]
        [InlineData(Keys.Home, KeyAction.Home)]
        [InlineData(Keys.End, KeyAction.End)]
        [InlineData(Keys.Return, KeyAction.Enter)]
        [InlineData(Keys.Escape, KeyAction.Escape)]
        [InlineData(Keys.Tab, KeyAction.Tab)]
        [InlineData(Keys.Back, KeyAction.Backspace)]
        [InlineData(Keys.Delete, KeyAction.Delete)]
        [InlineData(Keys.PageUp, KeyAction.PageUp)]
        [InlineData(Keys.PageDown, KeyAction.PageDown)]
        public void 功能键全部翻得动(Keys key, KeyAction expected)
        {
            KeyAction action;
            Assert.True(WinFormsKeyMap.TryMap(key, out action));
            Assert.Equal(expected, action);
        }

        /// <summary>
        /// 反证：字母键不在归一化输入里（正文走 WM_CHAR）。
        /// 这一条挡住"顺手把 A-Z 也塞进 KeyAction"的实现——那会让另外六条腿
        /// 各加一套没人用的枚举，而且字母从此有两个入口。
        /// </summary>
        [Theory]
        [InlineData(Keys.A)]
        [InlineData(Keys.C)]
        [InlineData(Keys.Z)]
        [InlineData(Keys.None)]
        [InlineData(Keys.ShiftKey)]
        public void 反证_字母键与修饰键不翻成功能键(Keys key)
        {
            KeyAction action;
            Assert.False(WinFormsKeyMap.TryMap(key, out action));
            Assert.Equal(KeyAction.None, action);
        }

        /// <summary>
        /// 正对照：本控件要吃掉所有有含义的键（否则 Tab/Enter/Esc 走对话框导航，内核收不到）。
        /// </summary>
        [Theory]
        [InlineData(Keys.Tab)]
        [InlineData(Keys.Return)]
        [InlineData(Keys.Escape)]
        [InlineData(Keys.Down)]
        [InlineData(Keys.Left)]
        [InlineData(Keys.Back)]
        [InlineData(Keys.Delete)]
        [InlineData(Keys.PageUp)]
        public void 有含义的键由本控件吃掉(Keys key)
        {
            Assert.True(WinFormsKeyMap.IsInputKey(key));
        }

        /// <summary>反证：没有含义的键（F1 这类）继续交给 WinForms。</summary>
        [Theory]
        [InlineData(Keys.F1)]
        [InlineData(Keys.A)]
        public void 反证_没含义的键不抢(Keys key)
        {
            Assert.False(WinFormsKeyMap.IsInputKey(key));
        }

        [Theory]
        [InlineData(MouseButtons.Left, PointerButton.Primary)]
        [InlineData(MouseButtons.Right, PointerButton.Secondary)]
        [InlineData(MouseButtons.Middle, PointerButton.Middle)]
        [InlineData(MouseButtons.None, PointerButton.None)]
        public void 鼠标键翻成归一化按键(MouseButtons buttons, PointerButton expected)
        {
            Assert.Equal(expected, WinFormsKeyMap.ToPointerButton(buttons));
        }
    }
}
