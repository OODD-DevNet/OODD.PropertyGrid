// WinForms 的输入法消息解码（纯逻辑侧）。
//
// 为什么把这几条常量与判定放在这一层：
//   组合串的读法（imm32 的 P/Invoke）离不开窗口句柄，只能在框架壳里；
//   但"这条消息是什么意思、该走正文还是走组合"是**判定**，判定错了拼不上屏，
//   而症状是"中文打不出来"——真机上没人会怀疑到消息号写错了一位。
//   把判定收进 netstandard2.0 这一层，无头测试就能把它钉住：
//   每条判定都写成纯函数，测试直接喂消息号与 lParam 标志。
//
// 一条口径（探针阶段量过，WinForms 特有）：
//   **WM_CHAR 一次只给一个 UTF-16 码元**，所以正文一律走 WM_CHAR + TextInputAssembler，
//   输入法上屏的成品串也从这一路进来。
//   组合区（preedit）只从 WM_IME_COMPOSITION 的 GCS_COMPSTR 读，**不当正文用**——
//   两头都用就会写两遍：候选窗里"nihao"、格子里"你好"，最后再叠成"nihao你好"。

using System;

namespace OODD.Ui.Hosts.WinForms
{
    /// <summary>WinForms 侧的输入法消息与标志。纯判定，无状态。</summary>
    public static class WinFormsImeMessage
    {
        /// <summary>组合开始（输入法进入组合态，还没有串）。</summary>
        public const int WmImeStartComposition = 0x010D;

        /// <summary>组合变化。lParam 是 GCS_* 标志。</summary>
        public const int WmImeComposition = 0x00F4;

        /// <summary>组合结束（上屏或取消，成品串随后从 WM_CHAR 进来）。</summary>
        public const int WmImeEndComposition = 0x010E;

        /// <summary>组合中的串（preedit）在 lParam 标志里。</summary>
        public const int GcsCompStr = 0x0008;

        /// <summary>组合串内的插入符位置（一个 WORD，藏在 lParam 高位）。</summary>
        public const int GcsCursorPos = 0x0080;

        /// <summary>已上屏的成品串在 lParam 标志里。</summary>
        public const int GcsResultStr = 0x0800;

        /// <summary>是否"组合变化"这条消息。</summary>
        /// <param name="message">窗口消息号。</param>
        /// <returns>是则 true。</returns>
        public static bool IsComposition(int message)
        {
            return message == WmImeComposition;
        }

        /// <summary>是否"组合结束"这条消息。</summary>
        /// <param name="message">窗口消息号。</param>
        /// <returns>是则 true。</returns>
        public static bool IsEndComposition(int message)
        {
            return message == WmImeEndComposition;
        }

        /// <summary>lParam 里是否带组合串（preedit）。</summary>
        /// <param name="flags">WM_IME_COMPOSITION 的 lParam。</param>
        /// <returns>带则 true。</returns>
        public static bool HasCompositionString(long flags)
        {
            return (flags & GcsCompStr) != 0;
        }

        /// <summary>lParam 里是否带组合串内的插入符位置。</summary>
        /// <param name="flags">WM_IME_COMPOSITION 的 lParam。</param>
        /// <returns>带则 true。</returns>
        public static bool HasCaretOffset(long flags)
        {
            return (flags & GcsCursorPos) != 0;
        }

        /// <summary>lParam 里是否带上屏成品串。</summary>
        /// <param name="flags">WM_IME_COMPOSITION 的 lParam。</param>
        /// <returns>带则 true。</returns>
        public static bool HasResultString(long flags)
        {
            return (flags & GcsResultStr) != 0;
        }

        /// <summary>
        /// 从 WM_IME_COMPOSITION 的 lParam 取组合串内的插入符位置。
        ///
        /// GCS_CURSORPOS 给的是一个 WORD，放在高位里；直接 (int)lParam 会得到一个
        /// 天文数字，插入符就飞到串外去了。这一条只能在这一处解一次。
        /// </summary>
        /// <param name="flags">WM_IME_COMPOSITION 的 lParam。</param>
        /// <returns>组合串内的插入符位置；没有这一项时为 0。</returns>
        public static int CaretOffsetFromFlags(long flags)
        {
            if (!HasCaretOffset(flags)) return 0;
            return (int)((flags >> 16) & 0xFFFF);
        }

        /// <summary>
        /// 一个码元能不能当正文交给内核。
        ///
        /// 控制字符（Tab / Enter / Esc 这些）必须放行给 WinForms 自己做对话框导航：
        /// 把它们当正文塞进格子，Tab 就再也切不了行。
        /// DEL(0x7F) 也不算正文——它与退码同源。
        /// </summary>
        /// <param name="codeUnit">WM_CHAR 的码元。</param>
        /// <returns>可当正文则 true。</returns>
        public static bool IsTextCodeUnit(char codeUnit)
        {
            return codeUnit >= '\u0020' && codeUnit != '\u007F';
        }
    }
}
