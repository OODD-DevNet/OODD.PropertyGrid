// MAUI 宿主适配的**纯逻辑层**（A 层）。
//
// 这一层是内核契约的实现，不认识任何框架类型：没有 Microsoft.Maui、没有 SkiaSharp.Views.Maui、
// 没有 WinUI、没有 XAML。它只做四件事：
//   1. 把属性网格挂进内核控件树；
//   2. 把宿主交来的归一化输入转发给内核（内核再路由到网格）；
//   3. 把内核的诉求（重绘、光标、弹层、候选窗位置、剪贴板、组合状态）交给宿主；
//   4. 把 MAUI 这条腿上**实测出来**的几条纪律固化成策略（见 MauiImeRelay.cs）。
//
// 坐标口径（与内核基座一致，只在这里出现一次）：
//   - 这里的指针坐标一律是**逻辑坐标**（DIP/pt，96dpi 基准），宿主自己换算好了再送进来；
//   - 这里的 scale 只用于逻辑↔设备换算，绝不用来缩放指针坐标；
//   - 设备像素矩形（脏区、候选窗、弹层）由内核产出，宿主在摆放处除一次 scale。
//
// 无头可测：这一层不建窗口、不碰 MAUI 运行时，所以整条 MAUI 腿的行为判据
// 可以在没有 GUI 的机器上跑完。

using System;
using System.Collections.Generic;
using SkiaSharp;
using OODD.PropertyGrid;
using OODD.PropertyModel;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Editors;
using OODD.Ui.Hosting;
using OODD.Ui.Input;

namespace OODD.Ui.Hosts.Maui
{
    /// <summary>
    /// MAUI 宿主的纯逻辑层：把属性网格接到内核契约上。
    /// 不认识任何框架类型，可被无头自检直接驱动。
    /// 原生路径选择器走异步契约（<see cref="IUiAsyncPathPickerService"/>）：
    /// MAUI 的 <c>FilePicker.PickAsync</c> 只能"发起 + 稍后回调"，这条腿拿不到同步形状。
    /// </summary>
    public sealed class MauiPropertyGridHost : UiHostBase, IUiAsyncPathPickerService
    {
        private readonly PropertyModelSession _session;
        private bool _popupCloseNotified;
        private bool _disposed;

        /// <summary>用被描述的对象构造。</summary>
        /// <param name="model">被描述的对象。</param>
        public MauiPropertyGridHost(object model)
            : this(new PropertyModelSession(model))
        {
        }

        /// <summary>用已有的模型会话构造。</summary>
        /// <param name="session">属性模型会话。</param>
        public MauiPropertyGridHost(PropertyModelSession session)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            Grid = new PropertyGridWidget(_session);
            Root.Root.Add(Grid);
        }

        /// <summary>属性网格本体。</summary>
        public PropertyGridWidget Grid { get; }

        /// <summary>属性模型会话。</summary>
        public PropertyModelSession Session
        {
            get { return _session; }
        }

        // ---------- 宿主事件出口（框架壳订阅）----------

        /// <summary>请求重绘。参数是设备像素脏矩形；全零表示整面重绘。</summary>
        public event Action<SKRectI>? InvalidateRequested;

        /// <summary>请求设置光标。</summary>
        public event Action<UiCursor>? CursorRequested;

        /// <summary>请求打开重量层弹层。参数里的矩形是设备像素。</summary>
        public event Action<PopupRequest>? PopupRequested;

        /// <summary>输入法候选窗该出现在哪。矩形是设备像素。</summary>
        public event Action<SKRect>? CaretRectRequested;

        /// <summary>组合状态变化。参数为 true 表示进入组合态。</summary>
        public event Action<bool>? CompositionStateChanged;

        /// <summary>弹层已收起。宿主在这里关掉二级窗口。</summary>
        public event Action? PopupClosed;

        /// <summary>
        /// 弹层收起后必须把焦点还给主窗的输入法代理。
        /// 二级窗口激活会夺走主窗口代理的输入法焦点，不还回去的话接着打的字进不来。
        /// </summary>
        public event Action? FocusRestoreRequested;

        /// <summary>读剪贴板。宿主提供同步读法（MAUI 只有异步 API，宿主自己弥合）。</summary>
        public Func<string>? ClipboardGet { get; set; }

        /// <summary>写剪贴板。</summary>
        public event Action<string>? ClipboardSet;

        // ---------- 原生路径选择器（异步契约）----------
        // 本层编在 netstandard2.0，`Microsoft.Maui.Storage` 那几个类型在这里根本写不出来
        // （编译器强制，不是约定），所以这里只挂一个异步委托：真正的 FilePicker / 平台目录选择器
        // 留在壳层（net8.0-windows10.0.19041）里 new。
        // 形状照同步那三条腿的 PathPickerHandler 五行样板，只把结果出口从返回值换成回调。

        /// <summary>
        /// 选择器的真正发起函数，由框架壳层注入。
        /// 返回 true = 已发起，结果稍后经 <c>callback</c> 交出（恰好一次，null / 空串 = 取消）；
        /// 返回 false = 连发起都失败，此时不得调用 callback。
        /// </summary>
        public Func<UiPathPickerRequest, Action<string?>, bool>? PathPickerHandler { get; set; }

        /// <summary>
        /// 把回调投递回发起它的那个线程（UI 线程）的钩子，由壳层注入。
        /// 壳层给的是 <c>MainThread.BeginInvokeOnMainThread</c>（实测这个名字在 8.0.82 上存在，
        /// 命名空间是 <c>Microsoft.Maui.ApplicationModel</c>，不是 <c>Microsoft.Maui.Dispatching</c>），
        /// 投不进去（拿不到分发器）时返回 false 而不是把异常顶出来。
        ///
        /// 为什么留成可注入：这一层不认识 MAUI，投递动作必须在外面发生；
        /// 无头自检正是靠它把"回调落回发起线程"这条判据变成可数的东西——
        /// 测试给一个"只入队、不执行"的假钩子，就能把"当场给结果"与"编辑器收到结果"
        /// 拆成两件事断言：钩子排队期间模型一个字都不动，排空队列之后才写回、才领那一帧重绘。
        /// 钩子返回 false 或干脆为 null 时本层就地执行——"返回 true ⇒ 恰好一次"比"线程亲和"更硬，
        /// 这两种落法各有一条断言钉着。
        /// </summary>
        public Func<Action, bool>? PathPickerThreadPost { get; set; }

        /// <summary>壳层没注入处理函数时明确报「不能挑」，PathEditor 因此不画按钮。</summary>
        public bool CanPick
        {
            get { return PathPickerHandler != null; }
        }

        /// <summary>
        /// 发起一次异步选择。契约逐条见 <see cref="IUiAsyncPathPickerService.BeginPick"/>。
        /// </summary>
        /// <param name="request">请求。</param>
        /// <param name="callback">结果出口。</param>
        /// <returns>是否成功发起。</returns>
        public bool BeginPick(UiPathPickerRequest request, Action<string?> callback)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            if (callback == null) throw new ArgumentNullException(nameof(callback));

            Func<UiPathPickerRequest, Action<string?>, bool>? handler = PathPickerHandler;
            if (handler == null)
            {
                // 没有壳层：什么都不做，一个回调都不许碰（契约：发起失败 ⇒ 不得调用 callback）。
                return false;
            }

            var box = new Delivery(callback, PathPickerThreadPost);
            bool started;
            try
            {
                started = handler(request, box.Deliver);
            }
            catch
            {
                // 委托在发起阶段就炸 = 发起失败。既然没有发起成功，就不该有任何回调落地；
                // 发起期间委托已经同步递回的结果此刻还压在盒子里（见 Delivery 的寄存机制），
                // 没 Arm 就永远不会兑现——"false ⇒ 不调 callback"这条判据对"发起即回调"的后端也成立。
                // 这里也不补投一个 null——那会把这条判据变成假话。
                return false;
            }

            if (started) box.Arm();
            return started;
        }

        /// <summary>
        /// 一次发起对应一个"只能兑现一次"的投递盒。
        ///
        /// 为什么要这一层：平台后端的续体有重复投递的可能（表现是"同一路径写两遍、撤销栈多一笔"），
        /// 内核 <c>PathEditor</c> 那边已经有一道 <c>_pickPending</c> 闸门，两道闸门各挡一类：
        /// 内核挡"同一个编辑器的重入"，这里挡"同一个发起被投了两遍"。
        /// 只在宿主这一侧断言"回调恰好一次"才谈得上契约，不必依赖编辑器。
        ///
        /// 寄存（stage）而不是当场兑现的理由：契约里"返回 false ⇒ 不得调用 callback"是硬的，
        /// 而有的后端是"发起即同步回调"（PathEditor 的注释记过这一形）。若委托先递结果再报失败
        /// （或递完就抛），当场兑现会让 BeginPick 明明返回 false、callback 却已经响过——判据成空话。
        /// 所以发起期间递回的结果先进盒子寄存，只有 BeginPick 确认发起成功（<see cref="Arm"/>）
        /// 才真正投递；没确认就永远不兑现，一次都不。Arm 之后到达的续体走正常投递路径。
        /// 加锁是因为发起线程与平台续体线程天然不同步（无头测试里同线程，真机上是两个），
        /// 寄存/武装的交接不能靠运气。
        /// </summary>
        private sealed class Delivery
        {
            private readonly object _gate = new object();
            private Action<string?>? _callback;
            private readonly Func<Action, bool>? _post;
            private bool _armed;
            private bool _staged;
            private string? _stagedPath;

            internal Delivery(Action<string?> callback, Func<Action, bool>? post)
            {
                _callback = callback;
                _post = post;
            }

            /// <summary>确认发起成功：寄存的结果此刻兑现，之后的续体走正常投递。</summary>
            internal void Arm()
            {
                lock (_gate)
                {
                    _armed = true;
                    if (_staged)
                    {
                        _staged = false;
                        Commit(_stagedPath);
                    }
                }
            }

            /// <summary>兑现结果。第二次及以后的调用被丢掉（寄存期间也是：只有第一条被留下）。</summary>
            /// <param name="path">选中的路径；null / 空串表示取消。</param>
            internal void Deliver(string? path)
            {
                lock (_gate)
                {
                    if (!_armed)
                    {
                        if (!_staged)
                        {
                            _staged = true;
                            _stagedPath = path;
                        }
                        return;
                    }

                    Commit(path);
                }
            }

            /// <summary>真正的一次性投递。必须在持锁状态下调。</summary>
            /// <param name="path">选中的路径。</param>
            private void Commit(string? path)
            {
                Action<string?>? target = System.Threading.Interlocked.Exchange(ref _callback, null);
                if (target == null) return;

                Action work = () => target(path);

                Func<Action, bool>? post = _post;
                if (post != null && post(work)) return;

                // 钩子为 null（无头环境：发起线程就是当前线程）或钩子说"投不进去"（调度器已关）：
                // 就地执行。这里选"宁可冒一次线程亲和的风险"而不是"干脆不兑现"，
                // 因为返回 true 之后契约就只剩"恰好一次"这一条硬的承诺，
                // 而投不进去的当下已经没有别的出口能把这次发起结掉。
                work();
            }
        }

        // ---------- 渲染 ----------

        /// <summary>
        /// 渲染一帧。宿主在自己的绘制回调里调它。
        /// </summary>
        /// <param name="canvas">本帧画布（设备像素）。</param>
        /// <param name="deviceWidth">表面设备像素宽。</param>
        /// <param name="deviceHeight">表面设备像素高。</param>
        /// <param name="scale">设备像素 / 逻辑单位。</param>
        public void RenderTo(SKCanvas canvas, int deviceWidth, int deviceHeight, float scale)
        {
            if (canvas == null) throw new ArgumentNullException(nameof(canvas));
            RenderFrame(canvas, new SKSizeI(deviceWidth, deviceHeight), scale);

            // 渲染之后行才物化出来，锚点（OwnerCellIndex）这时候补才补得准。
            SyncCellAnchors();
        }

        // ---------- 输入（坐标一律逻辑单位）----------

        /// <summary>指针按下。</summary>
        /// <param name="x">逻辑坐标 x。</param>
        /// <param name="y">逻辑坐标 y。</param>
        /// <param name="button">按键。</param>
        public void PointerDown(float x, float y, PointerButton button)
        {
            // 点击之前先把锚点补齐：下拉弹层要靠 OwnerCellIndex 指回格子，
            // 而锚点是上一次物化时写进编辑器的（见 SyncCellAnchors 的注释）。
            SyncCellAnchors();
            Root.OnPointerDown(new PointerPoint(x, y, 96d * ScaleFactor, button));
        }

        /// <summary>指针移动。</summary>
        /// <param name="x">逻辑坐标 x。</param>
        /// <param name="y">逻辑坐标 y。</param>
        public void PointerMove(float x, float y)
        {
            Root.OnPointerMove(new PointerPoint(x, y, 96d * ScaleFactor, PointerButton.None));
        }

        /// <summary>指针抬起。</summary>
        /// <param name="x">逻辑坐标 x。</param>
        /// <param name="y">逻辑坐标 y。</param>
        public void PointerUp(float x, float y)
        {
            Root.OnPointerUp(new PointerPoint(x, y, 96d * ScaleFactor, PointerButton.None));
        }

        /// <summary>滚轮。</summary>
        /// <param name="x">逻辑坐标 x。</param>
        /// <param name="y">逻辑坐标 y。</param>
        /// <param name="delta">滚动量，正值向上。</param>
        public void Wheel(float x, float y, float delta)
        {
            Root.OnPointerWheel(new PointerPoint(x, y, 96d * ScaleFactor, PointerButton.None), delta);
        }

        // KeyDown / KeyUp 由基座 UiHostBase 直接提供（它转给 Root.OnKeyDown / Root.OnKeyUp），
        // 签名与语义都正好是契约要的那两个，这里不重复声明——重复声明只会多出 CS0108。

        // ---------- 输入法 ----------

        /// <summary>直接落盘的正文（英文、数字、符号；不经输入法组合）。</summary>
        /// <param name="text">正文。</param>
        public void ImeText(string text)
        {
            ReportTextInput(text);
        }

        /// <summary>组合串变化（拼音未上屏）。</summary>
        /// <param name="composing">组合串。</param>
        /// <param name="caretOffset">组合串内的插入符位置。</param>
        public void ImeComposition(string composing, int caretOffset)
        {
            bool was = IsComposing;
            ReportComposition(composing ?? string.Empty, caretOffset);
            if (was != IsComposing) CompositionStateChanged?.Invoke(IsComposing);
        }

        /// <summary>组合提交（上屏）。</summary>
        /// <param name="text">上屏文本。</param>
        public void ImeCommit(string text)
        {
            bool was = IsComposing;
            ReportCompositionCompleted(text ?? string.Empty);
            if (was != IsComposing) CompositionStateChanged?.Invoke(IsComposing);
        }

        // ---------- 焦点 ----------

        /// <summary>把内核焦点交给属性网格。</summary>
        public void FocusGrid()
        {
            Root.SetFocus(Grid);
        }

        /// <summary>把内核焦点从属性网格上拿走（未决编辑会在这里提交）。</summary>
        public void BlurGrid()
        {
            Root.SetFocus(null);
        }

        // ---------- 剪贴板快捷键 ----------
        //
        // 键位"动作"放在这一层，键位"识别"放在壳层（MauiImeProxy 的 VirtualKey 翻译表）：
        // 内核的归一化输入（OODD.Ui.Input.KeyInfo）刻意不承载字母键，所以"按住 Ctrl 再按 C"
        // 在这一层只能是下面这三档；"这一档该调哪个网格 API"是网格的语义
        // （U7：网格才是 IUiClipboard 的消费者，宿主腿不再各写一份取值/写回逻辑）。
        // 另外 `Windows.System.VirtualKey` 在本层编不出来（netstandard2.0，编译器强制），
        // 所以翻译表留在壳层，判据留在这里——无头自检正是从这一档入口打进去的。

        /// <summary>
        /// 派发一档剪贴板快捷键，动作直接落在网格 API 上。
        /// </summary>
        /// <param name="key">归一化后的剪贴板键位。</param>
        /// <returns>
        /// 网格是否真的消费了这次按键。没有选中行、选中了分组标题、拿不到剪贴板、文本为空
        /// 都返回 false——与 <see cref="PropertyGridWidget.CopySelection"/> 同口径。
        /// </returns>
        public bool TryHandleClipboardKey(MauiClipboardKey key)
        {
            switch (key)
            {
                case MauiClipboardKey.Copy: return Grid.CopySelection();
                case MauiClipboardKey.Cut: return Grid.CutSelection();
                case MauiClipboardKey.Paste: return Grid.PasteFromClipboard();
                default: return false;     // None：不是剪贴板键，交回调用方继续走常规键位
            }
        }

        // ---------- 弹层 ----------

        /// <summary>
        /// 请求宿主打开重量层弹层。返回 true 表示宿主接下了这次请求，
        /// false 表示没有宿主愿意开（内核会降级到轻量层）。
        /// </summary>
        /// <param name="request">弹层请求。</param>
        /// <returns>宿主是否接下。</returns>
        public bool TryOpenPopup(PopupRequest request)
        {
            _popupCloseNotified = false;
            Action<PopupRequest>? handler = PopupRequested;
            if (handler == null) return false;
            handler(request);
            return true;
        }

        /// <summary>关闭弹层，并通知宿主收起重量层、把焦点还给主窗代理。</summary>
        public void ClosePopup()
        {
            Events.Popups.Close();
            NotifyPopupClosed();
        }

        // ---------- 锚点 ----------

        /// <summary>
        /// 把每一行下拉编辑器的锚点下标补成它自己的行号。
        ///
        /// 为什么适配层要补：弹层契约里的 <see cref="PopupRequest.OwnerCellIndex"/> 是
        /// "用户选的那一项要写回哪一格"，宿主靠它把选择结果送回正确的格子。
        /// 内核的 <c>DropdownEditor.OwnerCellIndex</c> 默认是 -1，
        /// 而 <c>PropertyGridWidget</c> 建编辑器时并没有写这个值——
        /// 这一条是内核的缺口，适配层在这里补上，行为与内核自己写是同一件事。
        /// </summary>
        public void SyncCellAnchors()
        {
            IReadOnlyList<PropertyRow> rows = Grid.Rows;
            for (int i = 0; i < rows.Count; i++)
            {
                PropertyGridRowWidget? widget = Grid.RowWidgetAt(i);
                if (widget == null) continue;
                var hosting = widget.Editor as IPopupHostingEditor;
                if (hosting == null) continue;
                if (hosting.OwnerCellIndex != widget.RowIndex) hosting.OwnerCellIndex = widget.RowIndex;
            }
        }

        // ---------- 基座钩子 ----------

        /// <inheritdoc />
        protected override void OnInvalidate(SKRectI dirtyPixelRect)
        {
            InvalidateRequested?.Invoke(dirtyPixelRect);
        }

        /// <inheritdoc />
        protected override void OnSetCursor(UiCursor cursor)
        {
            CursorRequested?.Invoke(cursor);
        }

        /// <summary>MAUI 能开二级顶层窗口，所以重量层是支持的。</summary>
        protected override bool SupportsHeavyPopup
        {
            get { return true; }
        }

        /// <inheritdoc />
        protected override bool OnShowPopup(PopupRequest request)
        {
            return TryOpenPopup(request);
        }

        /// <inheritdoc />
        protected override void OnHidePopup()
        {
            NotifyPopupClosed();
        }

        /// <inheritdoc />
        protected override void OnStartComposition()
        {
        }

        /// <inheritdoc />
        protected override void OnUpdateComposition(string composing, int caretOffset)
        {
        }

        /// <inheritdoc />
        protected override void OnEndComposition(string? committedText)
        {
        }

        /// <inheritdoc />
        protected override void OnCaretDeviceRect(SKRect deviceRect)
        {
            CaretRectRequested?.Invoke(deviceRect);
        }

        /// <inheritdoc />
        protected override string OnClipboardGet()
        {
            Func<string>? getter = ClipboardGet;
            if (getter == null) return string.Empty;
            return getter() ?? string.Empty;
        }

        /// <inheritdoc />
        protected override void OnClipboardSet(string text)
        {
            Action<string>? setter = ClipboardSet;
            if (setter == null) return;
            setter(text);
        }

        private void NotifyPopupClosed()
        {
            if (_popupCloseNotified) return;
            _popupCloseNotified = true;
            PopupClosed?.Invoke();
            FocusRestoreRequested?.Invoke();
        }

        /// <summary>释放网格与内核持有的原生资源。</summary>
        public new void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Grid.Dispose();
            base.Dispose();
        }
    }

    /// <summary>
    /// 剪贴板快捷键的归一化形状。**没有框架类型**：壳层把平台的 <c>VirtualKey</c> 翻译成这三档，
    /// 这一层只认得档位，不认得按键码（见 <see cref="MauiPropertyGridHost.TryHandleClipboardKey"/>）。
    /// </summary>
    public enum MauiClipboardKey
    {
        /// <summary>不是剪贴板键。</summary>
        None = 0,

        /// <summary>复制（Ctrl+C）。</summary>
        Copy,

        /// <summary>剪切（Ctrl+X）。</summary>
        Cut,

        /// <summary>粘贴（Ctrl+V）。</summary>
        Paste,
    }
}
