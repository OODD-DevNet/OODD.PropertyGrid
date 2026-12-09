// WinUI 宿主腿的键位映射测试。
//
// WinUiKeyMap.cs 的注释写明："标点走的是原始码值那条分支"这件事可以被无头测试直接断言
// （见 tests/OODD.Ui.Hosts.WinUi.Tests/WinUiSpecificTests.cs）。本测试就是那条断言。
//
// 这些函数都是纯函数（int → KeyAction / string），期望值从源码的 switch 逐字对账，
// 不靠记忆、不靠渲染。

using OODD.Ui;
using OODD.Ui.Hosts.WinUi;
using Xunit;

namespace OODD.Ui.Hosts.WinUi.Tests
{
    public sealed class WinUiSpecificTests
    {
        // ---- 归一化按键：Win32 原始虚拟键码 → KeyAction ----

        [Theory]
        [InlineData(WinUiKeyMap.VkLeft, KeyAction.Left)]
        [InlineData(WinUiKeyMap.VkRight, KeyAction.Right)]
        [InlineData(WinUiKeyMap.VkUp, KeyAction.Up)]
        [InlineData(WinUiKeyMap.VkDown, KeyAction.Down)]
        [InlineData(WinUiKeyMap.VkHome, KeyAction.Home)]
        [InlineData(WinUiKeyMap.VkEnd, KeyAction.End)]
        [InlineData(WinUiKeyMap.VkReturn, KeyAction.Enter)]
        [InlineData(WinUiKeyMap.VkEscape, KeyAction.Escape)]
        [InlineData(WinUiKeyMap.VkTab, KeyAction.Tab)]
        [InlineData(WinUiKeyMap.VkBack, KeyAction.Backspace)]
        [InlineData(WinUiKeyMap.VkDelete, KeyAction.Delete)]
        [InlineData(WinUiKeyMap.VkPrior, KeyAction.PageUp)]
        [InlineData(WinUiKeyMap.VkNext, KeyAction.PageDown)]
        public void MapKey_ReturnsExpectedAction(int rawKey, KeyAction expected)
        {
            Assert.Equal(expected, WinUiKeyMap.MapKey(rawKey));
        }

        [Theory]
        [InlineData(WinUiKeyMap.VkA)]
        [InlineData(WinUiKeyMap.Vk0)]
        [InlineData(WinUiKeyMap.VkSpace)]
        [InlineData(WinUiKeyMap.VkOem1)]
        public void MapKey_NonFunctionKey_ReturnsNone(int rawKey)
        {
            Assert.Equal(KeyAction.None, WinUiKeyMap.MapKey(rawKey));
        }

        // ---- 修饰键 ----

        [Theory]
        [InlineData(WinUiKeyMap.VkShift)]
        [InlineData(WinUiKeyMap.VkControl)]
        [InlineData(WinUiKeyMap.VkMenu)]
        public void IsModifier_TrueForShiftCtrlAlt(int rawKey)
        {
            Assert.True(WinUiKeyMap.IsModifier(rawKey));
        }

        [Fact]
        public void IsModifier_FalseForLetter()
        {
            Assert.False(WinUiKeyMap.IsModifier(WinUiKeyMap.VkA));
        }

        // ---- OEM 标点：原始码值分支（WinRT 的 VirtualKey 枚举里没有 Oem* 成员）----

        [Theory]
        [InlineData(WinUiKeyMap.VkOem1)]
        [InlineData(WinUiKeyMap.VkOemPlus)]
        [InlineData(WinUiKeyMap.VkOemComma)]
        [InlineData(WinUiKeyMap.VkOemMinus)]
        [InlineData(WinUiKeyMap.VkOemPeriod)]
        [InlineData(WinUiKeyMap.VkOem2)]
        [InlineData(WinUiKeyMap.VkOem3)]
        [InlineData(WinUiKeyMap.VkOem4)]
        [InlineData(WinUiKeyMap.VkOem5)]
        [InlineData(WinUiKeyMap.VkOem6)]
        [InlineData(WinUiKeyMap.VkOem7)]
        public void IsOemPunctuation_TrueForOemKeys(int rawKey)
        {
            Assert.True(WinUiKeyMap.IsOemPunctuation(rawKey));
        }

        [Fact]
        public void IsOemPunctuation_FalseForLetter()
        {
            Assert.False(WinUiKeyMap.IsOemPunctuation(WinUiKeyMap.VkA));
        }

        // ---- 键盘还原出来的字符（美国布局） ----

        [Theory]
        [InlineData(WinUiKeyMap.VkA, false, "a")]
        [InlineData(WinUiKeyMap.VkA, true, "A")]
        [InlineData(WinUiKeyMap.VkZ, false, "z")]
        [InlineData(WinUiKeyMap.Vk0, false, "0")]
        [InlineData(0x31, true, "!")]
        [InlineData(WinUiKeyMap.Vk9, true, "(")]
        [InlineData(WinUiKeyMap.VkSpace, false, " ")]
        public void PrintableFromKey_LettersDigitsAndSpace(int rawKey, bool shift, string expected)
        {
            Assert.Equal(expected, WinUiKeyMap.PrintableFromKey(rawKey, shift));
        }

        // WinUiKeyMap.cs 的注释特别指出的那条：标点走原始码值分支（不是枚举成员）。
        [Theory]
        [InlineData(WinUiKeyMap.VkOem1, false, ";")]
        [InlineData(WinUiKeyMap.VkOem1, true, ":")]
        [InlineData(WinUiKeyMap.VkOemPeriod, false, ".")]
        [InlineData(WinUiKeyMap.VkOemPeriod, true, ">")]
        [InlineData(WinUiKeyMap.VkOemComma, false, ",")]
        [InlineData(WinUiKeyMap.VkOemMinus, true, "_")]
        [InlineData(WinUiKeyMap.VkOem2, false, "/")]
        [InlineData(WinUiKeyMap.VkOem2, true, "?")]
        [InlineData(WinUiKeyMap.VkOem5, false, "\\")]
        [InlineData(WinUiKeyMap.VkOem5, true, "|")]
        public void PrintableFromKey_OemPunctuationUsesRawCodeValue(int rawKey, bool shift, string expected)
        {
            Assert.Equal(expected, WinUiKeyMap.PrintableFromKey(rawKey, shift));
        }
    }
}
