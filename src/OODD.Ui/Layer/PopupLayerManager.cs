// L6 弹层：轻量层（画在自己表面里，会被父容器裁）与重量层（宿主另开一块表面，不会被裁）双路径。
//
// 择路只有一条规矩：先问宿主能不能开重量层（IPopupLayerHost.TryShowPopup），
// 宿主拒绝或不支持就降级到轻量层。降级不是失败——轻量层照样能用，只是会被裁。
//
// 一条不能错的纪律：设备矩形 = 逻辑矩形 × ScaleFactor，只乘一次。
// 逻辑矩形是 96dpi 基准的，宿主拿去定位 OS 弹出窗口时要的是设备像素；
// 在内核里乘过一次之后，宿主再乘一次就打不中位置了（探针阶段已经量过这件事）。

using System;
using System.Collections.Generic;
using SkiaSharp;
using OODD.Ui.Core;
using OODD.Ui.Input;

namespace OODD.Ui.Layer
{
    /// <summary>弹层当前走的路径。</summary>
    public enum PopupMode
    {
        /// <summary>没有弹层。</summary>
        None = 0,

        /// <summary>重量层：宿主另开一块独立表面（OS 弹出窗口），不被父容器裁切。</summary>
        Heavy = 1,

        /// <summary>轻量层：画在自身表面里，必然被父容器的裁切切掉。</summary>
        Lightweight = 2,
    }

    /// <summary>
    /// 弹层内容。内核画轻量层时用它，宿主画重量层时用它给出的候选项与锚点。
    /// </summary>
    public interface IPopupContent
    {
        /// <summary>候选项。重量层由宿主据此自己画。</summary>
        IReadOnlyList<string> Items { get; }

        /// <summary>当前选中项下标，-1 表示无选中。</summary>
        int SelectedIndex { get; }

        /// <summary>打开这个弹层的锚点格子下标；没有有效锚点时为 -1。</summary>
        int OwnerCellIndex { get; }

        /// <summary>宿主侧内容载荷。内核不解释它。</summary>
        object? Payload { get; }

        /// <summary>单项高度（逻辑单位）。</summary>
        float ItemHeight { get; }

        /// <summary>弹层矩形，树坐标（未滚动）。轻量层按它绘制。</summary>
        SKRect ContentBounds { get; }

        /// <summary>弹层矩形，表面坐标（已去掉滚动偏移）。重量层与命中测试按它。</summary>
        SKRect SurfaceBounds { get; }

        /// <summary>画弹层内容。只在轻量层路径上被调用。</summary>
        void PaintContent(SKCanvas canvas, UiTheme theme, UiPaints paints);

        /// <summary>选中一项。返回 false 表示不认这个下标。</summary>
        bool SelectItem(int index);
    }

    /// <summary>
    /// 可选的第二面：内容想知道"自己已经被关掉了"。
    ///
    /// 为什么要单开一个接口，而不是往 <see cref="IPopupContent"/> 上加成员：
    /// 那个接口有 5 个实现者，其中 3 个是测试假件，加成员等于把假件全牵连一遍，
    /// 而且"想知道被关掉"并不是每个内容都需要的最低要求。
    /// 只挂在这条通知路上，认得它的内容才有回调。
    ///
    /// 为什么非要有这条通知：开层的编辑器各自记了一个 `_popupOpen`（下拉、flags 勾选表都是），
    /// 而关闭有四条路（点外面 / ESC / 滚轮 / 选完收层），全都不回头它。
    /// 于是那个公开属性成了单向闩——开过一次就永远说自己开着，
    /// 按本仓"只有形状没有消费者的 API 就是假功能"的口径，它现在的值是不能信的。
    /// 有了这条，属性的值才第一次由"实际发生过什么"决定。
    /// </summary>
    public interface IPopupDismissAware
    {
        /// <summary>弹层已被收掉（四条关闭路径都走这一条）。此刻收层动作已经做完。</summary>
        void OnPopupDismissed();
    }

    /// <summary>弹层服务。编辑器通过它开下拉。</summary>
    public interface IPopupService
    {
        /// <summary>是否有弹层处于打开状态。</summary>
        bool IsOpen { get; }

        /// <summary>打开弹层。返回 false 表示打不开（例如宿主拒绝且内容为空）。</summary>
        bool Show(IPopupContent content);

        /// <summary>关闭弹层。没有弹层时是无害的。</summary>
        void Close();
    }

    /// <summary>
    /// 弹层管理器：持有一份弹层状态，负责择路与三条关闭路径。
    /// </summary>
    public sealed class PopupLayerManager : IPopupService
    {
        private readonly UiRoot _root;
        private IPopupContent? _content;
        private PopupMode _mode = PopupMode.None;
        private PopupRequest? _request;
        private IPopupCheckListContent? _checkList;
        private IPopupMutableContent? _mutable;

        /// <summary>
        /// 开层事务留给"打开动作自身引发的那一次失焦"的豁免次数（0 或 1）。
        /// 见 <see cref="TryConsumeOpeningFocusLoss"/>。
        /// </summary>
        private int _openingFocusLossGrace;

        /// <summary>
        /// 弹层内容的状态变了（flags 勾选态变了、日历翻月了）。宿主靠它重画弹层。
        ///
        /// 为什么内核要转发这一条：内容状态是**内容**的事实，内容不知道宿主是谁；
        /// 而宿主要在重量层里把新的勾选标记 / 新的月份画出来。中间这一跳由内核做，
        /// 免得每个宿主都自己去内容上订阅、自己判断订阅该不该解绑。
        /// </summary>
        public event Action? ContentChanged;

        /// <summary>构造管理器。宿主通过 <see cref="IUiHost.PopupHost"/> 决定重量层能不能开。</summary>
        public PopupLayerManager(UiRoot root)
        {
            _root = root ?? throw new ArgumentNullException(nameof(root));
        }

        /// <summary>是否有弹层打开。</summary>
        public bool IsOpen
        {
            get { return _content != null; }
        }

        /// <summary>当前弹层走的路径。</summary>
        public PopupMode Mode
        {
            get { return _mode; }
        }

        /// <summary>当前弹层内容。</summary>
        public IPopupContent? Content
        {
            get { return _content; }
        }

        /// <summary>最近一次发给宿主的请求。重量层路径下它就是宿主拿到的那份。</summary>
        public PopupRequest? LastRequest
        {
            get { return _request; }
        }

        /// <summary>
        /// 重量层当前该画哪一行高亮：<see cref="IPopupKeyboardContent.HighlightedIndex"/>（认键盘的内容），
        /// 否则退回 <see cref="IPopupContent.SelectedIndex"/>（已提交值）。
        ///
        /// 为什么要单开这一条，而不是让宿主读 <see cref="PopupRequest.SelectedIndex"/>：
        /// 那个字段是**开层瞬间的已提交值快照**，键盘挪高亮时它按语义不能动；
        /// 六条腿的重量层都缓存了那份请求，内容变了只重画，于是画面一直停在旧行——
        /// 值语义对（回车写高亮行）、用户却看不见高亮走到哪儿。
        /// 高亮是内容自己的事实，内核在这里统一取一次，宿主不必各自判断内容认不认键盘契约。
        /// WinForms 重量层直接调 <c>PaintContent</c>（画的是内容里的高亮），本来就是对的，不受影响。
        /// </summary>
        public int DisplayedIndex
        {
            get
            {
                IPopupContent? content = _content;
                if (content == null) return -1;
                IPopupKeyboardContent? keyboard = content as IPopupKeyboardContent;
                if (keyboard != null) return keyboard.HighlightedIndex;
                return content.SelectedIndex;
            }
        }

        /// <summary>
        /// 重量层当前该从全量 <see cref="IPopupContent.Items"/> 的哪一项开始画。
        /// 窗口化内容取 <see cref="IPopupWindowedListContent.FirstVisibleIndex"/>，其余恒为 0。
        /// 与 <see cref="DisplayItemCount"/> 配套：宿主只画这一段，别把几百个族名塞进 240px 的弹层。
        /// </summary>
        public int DisplayFirstIndex
        {
            get
            {
                IPopupWindowedListContent? windowed = _content as IPopupWindowedListContent;
                return windowed == null ? 0 : windowed.FirstVisibleIndex;
            }
        }

        /// <summary>重量层当前该画几行：窗口容量与剩余项数取小，非窗口内容就是全量项数。</summary>
        public int DisplayItemCount
        {
            get
            {
                IPopupContent? content = _content;
                if (content == null) return 0;
                IPopupWindowedListContent? windowed = content as IPopupWindowedListContent;
                if (windowed == null) return content.Items == null ? 0 : content.Items.Count;

                int remaining = (content.Items == null ? 0 : content.Items.Count) - DisplayFirstIndex;
                if (remaining < 0) remaining = 0;
                int visible = windowed.VisibleItemCount;
                return remaining < visible ? remaining : visible;
            }
        }

        /// <summary>
        /// 重量层画一行的高度：取内容自己的 <see cref="IPopupContent.ItemHeight"/>，
        /// 绝不用「弹层总高 ÷ 全量项数」反推——窗口化内容那样会把 12 行挤成几十条细线。
        /// </summary>
        public float DisplayItemHeight
        {
            get
            {
                IPopupContent? content = _content;
                if (content == null) return 20f;
                float height = content.ItemHeight;
                return height > 0f ? height : 20f;
            }
        }

        /// <summary>
        /// 重量层当前该画的候选项：窗口化内容只给可见窗口那一段，其余给全量。
        /// 六腿都拿这一份，避免各自写切片再各自写错"滚动后点首行选成 Items[0]"（0.36 NC-A 的教训）。
        /// </summary>
        public IReadOnlyList<string> DisplayItems
        {
            get
            {
                IPopupContent? content = _content;
                IReadOnlyList<string>? all = content == null ? null : content.Items;
                if (all == null || all.Count == 0) return Array.Empty<string>();

                int first = DisplayFirstIndex;
                int count = DisplayItemCount;
                if (first == 0 && count == all.Count) return all;

                var shown = new List<string>(count);
                for (int i = 0; i < count && first + i < all.Count; i++) shown.Add(all[first + i]);
                return shown;
            }
        }

        /// <summary>宿主的缩放系数。设备矩形换算用它，只乘一次。</summary>
        public float ScaleFactor
        {
            get
            {
                float scale = _root.Host.ScaleFactor;
                return scale > 0f ? scale : 1f;
            }
        }

        /// <summary>打开弹层：先问宿主能不能开重量层，不能就降级轻量层。</summary>
        public bool Show(IPopupContent content)
        {
            if (content == null) return false;
            Close();

            // 先留一次"开层失焦"豁免，再问宿主开窗：TryShowPopup 里的
            // Popup.IsOpen=true 可能同步触发主控件 LostFocus → CaptureLost，
            // 也可能把那次失焦排进 Dispatcher 队列晚一步到。两种时序都要接住。
            // 降级轻量层时下面会把这次豁免清掉——轻量层不抢焦点，不该改变老契约。
            _openingFocusLossGrace = 1;

            _content = content;
            SubscribeContent(content);

            SKRect logical = content.SurfaceBounds;
            PopupRequest request = new PopupRequest
            {
                LogicalRect = logical,
                DeviceRect = ScaleToDevice(logical, ScaleFactor),
                Items = content.Items,
                SelectedIndex = content.SelectedIndex,
                OwnerCellIndex = content.OwnerCellIndex,
                Payload = content.Payload,
            };
            _request = request;

            IPopupLayerHost? host = _root.Host.PopupHost;
            if (host != null && host.TryShowPopup(request))
            {
                _mode = PopupMode.Heavy;
                return true;
            }

            // 降级：轻量层画在自己的表面里，会被父容器裁——这是已知限制，不是失败。
            // 它不另开窗口、不抢焦点，所以"失焦即收"的既有契约原样保留。
            _openingFocusLossGrace = 0;
            _mode = PopupMode.Lightweight;
            return true;
        }

        /// <summary>关闭弹层，并通知宿主收起重量层。</summary>
        public void Close()
        {
            // 层已经收掉了，开层事务留下的那次失焦豁免也不能再留着，
            // 否则会误免掉下一次与本次弹层无关的失焦。
            _openingFocusLossGrace = 0;
            if (_content == null && _mode == PopupMode.None) return;

            // 通知对象要在清状态之前摘下来：_content 一置 null，就没谁知道"刚才那个弹层归谁"了。
            IPopupDismissAware? aware = _content as IPopupDismissAware;

            UnsubscribeContent();
            _content = null;
            _mode = PopupMode.None;
            _request = null;
            IPopupLayerHost? host = _root.Host.PopupHost;
            if (host != null) host.HidePopup();

            // 最后一步才通知：内容背后的编辑器在这里抹掉"我开着弹层"那个标记。
            // 放在收层动作之后，编辑器读到的才是"已经关了"的现场，而不是半关状态。
            if (aware != null) aware.OnPopupDismissed();
        }

        /// <summary>
        /// 消费"打开动作自身引发的那一次失焦"。只有重量层开层时留了一次配额，
        /// 且无论那次失焦是同步到达（Popup.IsOpen 的 setter 里）还是异步排进
        /// Dispatcher 队列，都只豁免这一次。
        /// </summary>
        /// <returns>
        /// true = 这次 CaptureLost 是开层副作用，内核不该把弹层收掉；
        /// false = 没有待消费的豁免，调用方按既有契约收层。
        /// </returns>
        /// <remarks>
        /// 为什么豁免放在管理器而不是输入处理器：开层事务在这里开始、也在这里结束，
        /// 输入处理器只问"有没有豁免"，不必知道宿主会在哪一帧把焦点还给主控件。
        /// 为什么只给一次：用户真的切走窗口时的失焦必须仍然能收层，
        /// 无限期豁免会让弹层挂在已经失活的窗口上。
        /// </remarks>
        public bool TryConsumeOpeningFocusLoss()
        {
            if (_openingFocusLossGrace <= 0) return false;
            _openingFocusLossGrace--;
            return true;
        }

        /// <summary>
        /// 选中一项之后的收层。
        ///
        /// 与 <see cref="Close"/> 的区别只有一条：内容声明"勾完保持打开"时，
        /// 这里**不收**，返回 false。返回 true 表示已经收掉了。
        ///
        /// 为什么要有这一条而不是让 Close 自己判断：Close 还有另外三个调用点
        /// （点外面、ESC、滚轮），那三处是"用户放弃了这个弹层"，必须无条件收掉。
        /// 把"选完收不收"混进 Close，那三处就会在 flags 上收不掉——
        /// 弹层关不掉，下一次点击还会被它吃掉。
        /// </summary>
        /// <returns>弹层已经收掉时 true；保持打开时 false。</returns>
        public bool CloseAfterSelect()
        {
            IPopupCheckListContent? list = _checkList;
            if (list != null && list.KeepOpenAfterSelect) return false;
            Close();
            return true;
        }

        /// <summary>订阅内容的状态变化，转发成 <see cref="ContentChanged"/>。</summary>
        private void SubscribeContent(IPopupContent content)
        {
            UnsubscribeContent();
            var list = content as IPopupCheckListContent;
            if (list != null)
            {
                list.StateChanged += OnContentStateChanged;
                _checkList = list;
            }

            // 就地可变的内容（日历翻月）走另一条契约：它不是复选列表，
            // 没有勾选态，只是"显示哪一月"变了，同样要宿主重画。
            var mutable = content as IPopupMutableContent;
            if (mutable != null)
            {
                mutable.Changed += OnContentStateChanged;
                _mutable = mutable;
            }
        }

        /// <summary>退订上一个内容。</summary>
        private void UnsubscribeContent()
        {
            IPopupCheckListContent? list = _checkList;
            if (list != null)
            {
                list.StateChanged -= OnContentStateChanged;
                _checkList = null;
            }

            IPopupMutableContent? mutable = _mutable;
            if (mutable != null)
            {
                mutable.Changed -= OnContentStateChanged;
                _mutable = null;
            }
        }

        /// <summary>内容说它变了：转发给宿主。</summary>
        private void OnContentStateChanged()
        {
            Action? handler = ContentChanged;
            if (handler != null) handler();
        }

        /// <summary>点是否落在弹层上（表面坐标）。</summary>
        public bool HitTest(SKPoint point)
        {
            IPopupContent? content = _content;
            if (content == null) return false;
            return content.SurfaceBounds.Contains(point);
        }

        /// <summary>
        /// 点中弹层里的某一项：按 y 偏移算出下标，选中后关闭。
        ///
        /// 例外：复选列表（flags）勾完一位不收层——用户还要接着勾下一位。
        /// </summary>
        public bool SelectAt(SKPoint point)
        {
            IPopupContent? content = _content;
            if (content == null) return false;
            SKRect rect = content.SurfaceBounds;
            if (!rect.Contains(point)) return false;

            // 网格内容（拾色器调色板、日历）：二维命中交给内容按它自己绘制用的同一份几何算，
            // 不走下面"按 y 算行号"那套竖直列表逻辑。点中一格即选中收层（单选语义）。
            var grid = content as IPopupGridContent;
            if (grid != null)
            {
                if (!grid.SelectAtPoint(point)) return false;
                Close();
                return true;
            }

            // 窗口化列表（字体族下拉）：可见窗口里的第 0..N-1 行对应 Items[FirstVisible..]，
            // "按 y 除行高"的全量下标数学会把窗口第 3 行当成 Items[3]。命中映射归内容自己算，
            // 与它绘制用的同一份几何同源；点到窗口外返回 false，弹层不收（与网格同一语义）。
            var windowed = content as IPopupWindowedListContent;
            if (windowed != null)
            {
                if (!windowed.SelectVisibleAt(point)) return false;
                Close();
                return true;
            }

            float itemHeight = content.ItemHeight;
            if (itemHeight <= 0f) return false;
            int index = (int)((point.Y - rect.Top) / itemHeight);
            if (index < 0 || index >= content.Items.Count) return false;

            // 复选列表：切换这一位的勾选态，弹层留着。
            var checkList = content as IPopupCheckListContent;
            if (checkList != null) return checkList.ToggleItem(index);

            if (!content.SelectItem(index)) return false;
            Close();
            return true;
        }

        /// <summary>
        /// 弹层里的滚轮：窗口化列表（字体族下拉）滚动自己的可见窗口时消费返回 true；
        /// 其余内容不认滚轮，返回 false——调用方按既有契约收层（滚轮是三条关闭路径之一）。
        /// 判定收口在管理器：输入处理器与重量层宿主问的是同一个口，
        /// 不会出现轻量层滚了、重量层却关了的两套语义。
        /// </summary>
        public bool WheelScroll(float delta)
        {
            var windowed = _content as IPopupWindowedListContent;
            if (windowed == null) return false;
            return windowed.WheelScroll(delta);
        }

        /// <summary>
        /// 弹层里的按键：内容认 <see cref="IPopupKeyboardContent"/> 时方向键挪键盘高亮、
        /// 回车确认挑中（确认成功即收层，复选保持打开的语义照旧）；内容不认就返回 false，
        /// 按键落回焦点控件——老弹层（flags 复选 / 日历）与"没开层"的既有行为一字不改。
        ///
        /// Escape 不在这里处置：它是三条关闭路径之一，输入处理器在更早的分支收掉。
        /// 到头没动的方向键也算消费——弹层开着时方向键不该漏下去挪网格焦点。
        /// </summary>
        public bool HandleKey(KeyInfo key)
        {
            IPopupContent? content = _content;
            if (content == null) return false;
            var kb = content as IPopupKeyboardContent;
            if (kb == null) return false;

            int count = content.Items.Count;
            switch (key.Action)
            {
                case KeyAction.Up:
                    return kb.Move(-1);
                case KeyAction.Down:
                    return kb.Move(1);
                case KeyAction.Home:
                    return kb.Move(-Math.Max(count, 1));
                case KeyAction.End:
                    return kb.Move(Math.Max(count, 1));
                case KeyAction.PageUp:
                    // 一页 = 当前可见行数：窗口化弹层翻 12 行，普通下拉翻全量。
                    return kb.Move(-Math.Max(DisplayItemCount, 1));
                case KeyAction.PageDown:
                    return kb.Move(Math.Max(DisplayItemCount, 1));
                case KeyAction.Enter:
                    if (!kb.Confirm()) return true;
                    CloseAfterSelect();
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>画轻量层。重量层由宿主在自己的表面上画，内核不画。</summary>
        public void PaintLightweight(SKCanvas canvas, UiTheme theme, UiPaints paints)
        {
            IPopupContent? content = _content;
            if (content == null || _mode != PopupMode.Lightweight) return;
            content.PaintContent(canvas, theme, paints);
        }

        /// <summary>
        /// 逻辑矩形 → 设备矩形。这是内核里唯一一处 DPI 换算，宿主拿到结果直接用，不许再乘。
        /// </summary>
        public static SKRect ScaleToDevice(SKRect rect, float scale)
        {
            return new SKRect(rect.Left * scale, rect.Top * scale, rect.Right * scale, rect.Bottom * scale);
        }
    }
}
