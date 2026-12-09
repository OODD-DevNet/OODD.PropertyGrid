// WinUI 3 宿主适配 · 重量层弹层的**逻辑**（纯逻辑侧，可无头测试）。
//
// 这个类管的是"开窗之前与开完窗之后"的那几步，全部不需要 WinUI：
//   1. 内核的 PopupRequest（设备像素，相对表面）→ 屏幕上的设备像素矩形：只做一次平移；
//   2. 记账：真正开出去几次、收回去几次、最后一次开在哪儿——
//      负对照与回归都靠这几个数字，"窗口还在不在"是没法断言的；
//   3. 用户在窗口里点了一行：把这一行交回**内核**写回，再由内核收层。
//      本类不复制任何提交语义（整值替换是 DropdownEditor 的事）。
//
// 三条口径（一条都不能错）：
//   · PopupRequest.DeviceRect **已经是设备像素**（内核乘过一次 ScaleFactor），
//     这里只做一次加法，绝不再乘一次 scale——乘两次就打到别的格子去了；
//   · 窗口尺寸就是 DeviceRect 的尺寸：宿主不能按自己的 AutoSize/Font/DPI 重新量一遍；
//   · 单项高度取自**内核弹层内容**（IPopupContent.ItemHeight，即 DropdownEditor.ItemHeight），
//     不从 LogicalRect.Height / Items.Count 反推——那是第二套口径，
//     内核哪天给最后一行留了半个字高，反推出来的行高就整体偏一档。
//
// 本文件按 netstandard2.0 的 API 面编写。

using System;
using System.Collections.Generic;
using SkiaSharp;
using OODD.Ui.Core;
using OODD.Ui.Layer;

namespace OODD.Ui.Hosts.WinUi
{
    /// <summary>
    /// 重量层弹层宿主（纯逻辑侧）：把内核的弹层请求翻成"在屏幕某处开一块矩形"，
    /// 并把窗口回报的"点了第几行"交回内核。
    /// </summary>
    public sealed class WinUiPopupLayerLogic : IPopupLayerHost
    {
        private readonly WinUiPropertyGridHost _host;
        private readonly IWinUiPopupWindow _window;
        private readonly IWinUiSurfaceOrigin _origin;

        /// <summary>
        /// 构造弹层逻辑并把两条线接上：
        /// <see cref="WinUiPropertyGridHost.HeavyPopupProvider"/> ← 本类的 <see cref="TryShowPopup"/>，
        /// <see cref="WinUiPropertyGridHost.PopupClosedRequested"/> ← 本类的 <see cref="HidePopup"/>。
        /// </summary>
        /// <param name="host">纯逻辑层宿主（内核接线在这一侧）。</param>
        /// <param name="window">真正开窗的那一侧。</param>
        /// <param name="origin">表面原点的屏幕坐标来源。</param>
        public WinUiPopupLayerLogic(WinUiPropertyGridHost host, IWinUiPopupWindow window, IWinUiSurfaceOrigin origin)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
            _window = window ?? throw new ArgumentNullException(nameof(window));
            _origin = origin ?? throw new ArgumentNullException(nameof(origin));

            _host.HeavyPopupProvider = TryShowPopup;
            _host.PopupClosedRequested = HidePopup;
            _window.ItemPicked += HandleWindowItemPicked;

            // 勾选态变了要重画：flags 勾一位之后弹层还开着，
            // 候选项是内核那份活列表，重画一遍就会读到新的勾选标记。
            _host.Events.Popups.ContentChanged += OnPopupContentChanged;
        }

        /// <summary>内核说弹层内容变了：让窗口重画一次。</summary>
        private void OnPopupContentChanged()
        {
            if (!IsShowing) return;
            // 高亮是内容自己的事实：键盘挪了高亮而 SelectedIndex（开层快照）不能动。
            _window.SetHighlightedIndex(_host.Events.Popups.DisplayedIndex - _host.Events.Popups.DisplayFirstIndex);
            _window.InvalidateSurface();
        }

        /// <summary>真正开出去的次数。负对照与回归都用它记账。</summary>
        public int ShowCount { get; private set; }

        /// <summary>收回去的次数。</summary>
        public int HideCount { get; private set; }

        /// <summary>当前是否有一块重量层在显示。</summary>
        public bool IsShowing { get; private set; }

        /// <summary>最近一次开出去的屏幕矩形（设备像素）。</summary>
        public SKRectI LastScreenRect { get; private set; }

        /// <summary>最近一次交给窗口的候选项（窗口化内容只含可见窗口那一段）。</summary>
        public IReadOnlyList<string> LastItems { get; private set; } = Array.Empty<string>();

        /// <summary>可见窗口首项在全量 Items 里的下标；窗口回报的行号要加它才是全量下标。</summary>
        public int LastFirstIndex { get; private set; }

        /// <summary>最近一次交给窗口的选中下标（相对可见窗口，-1 = 无选中）。</summary>
        public int LastSelectedIndex { get; private set; } = -1;

        /// <summary>最近一次交给窗口的单项高度（逻辑单位，来自内核）。</summary>
        public float LastItemHeight { get; private set; } = 20f;

        /// <summary>窗口回报"第 index 行被点了"之后，内核有没有把这一项写回。</summary>
        public int PickCount { get; private set; }

        /// <inheritdoc />
        public bool TryShowPopup(PopupRequest request)
        {
            SKRect device = request.DeviceRect;

            // 没有面积的请求（零宽/零高）开不出窗口：内核会拿 false 降级到轻量层。
            if (!UiRects.HasArea(device)) return false;

            // 单项高度的唯一来源：内核此刻挂在弹层管理器上的那份内容。
            // 拿不到内容就说明这一路根本没有可显示的候选项，不猜第二套口径。
            IPopupContent? content = _host.Events.Popups.Content;
            if (content == null) return false;

            _origin.GetSurfaceOrigin(out int originX, out int originY);

            // 只加不乘：device 已经是设备像素口径。
            int x = originX + Round(device.Left);
            int y = originY + Round(device.Top);
            int width = Round(device.Width);
            int height = Round(device.Height);
            if (width <= 0 || height <= 0) return false;

            SKRectI screenRect = new SKRectI(x, y, x + width, y + height);

            int displayedIndex = _host.Events.Popups.DisplayedIndex;
            int first = _host.Events.Popups.DisplayFirstIndex;
            IReadOnlyList<string> shown = _host.Events.Popups.DisplayItems;
            _window.ShowAt(screenRect, shown, displayedIndex - first, _host.ScaleFactor, content.ItemHeight);

            LastScreenRect = screenRect;
            LastItems = shown;
            LastFirstIndex = first;
            LastSelectedIndex = displayedIndex - first;
            LastItemHeight = content.ItemHeight;
            IsShowing = true;
            ShowCount++;
            return true;
        }

        /// <inheritdoc />
        public void HidePopup()
        {
            _window.Hide();
            HideCount++;
            IsShowing = false;
        }

        /// <summary>
        /// 窗口回报的第 index 行被点中：交回内核写回，成功后由内核收层。
        /// </summary>
        /// <param name="index">候选项下标（0 起）。</param>
        /// <returns>内核认下了这一次选择并写回了值时 true。</returns>
        /// <remarks>
        /// <para>
        /// 这里**不**自己改模型、也**不**自己关窗后就算完：
        /// 写回走 <see cref="WinUiPropertyGridHost.SelectPopupItem"/>（内核的 IPopupContent.SelectItem），
        /// 收层走 <see cref="WinUiPropertyGridHost.ClosePopup"/>（内核的 PopupLayerManager.Close），
        /// 后者会把 <see cref="WinUiPropertyGridHost.PopupClosedRequested"/> 报回来，
        /// 于是"关窗"这一动作只有一个发起方——内核。宿主自己关一次、内核再报一次
        /// 就是两次隐藏、两次通知，记账立刻对不上。
        /// </para>
        /// <para>没在显示时（窗口已经自己收了、内核那边的延迟事件后到）这一条是 no-op。</para>
        /// </remarks>
        public bool OnWindowItemPicked(int index)
        {
            if (!IsShowing) return false;

            // 窗口只报"可见窗口第几行"，SelectPopupItem 要的是全量下标。
            bool written = _host.SelectPopupItem(LastFirstIndex + index);
            PickCount++;
            if (!written) return false;

            // 收不收层由内核决定：flags 勾一位之后还要接着勾下一位，弹层留着不关；
            // 普通下拉选完即收。收层走内核的 PopupLayerManager，内核再报回来收窗，
            // "关窗"这一动作只有一个发起方。
            _host.ClosePopupAfterSelect();
            return true;
        }

        /// <summary>窗口事件的落地（<see cref="Action{T}"/> 必须是 void，所以另起一个转发）。</summary>
        /// <param name="index">候选项下标。</param>
        private void HandleWindowItemPicked(int index)
        {
            OnWindowItemPicked(index);
        }

        /// <summary>
        /// 落在弹层某一行上的 y（逻辑单位，相对弹层矩形左上角）→ 行下标。
        /// </summary>
        /// <param name="y">相对弹层顶边的逻辑 y。</param>
        /// <param name="itemHeight">单项高度（逻辑单位，内核给的）。</param>
        /// <param name="itemCount">候选项条数。</param>
        /// <returns>行下标；落在范围外或高度非法时 -1（没有这一行，不该写回）。</returns>
        /// <remarks>
        /// 窗口那一侧唯一的几何判断，所以单独拎成纯函数：
        /// 行高的口径与 <see cref="TryShowPopup"/> 用的是同一个数，不是两处各算一遍。
        /// </remarks>
        public static int IndexAtLogicalY(float y, float itemHeight, int itemCount)
        {
            if (itemHeight <= 0f) return -1;
            if (itemCount <= 0) return -1;
            if (y < 0f) return -1;

            int index = (int)(y / itemHeight);
            if (index < 0 || index >= itemCount) return -1;
            return index;
        }

        /// <summary>取整一律"远离零"：凑偶舍入会让相邻两档在某个 DPI 下抢同一个像素。</summary>
        private static int Round(double value)
        {
            return (int)Math.Round(value, MidpointRounding.AwayFromZero);
        }
    }
}
