// 输入法这一路的判定与码元装配。
//
// 两件事各自都可能悄悄错：
//   1. WM_IME_* 的消息号与 GCS_* 标志位——写错一位的症状是"中文打不出来"，
//      没人会怀疑到常量抄错了；
//   2. WM_CHAR 一次只给一个 UTF-16 码元（探针实测），代理对必须自己拼——
//      不拼就是一个 emoji 变成两个乱码方块。
//
// 组合串的**插入符偏移**藏在 lParam 的高位字里，直接 (int)lParam 会得到一个几十万的大数，
// 插入符就飞到串外去了。这一条单独有一个反证：高低位取不同的值，
// 这样"忘了取高位"的实现必然给出错的数（期望值现场算，不写死）。

using Xunit;

namespace OODD.Ui.Hosts.WinForms.Tests
{
    public sealed class ImeMessageTests
    {
        /// <summary>三条消息各认各的，不互相串。</summary>
        [Fact]
        public void 三条输入法消息分得清()
        {
            Assert.True(WinFormsImeMessage.IsComposition(WinFormsImeMessage.WmImeComposition));
            Assert.True(WinFormsImeMessage.IsEndComposition(WinFormsImeMessage.WmImeEndComposition));

            // 正对照（挡住"两个判定用同一个号"的抄写错）：
            Assert.False(WinFormsImeMessage.IsComposition(WinFormsImeMessage.WmImeEndComposition));
            Assert.False(WinFormsImeMessage.IsEndComposition(WinFormsImeMessage.WmImeComposition));
            Assert.False(WinFormsImeMessage.IsComposition(WinFormsImeMessage.WmImeStartComposition));
        }

        /// <summary>标志位各查各的。</summary>
        [Fact]
        public void lParam里的标志分得清()
        {
            long flags = WinFormsImeMessage.GcsCompStr | WinFormsImeMessage.GcsCursorPos;

            Assert.True(WinFormsImeMessage.HasCompositionString(flags));
            Assert.True(WinFormsImeMessage.HasCaretOffset(flags));
            Assert.False(WinFormsImeMessage.HasResultString(flags));

            long resultOnly = WinFormsImeMessage.GcsResultStr;
            Assert.True(WinFormsImeMessage.HasResultString(resultOnly));
            Assert.False(WinFormsImeMessage.HasCompositionString(resultOnly));
        }

        /// <summary>
        /// 插入符偏移取自 lParam 高位字。
        /// 这里刻意让高位与低位取不同的值：忘了右移就会读到低位那个大数。
        /// </summary>
        [Fact]
        public void 插入符偏移取自高位字()
        {
            const int caret = 7;
            long flags = WinFormsImeMessage.GcsCursorPos | ((long)caret << 16);

            Assert.Equal(caret, WinFormsImeMessage.CaretOffsetFromFlags(flags));

            // 反证：没带 GCS_CURSORPOS 时不得凭空给出偏移。
            Assert.Equal(0, WinFormsImeMessage.CaretOffsetFromFlags(WinFormsImeMessage.GcsCompStr));
        }

        /// <summary>
        /// 控制字符不当正文：Tab/Enter/Esc 必须放行给框架与内核的按键那条路。
        /// 这一条挡住"把 WM_CHAR 一律当正文"的实现——那种实现下按 Tab 会往格子里插制表符。
        /// </summary>
        [Theory]
        [InlineData('a', true)]
        [InlineData('0', true)]
        [InlineData('中', true)]
        [InlineData('\u0000', false)]
        [InlineData('\t', false)]
        [InlineData('\r', false)]
        [InlineData('\u001b', false)]
        [InlineData('\u007f', false)]
        public void 只有可打印码元算正文(char codeUnit, bool expected)
        {
            Assert.Equal(expected, WinFormsImeMessage.IsTextCodeUnit(codeUnit));
        }
    }

    /// <summary>代理对装配：WM_CHAR 一次一个码元，emoji 必须自己拼。</summary>
    public sealed class TextInputAssemblerTests
    {
        /// <summary>普通字符原样出。</summary>
        [Fact]
        public void 普通字符直接上屏()
        {
            TextInputAssembler assembler = new TextInputAssembler();
            Assert.Equal("a", assembler.Append('a'));
            Assert.Equal("b", assembler.Append('b'));
            Assert.False(assembler.HasPendingHighSurrogate);
        }

        /// <summary>
        /// 代理对：高代理元先挂起，低代理元到了才合成一个字符出去。
        /// 期望值用 char.ConvertFromUtf32 现场算，不写死那两个字面量——
        /// 写死的话源码编码一变就自欺欺人。
        /// </summary>
        [Fact]
        public void 代理对合成一个字符()
        {
            const int CodePoint = 0x1F600;
            string expected = char.ConvertFromUtf32(CodePoint);
            char high = expected[0];
            char low = expected[1];

            TextInputAssembler assembler = new TextInputAssembler();
            Assert.True(char.IsHighSurrogate(high));
            Assert.True(char.IsLowSurrogate(low));

            Assert.Equal(string.Empty, assembler.Append(high));
            Assert.True(assembler.HasPendingHighSurrogate);

            string merged = assembler.Append(low);
            Assert.Equal(expected, merged);
            Assert.Equal(2, merged.Length);
            Assert.False(assembler.HasPendingHighSurrogate);
        }

        /// <summary>
        /// 反证：两个高代理元连着来（上一个没等到配对），
        /// 第二个不能把第一个吃掉——吃掉就是"少一个字"。
        /// </summary>
        [Fact]
        public void 连续两个高代理元不吞前一个()
        {
            string pair = char.ConvertFromUtf32(0x1F600);
            string second = char.ConvertFromUtf32(0x1F601);
            TextInputAssembler assembler = new TextInputAssembler();

            Assert.Equal(string.Empty, assembler.Append(pair[0]));
            // 第二个高代理元进来：第一个必须被 Flush 交出去，不能烂在缓存里。
            string pending = assembler.Flush();
            Assert.Equal(1, pending.Length);
            Assert.Equal(pair[0], pending[0]);
            Assert.False(assembler.HasPendingHighSurrogate);

            Assert.Equal(string.Empty, assembler.Append(second[0]));
            Assert.Equal(second, assembler.Append(second[1]));
        }

        /// <summary>孤立低代理元（缓存里没有高代理元）原样返回，不吞。</summary>
        [Fact]
        public void 孤立低代理元原样返回()
        {
            string pair = char.ConvertFromUtf32(0x1F600);
            TextInputAssembler assembler = new TextInputAssembler();

            string result = assembler.Append(pair[1]);
            Assert.Equal(1, result.Length);
            Assert.Equal(pair[1], result[0]);
        }

        /// <summary>一次给一串时逐码元装配，代理对同样拼得上。</summary>
        [Fact]
        public void 整串输入也拼代理对()
        {
            string emoji = char.ConvertFromUtf32(0x1F600);
            TextInputAssembler assembler = new TextInputAssembler();

            string result = assembler.Append("ab" + emoji + "c");
            Assert.Equal("ab" + emoji + "c", result);
        }

        /// <summary>空串与 null 输入都是空输出，不抛。</summary>
        [Fact]
        public void 空输入不抛异常()
        {
            TextInputAssembler assembler = new TextInputAssembler();
            Assert.Equal(string.Empty, assembler.Append((string?)null));
            Assert.Equal(string.Empty, assembler.Append(string.Empty));
            Assert.Equal(string.Empty, assembler.Flush());
        }
    }
}
