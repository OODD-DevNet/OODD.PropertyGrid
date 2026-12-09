// IMM32 输入法桥（框架壳层）。
//
// 这一腿走的是 TextInputBridgeMode.PlatformNative：WinForms 不需要隐藏的原生编辑控件代理，
// 它自己就有 IME 上下文。三件事：
//   1. 读组合串（GCS_COMPSTR）——只当 preedit 显示用，绝不当正文；
//   2. 把内核给的插入符位置交给 ImmSetCandidateWindow——候选窗因此跟得上光标；
//   3. 上下文句柄必须成对释放（ImmGetContext / ImmReleaseContext），
//      中途 return 不释放就是每个按键漏一个内核对象。
//
// 正文（含输入法上屏的成品串）不走这里，走 WM_CHAR → KeyPress → TextInputAssembler：
// 探针实测 WinForms 一次只给一个 UTF-16 码元，代理对得自己拼。
//
// 没有输入法的机器上 ImmGetContext 返回 IntPtr.Zero，这里一律安全退化为空串/不放候选窗，
// 英文输入不受影响——这正是"输入法关掉，中文必须打不出来而英文仍能打"那条反证的落点。

using System;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace OODD.Ui.Hosts.WinForms
{
    /// <summary>
    /// 一个窗口句柄上的 IMM32 输入法读写。
    /// </summary>
    public sealed class WinFormsImeBridge
    {
        private const int GCS_COMPSTR = 0x0008;
        private const int CSC_VISIBLE = 0x0009;

        private readonly IntPtr _hwnd;

        /// <summary>为一个窗口句柄建输入法桥。</summary>
        /// <param name="hwnd">窗口句柄（本控件自己的）。</param>
        public WinFormsImeBridge(IntPtr hwnd)
        {
            _hwnd = hwnd;
        }

        /// <summary>
        /// 读当前组合串（preedit）。没有输入法上下文、没有组合串时返回空串。
        /// </summary>
        /// <returns>组合串。</returns>
        public string GetCompositionString()
        {
            IntPtr himc = ImmGetContext(_hwnd);
            if (himc == IntPtr.Zero) return string.Empty;

            try
            {
                int bytes = ImmGetCompositionStringW(himc, GCS_COMPSTR, IntPtr.Zero, 0);
                if (bytes <= 0) return string.Empty;

                IntPtr buffer = Marshal.AllocHGlobal(bytes);
                try
                {
                    int written = ImmGetCompositionStringW(himc, GCS_COMPSTR, buffer, bytes);
                    if (written <= 0) return string.Empty;

                    // 度量给的是字节数，UTF-16 每码元 2 字节；IMM 会把结尾零也算进去，
                    // 所以取完要把尾部的 NUL 摘掉——留着它，文本引擎会当成一个可见字符排进去。
                    int codeUnits = written / 2;
                    string text = Marshal.PtrToStringUni(buffer, codeUnits) ?? string.Empty;
                    if (text.Length > 0 && text[text.Length - 1] == '\u0000')
                    {
                        text = text.Substring(0, text.Length - 1);
                    }

                    return text;
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
            finally
            {
                ImmReleaseContext(_hwnd, himc);
            }
        }

        /// <summary>
        /// 把候选窗摆到屏幕坐标 (anchorX, anchorY)，并告诉输入法插入符占掉哪一块
        /// （rcArea 是"候选窗要避开的区域"，即插入符本身）。
        /// </summary>
        /// <param name="anchorX">候选窗左上角的屏幕 x（设备像素）。</param>
        /// <param name="anchorY">候选窗左上角的屏幕 y（设备像素）。</param>
        /// <param name="caretScreenRect">插入符矩形（屏幕坐标、设备像素）。</param>
        /// <returns>输入法认了这个位置则 true；没有输入法上下文时 false。</returns>
        public bool TrySetCandidateWindow(int anchorX, int anchorY, SKRect caretScreenRect)
        {
            IntPtr himc = ImmGetContext(_hwnd);
            if (himc == IntPtr.Zero) return false;

            try
            {
                CANDIDATEFORM form = new CANDIDATEFORM();
                form.dwIndex = 0;                     // 0 = 按左上角摆，不用字块左下角那套
                form.dwStyle = CSC_VISIBLE;
                form.ptCurrentPos = new POINT { X = anchorX, Y = anchorY };
                form.rcArea = new RECT
                {
                    Left = (int)Math.Round(caretScreenRect.Left, MidpointRounding.AwayFromZero),
                    Top = (int)Math.Round(caretScreenRect.Top, MidpointRounding.AwayFromZero),
                    Right = (int)Math.Round(caretScreenRect.Right, MidpointRounding.AwayFromZero),
                    Bottom = (int)Math.Round(caretScreenRect.Bottom, MidpointRounding.AwayFromZero),
                };
                return ImmSetCandidateWindow(himc, ref form);
            }
            finally
            {
                ImmReleaseContext(_hwnd, himc);
            }
        }

        [DllImport("imm32.dll")]
        private static extern IntPtr ImmGetContext(IntPtr hWnd);

        [DllImport("imm32.dll")]
        private static extern bool ImmReleaseContext(IntPtr hWnd, IntPtr hIMC);

        [DllImport("imm32.dll", CharSet = CharSet.Unicode)]
        private static extern int ImmGetCompositionStringW(IntPtr hIMC, int dwIndex, IntPtr lpBuf, int dwBufLen);

        [DllImport("imm32.dll")]
        private static extern bool ImmSetCandidateWindow(IntPtr hIMC, ref CANDIDATEFORM lpCandidate);

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct CANDIDATEFORM
        {
            public int dwIndex;
            public int dwStyle;
            public POINT ptCurrentPos;
            public RECT rcArea;
        }
    }
}
