// IME 候选窗锚点：把内核给的插入符矩形翻成"隐藏输入法代理该摆在哪"。
//
// 为什么这一条要在纯逻辑层（A 层）而不是壳层里：
// 摆错位置是**换算口径**错，不是窗口错。插入符矩形由内核产出
// （设备像素、相对表面，见 src/OODD.Ui/Input/UiEventHandler.cs 的
// PushCaretToDevice），到 Uno 的摆放坐标只剩两件事：**除一次 scale**、
// **加一个固定间隙**。这两步留在壳层就变成"每条腿各写一遍、各写各的"，
// 而且壳层要真开一个窗口才能验——本仓库的验收口径是不启动 GUI。
// 放到这里，无头测试就能把它钉住。
//
// 一条纪律：**这里只除不乘**。deviceRect 已经是设备像素（内核乘过一次 ScaleFactor），
// 再乘一次就是换算两遍——症状是 200% 下候选窗跑到编辑行的两行开外。
// 除法只此一处，用的就是 UnoHostGeometry（那条腿坐标换算的唯一出入口），
// 不在这儿另起一份除法，免得两份除法各自漂。
//
// Uno 这一头与 WinForms 那一头的形状差别：
//   · WinForms 的候选窗锚点交给 IMM32，单位是**设备像素**，所以那边只加不乘；
//   · Uno 的摆放目标是 Canvas.SetLeft/SetTop，单位是 **DIP（逻辑像素）**，
//     所以这边是"除一次 scale 得到 DIP"——与弹层摆放同一条口径
//     （见壳层 OnPopupRequested 里那一次除法）。
//   两条腿各自的"唯一一次换算"都发生在摆放那一处，方向不同是因为单位不同。

using SkiaSharp;

namespace OODD.Ui.Hosts.Uno
{
    /// <summary>
    /// Uno 宿主输入法代理的摆放锚点换算。纯函数，无状态。
    /// </summary>
    public static class UnoImePlacement
    {
        /// <summary>
        /// 代理左上角与插入符左上角之间的固定间隙（**逻辑像素 / DIP**，横竖同一个值）。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 加在除法**之后**：间隙的物理含义是"屏幕上看着隔多远"，那是 DIP 量，
        /// 加在除法之前就会跟着 DPI 一起变，200% 下比 100% 下宽一倍。
        /// </para>
        /// <para>
        /// 当前值是 0：代理的左上角就压在插入符的左上角。这个 0 是壳层搬进来时的既有行为，
        /// 不是量出来的最优值——代理自带内边距，它的插入点会比网格的光标略偏右下，
        /// 要修这个偏差就应该改这一个常量，而不是在壳层里再加一次偏移。
        /// 本机不允许启动 GUI，所以这一条没有实测依据；等有人在上机核对后把它改掉，
        /// 本文件的无头测试仍然成立（测试读的就是这个常量，不写死数字）。
        /// </para>
        /// </remarks>
        public const double CaretGapDip = 0.0;

        /// <summary>
        /// 由内核给的插入符矩形求输入法代理的摆放位置（DIP，相对承载表面）。
        /// </summary>
        /// <param name="caretDeviceRect">插入符矩形（设备像素，相对表面，内核产出）。</param>
        /// <param name="scale">设备像素 / 逻辑单位。</param>
        /// <param name="surfaceOriginX">承载表面原点在宿主坐标系里的 x（DIP）。</param>
        /// <param name="surfaceOriginY">承载表面原点在宿主坐标系里的 y（DIP）。</param>
        /// <param name="anchorX">代理左上角的 x（DIP）。</param>
        /// <param name="anchorY">代理左上角的 y（DIP）。</param>
        /// <returns>有可锚定的插入符时返回 true；矩形没有高度时返回 false（没得锚）。</returns>
        /// <remarks>
        /// <para>
        /// 高度为 0 的矩形表示"这一格根本没有插入符"（只读格、复选格、没格子在打字）。
        /// 拿它当锚点的话代理会钉在表面原点，输入法候选窗就跑到窗口左上角去了——
        /// 看起来像输入法坏了，其实是宿主把一个"没有位置"当成了一个位置。
        /// 内核其实也不会发这种矩形（<c>PushCaretToDevice</c> 遇到
        /// <c>CaretLogicalRect.Height &lt;= 0</c> 直接 return），
        /// 这一条是**契约的自守**：宿主不假设生产者一定守规矩。
        /// </para>
        /// <para>
        /// 换算只有一步除法（<see cref="UnoHostGeometry.ToLogicalX(double,double)"/>），
        /// 加的是原点与固定间隙，全程没有第二次乘。
        /// </para>
        /// </remarks>
        public static bool TryGetProxyAnchor(
            SKRect caretDeviceRect, double scale,
            double surfaceOriginX, double surfaceOriginY,
            out double anchorX, out double anchorY)
        {
            anchorX = 0.0;
            anchorY = 0.0;

            if (caretDeviceRect.Height <= 0f) return false;

            // 唯一的两次除法：设备像素 → DIP。原点与间隙都是 DIP，直接加。
            anchorX = surfaceOriginX
                + UnoHostGeometry.ToLogicalX(caretDeviceRect.Left, scale) + CaretGapDip;
            anchorY = surfaceOriginY
                + UnoHostGeometry.ToLogicalY(caretDeviceRect.Top, scale) + CaretGapDip;
            return true;
        }
    }
}
