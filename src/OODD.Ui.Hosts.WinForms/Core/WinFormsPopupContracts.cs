// 弹层契约（纯逻辑侧）。
//
// 为什么把弹层窗口抽象成接口：
//   探针实测「弹层抢焦点会杀死键盘通道」——焦点一旦落到弹层上，
//   之后的方向键/字符/IME 消息全进弹层，主表面再也收不到，
//   症状是"下拉一开就再也打不了字"。
//   这条要能被无头测试证伪，就需要一个"记账器"：弹层窗口被要求激活时记一笔。
//   真实实现是无边框顶层 Form（WS_EX_NOACTIVATE + ShowWithoutActivation），
//   测试实现是假窗口（记账 Activate 调用次数）。
//
// 这一层在 netstandard2.0 上，所以接口里不许出现 IWin32Window、Form、Point 之类。

using System.Collections.Generic;

namespace OODD.Ui.Hosts.WinForms
{
    /// <summary>重量层弹层窗口。真实实现是无边框顶层窗；测试里换成记账的假实现。</summary>
    public interface IWinFormsPopupWindow
    {
        /// <summary>
        /// 把弹层摆到屏幕上的某个位置并显示。坐标与尺寸都是**设备像素**。
        /// </summary>
        /// <param name="screenX">屏幕 x（设备像素）。</param>
        /// <param name="screenY">屏幕 y（设备像素）。</param>
        /// <param name="width">宽（设备像素）。</param>
        /// <param name="height">高（设备像素）。</param>
        /// <param name="items">候选项。</param>
        /// <param name="selectedIndex">当前选中项下标，-1 表示无选中。</param>
        void ShowAt(int screenX, int screenY, int width, int height,
                    IReadOnlyList<string> items, int selectedIndex);

        /// <summary>隐藏弹层。</summary>
        void Hide();

        /// <summary>
        /// 激活弹层（抢焦点）。
        ///
        /// 这一条**只存在于契约里，不许被适配层调用**：
        /// 弹层一抢焦点，主表面的键盘通道就断了。
        /// 把它留在契约里，是为了让"抢焦点"这件事在无头测试里可被记账、可被证伪。
        /// </summary>
        void Activate();
    }

    /// <summary>表面原点在屏幕上的位置（设备像素）。</summary>
    public interface IWinFormsSurfaceOrigin
    {
        /// <summary>取表面原点的屏幕坐标。</summary>
        /// <param name="screenX">屏幕 x（设备像素）。</param>
        /// <param name="screenY">屏幕 y（设备像素）。</param>
        void GetSurfaceOrigin(out int screenX, out int screenY);
    }
}
