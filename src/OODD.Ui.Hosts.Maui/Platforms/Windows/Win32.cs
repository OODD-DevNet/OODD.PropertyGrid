// Win32 最小子集：只为了把"主窗口客户区左上角"与"弹层窗口自身的边框尺寸"量出来。
//
// 为什么需要它（探针实测，FINDINGS 第 4/23 条）：
//   MAUI 的 Window.X/Y/Width/Height 是 DIP，经 WindowExtensions 映射成 AppWindow.Move/Resize，
//   而 AppWindow.Move/Resize 搬的是**窗口框**（含标题栏与 Win11 的不可见缩放边），不是客户区。
//   差的就是这段边框。这里不猜边框高度，而是量出来：
//   GetWindowRect（框）− GetClientRect（客户区）+ ClientToScreen（客户区原点）三件套。
//   摆位用 SetWindowPos 而不是 AppWindow.Move——后者到底以框还是客户区为基准属于外部约定，
//   而 SetWindowPos 的语义只有一套（就是 GetWindowRect 那一套）。
//
// 只用 P/Invoke，不引 COM Interop、不引 System.Drawing.Common。

using System;
using System.Runtime.InteropServices;

namespace OODD.Ui.Hosts.Maui
{
    internal static class Win32
    {
        internal const uint SWP_NOZORDER = 0x0004;
        internal const uint SWP_NOACTIVATE = 0x0010;

        [StructLayout(LayoutKind.Sequential)]
        internal struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct POINT
        {
            public int X;
            public int Y;
        }

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter,
                                                int X, int Y, int cx, int cy, uint uFlags);

        /// <summary>
        /// 一个窗口的实测度量：窗口框（GetWindowRect）与客户区（GetClientRect + ClientToScreen）。
        /// 全部是屏幕设备像素。窗口框与客户区之差就是标题栏与边框——量出来的，不猜。
        /// </summary>
        internal struct WindowMetrics
        {
            public int FrameLeft;
            public int FrameTop;
            public int FrameWidth;
            public int FrameHeight;

            /// <summary>客户区左上角的屏幕坐标。</summary>
            public int ClientX;
            public int ClientY;
            public int ClientWidth;
            public int ClientHeight;

            /// <summary>客户区相对窗口框的左偏移（标题栏/左边框 + Win11 的不可见缩放边）。</summary>
            public int BorderLeft { get { return ClientX - FrameLeft; } }

            /// <summary>客户区相对窗口框的上偏移（标题栏高度）。</summary>
            public int BorderTop { get { return ClientY - FrameTop; } }

            /// <summary>客户区右侧的边框宽度。</summary>
            public int BorderRight { get { return FrameWidth - ClientWidth - BorderLeft; } }

            /// <summary>客户区下侧的边框高度。</summary>
            public int BorderBottom { get { return FrameHeight - ClientHeight - BorderTop; } }
        }

        /// <summary>量一个窗口的窗口框与客户区。失败返回 false。</summary>
        internal static bool TryMeasure(IntPtr hWnd, out WindowMetrics m)
        {
            m = default;
            if (hWnd == IntPtr.Zero) return false;

            RECT frame;
            if (!GetWindowRect(hWnd, out frame)) return false;
            RECT client;
            if (!GetClientRect(hWnd, out client)) return false;
            POINT origin = new POINT { X = client.Left, Y = client.Top };
            if (!ClientToScreen(hWnd, ref origin)) return false;

            m.FrameLeft = frame.Left;
            m.FrameTop = frame.Top;
            m.FrameWidth = frame.Right - frame.Left;
            m.FrameHeight = frame.Bottom - frame.Top;
            m.ClientX = origin.X;
            m.ClientY = origin.Y;
            m.ClientWidth = client.Right - client.Left;
            m.ClientHeight = client.Bottom - client.Top;
            return true;
        }

        /// <summary>客户区左上角的屏幕坐标（设备像素）。失败时返回 false。</summary>
        internal static bool TryClientOrigin(IntPtr hWnd, out int x, out int y)
        {
            x = 0;
            y = 0;
            if (hWnd == IntPtr.Zero) return false;
            RECT client;
            if (!GetClientRect(hWnd, out client)) return false;
            POINT origin = new POINT { X = client.Left, Y = client.Top };
            if (!ClientToScreen(hWnd, ref origin)) return false;
            x = origin.X;
            y = origin.Y;
            return true;
        }
    }
}
