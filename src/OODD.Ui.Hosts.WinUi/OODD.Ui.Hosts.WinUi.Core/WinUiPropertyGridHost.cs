// WinUI 3 宿主适配 · **纯逻辑层**（A 层）。
//
// 这一层里**不得出现任何框架类型**（Microsoft.UI.Xaml / Windows.ApplicationModel /
// SkiaSharp.Views.Windows 一律不许出现）。它只认识内核（OODD.Ui）、
// 属性网格本体（OODD.PropertyGrid）与 SkiaSharp。
// 于是这一层的 100% 行为可以在"没有窗口、没有 WinUI 运行时"的情况下被测到——
// 见 tests/OODD.Ui.Hosts.WinUi.Tests。
//
// 分层理由（能被测试看见的那条分界线）：
//   A 层 = 本文件 + WinUiHostGeometry.cs + WinUiKeyMap.cs + WinUiImeBridgePolicy.cs
//          + WinUiClipboardCache.cs + WinUiImePlacement.cs + WinUiPopupContracts.cs
//          + WinUiPopupLayerLogic.cs + WinUiPathPickerLogic.cs：**没有框架类型**。
//   B 层 = WinUiPropertyGridControl / WinUiPopupLayer：WinUI 控件与顶层窗，薄薄一层，只做翻译。
//   分界线由**程序集**划出来：A 层在 OODD.Ui.Hosts.WinUi.Core（netstandard2.0）里，
//   那个程序集的引用表里没有任何 WinUI/WPF 程序集——这条由无头测试断言
//   （tests/OODD.Ui.Hosts.WinUi.Tests/BoundaryTests.cs）。
//
// 坐标口径（全工程只在这一层出现一次换算）：
//   * 内核一律用逻辑单位（96dpi 基准）绘制；
//   * SKXamlCanvas 在 IgnorePixelScaling=false 时交给我们的是**设备像素**的表面，
//     所以宿主把画布交给基座时**没有**预乘缩放，基座替它乘一次
//     （CanvasPreScaled 恒为 false）；
//   * 宿主给的指针坐标是逻辑坐标（DIP/pt），这里不再换算、不再除 scale；
//   * 设备像素矩形（脏区、IME 候选窗、弹层位置）由内核产出，
//     宿主摆放时**只在摆放那一处**除一次 scale（见 WinUiImePlacement.cs 与 B 层）。
//
// IME / 插入符的**生产者只有一个：内核**。
//   src/OODD.Ui/Input/UiEventHandler.cs 的 PushCaretToDevice()（第 331 行起）在
//   每次指针按下、按键被编辑器消费、正文输入、组合变化、组合提交之后，把焦点控件的
//   IUiCaretRectProvider.CaretLogicalRect 逐层套视口、乘一次 ScaleFactor，
//   再经 UiHostBase.SetCaretDeviceRect → 本类的 OnCaretDeviceRect 交下来。
//   所以本类**只是消费者**：把那个矩形缓存一份（CaretDeviceRect）并广播给框架壳。
//   本腿曾经在这里自己按编辑器几何反推一个矩形（ComputeCaretDeviceRect），
//   那是第二套真相：内核的行高、视口、缩放口径一变，宿主那份就漂，
//   而漂出来的表现是"候选窗压住正在打字的那一格"。已删。
//
// 内核确实欠着一条（写在这里，不在宿主侧造第二套）：
//   PushCaretToDevice() 在 CaretLogicalRect.Height <= 0 时**直接 return**
//   （UiEventHandler.cs:338），也就是"这一格没有插入符"这件事内核从不广播。
//   表现：焦点离开编辑格之后，宿主缓存的还是**上一格**的插入符矩形。
//   本腿不伪造一个空矩形去顶替——伪造的那一次广播没有生产者，正是"通知两次"的来源。
//   框架壳只在"正在组合"时才用这份矩形摆候选窗（B 层 OnCompositionStateChanged），
//   没有组合串时旧矩形摆出去也没人看得见，所以这一条不影响正确性，只影响口径整洁。
//
// 本文件在 netstandard2.0 的 API 面上编写：不用 record / init / 范围运算符 /
// Span / HashCode / Math.Clamp / string.Contains(char) / Dictionary.TryAdd /
// Enumerable.ToHashSet / StringBuilder.AppendJoin / System.Text.Json / IAsyncEnumerable。

using System;
using SkiaSharp;
using OODD.PropertyGrid;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Hosting;
using OODD.Ui.Editors;
using OODD.Ui.Input;
using OODD.Ui.Layer;

namespace OODD.Ui.Hosts.WinUi
{
    /// <summary>
    /// WinUI 宿主适配的纯逻辑层：把属性网格接到自绘内核上，并把内核的事件翻译成宿主出口。
    /// </summary>
    /// <remarks>
    /// <para>用法（框架壳那一侧）：</para>
    /// <code>
    /// var host = new WinUiPropertyGridHost(new PropertyGridWidget(root));
    /// host.InvalidateRequested += rect => canvas.Invalidate();
    /// host.HeavyPopupProvider  = popup.TryShowPopup;   // 真正开窗的那一步
    /// host.PopupClosedRequested = () => popup.CloseLayer();
    /// host.PathPickerHandler   = BeginPathPick;        // 真正弹原生选择器的那一步（B 层）
    /// host.PathPickerThreadPost = EnqueueOnUiThread;   // 回调投回发起线程
    /// ...
    /// </code>
    /// <para>
    /// 本类型不引用任何 WinUI 类型，因此可以在没有 WinUI 运行时的进程里被完整地测。
    /// </para>
    /// </remarks>
    public sealed class WinUiPropertyGridHost : UiHostBase, IUiAsyncPathPickerService
    {
        private readonly PropertyGridWidget _grid;
        private readonly WinUiImeBridgePolicy _imePolicy = new WinUiImeBridgePolicy();
        private bool _attached;

        /// <summary>
        /// 构造宿主并把网格挂进内核根对象。
        /// </summary>
        /// <param name="grid">被承载的属性网格。宿主取得它的所有权（挂进自己的根对象）。</param>
        public WinUiPropertyGridHost(PropertyGridWidget grid)
        {
            _grid = grid ?? throw new ArgumentNullException(nameof(grid));

            Root.Root.Add(_grid);
            _attached = true;

            // 控件级的重绘请求也走同一条宿主出口（设备像素脏区）。
            // 基座没有替我们接这条线，接上它，脏区就只有一个来源。
            Root.RenderRequested = OnRenderRequested;
        }

        /// <summary>
        /// 构造宿主，并用被描述的对象自建一个属性网格。
        /// </summary>
        /// <param name="root">被描述的根对象。</param>
        public WinUiPropertyGridHost(object root)
            : this(new PropertyGridWidget(root))
        {
        }

        /// <summary>被承载的属性网格。</summary>
        public PropertyGridWidget Grid
        {
            get { return _grid; }
        }

        /// <summary>
        /// 输入法代理的投递策略（代理只读与"只投递一次"的互斥）。
        /// </summary>
        /// <remarks>
        /// 框架壳按它决定隐藏代理要不要置为只读；无头测试按它断言
        /// "同一个字符只投递一次"。它的组合态由 <see cref="UiHostBase.IsComposing"/>
        /// （基座那一侧的唯一真相）回填，不在这里另记一份。
        /// </remarks>
        public WinUiImeBridgePolicy ImePolicy
        {
            get { return _imePolicy; }
        }

        /// <summary>
        /// 宿主的画布是否已经把缩放预乘进 CTM。
        /// </summary>
        /// <remarks>
        /// <para>
        /// WinUI 这条腿恒为 <c>false</c>：SKXamlCanvas 在 <c>IgnorePixelScaling=false</c> 时
        /// 交给我们的是**设备像素**的 SKSurface，缩放由基座在 <c>RenderFrame</c> 里乘一次
        /// （<c>canvas.Scale(ScaleFactor)</c>）。
        /// </para>
        /// <para>
        /// 基座的 <see cref="UiHostBase.CanvasPreScaled"/> 是 protected virtual，
        /// C# 不允许重写时放宽访问修饰符（CS0507），所以这里保留 protected，
        /// 另外开一个**公开只读**的 <see cref="IsCanvasPreScaled"/> 给无头测试断言——
        /// "内核有没有再乘一次 scale"正是这条腿最容易翻车的地方，必须能被直接断言。
        /// </para>
        /// </remarks>
        protected override bool CanvasPreScaled
        {
            get { return false; }
        }

        /// <summary>
        /// 画布是否已被宿主预乘缩放。本腿恒为 false（见 <see cref="CanvasPreScaled"/>）。
        /// </summary>
        public bool IsCanvasPreScaled
        {
            get { return CanvasPreScaled; }
        }

        // ---------------------------------------------------------------- 渲染

        /// <summary>
        /// 渲染一帧。宿主在自己的绘制回调里调它。
        /// </summary>
        /// <param name="canvas">本帧画布（设备像素）。</param>
        /// <param name="deviceWidth">表面设备像素宽。</param>
        /// <param name="deviceHeight">表面设备像素高。</param>
        /// <param name="scale">设备像素 / 逻辑单位。</param>
        /// <remarks>
        /// 画布的 CTM 里**没有**预乘缩放（见 <see cref="CanvasPreScaled"/>），
        /// 基座会在渲染前乘一次 scale——全工程只有这一处乘。
        /// 渲染完顺手把下拉编辑器的锚点下标刷一遍（<see cref="SyncPopupAnchors"/>）。
        /// 插入符矩形不在这里算：那是内核的产物（见文件头）。
        /// </remarks>
        public void RenderTo(SKCanvas canvas, int deviceWidth, int deviceHeight, float scale)
        {
            if (canvas == null) throw new ArgumentNullException(nameof(canvas));
            RenderFrame(canvas, new SKSizeI(deviceWidth, deviceHeight), scale);
            SyncPopupAnchors();
        }

        /// <summary>
        /// 把网格从内核树里摘下来：宿主不再绘制它，也不再命中它。
        /// </summary>
        /// <remarks>
        /// 用途有两个：
        ///   1. 宿主要换一张网格时（先摘旧的，再挂新的）；
        ///   2. 无头自检的负对照——"把绘制关掉"必须真的什么都不画，
        ///      这样"这块地方没有墨"的断言才有区分度
        ///      （只调一次 RenderTo 但不挂网格，内核仍会把画布刷成面板底色，
        ///        底色是 250,250,250，落在"任一通道 ≤ 247"的墨判据之外）。
        /// </remarks>
        public void DetachGrid()
        {
            if (!_attached) return;
            _attached = false;
            Root.Root.Remove(_grid);
        }

        /// <summary>把网格挂回内核树（<see cref="DetachGrid"/> 的逆操作）。</summary>
        public void AttachGrid()
        {
            if (_attached) return;
            _attached = true;
            Root.Root.Add(_grid);
        }

        /// <summary>网格当前是否挂在内核树里。</summary>
        public bool IsGridAttached
        {
            get { return _attached; }
        }

        // ---------------------------------------------------------------- 指针

        /// <summary>
        /// 指针按下。坐标必须是逻辑坐标（DIP/pt），这里不再换算。
        /// </summary>
        /// <param name="x">逻辑 x。</param>
        /// <param name="y">逻辑 y。</param>
        /// <param name="button">按键。</param>
        public void PointerDown(float x, float y, PointerButton button)
        {
            SyncPopupAnchors();
            Root.OnPointerDown(new PointerPoint(x, y, Dpi, button));
        }

        /// <summary>指针移动。坐标必须是逻辑坐标。</summary>
        /// <param name="x">逻辑 x。</param>
        /// <param name="y">逻辑 y。</param>
        public void PointerMove(float x, float y)
        {
            Root.OnPointerMove(new PointerPoint(x, y, Dpi, PointerButton.None));
        }

        /// <summary>指针抬起。坐标必须是逻辑坐标。</summary>
        /// <param name="x">逻辑 x。</param>
        /// <param name="y">逻辑 y。</param>
        public void PointerUp(float x, float y)
        {
            Root.OnPointerUp(new PointerPoint(x, y, Dpi, PointerButton.None));
        }

        /// <summary>滚轮。delta 为正表示向上滚。</summary>
        /// <param name="x">逻辑 x。</param>
        /// <param name="y">逻辑 y。</param>
        /// <param name="delta">滚动量。</param>
        public void Wheel(float x, float y, float delta)
        {
            Root.OnPointerWheel(new PointerPoint(x, y, Dpi, PointerButton.None), delta);
        }

        // ---------------------------------------------------------------- 键盘

        /// <summary>按键按下。</summary>
        /// <param name="key">按键。</param>
        /// <remarks>
        /// 基座已经有一个同名同签名的 <c>KeyDown(KeyInfo)</c>（它转手调 <c>Root.OnKeyDown</c>）。
        /// C# 里这是"隐藏"而不是"重写"，所以必须写 <c>new</c>（否则 CS0108）——
        /// 本腿把这一层显式写出来，是为了宿主侧的入口清单完整可读；
        /// 两者行为一致（都是转给内核），不存在语义分叉。
        /// </remarks>
        public new void KeyDown(KeyInfo key)
        {
            Root.OnKeyDown(key);
        }

        /// <summary>按键抬起。</summary>
        /// <param name="key">按键。</param>
        /// <remarks>同 <see cref="KeyDown"/>：基座已有同名成员，这里显式隐藏（CS0108 需要 new）。</remarks>
        public new void KeyUp(KeyInfo key)
        {
            Root.OnKeyUp(key);
        }

        // ---------------------------------------------------------------- 输入法

        /// <summary>直接输入的正文（不经输入法组合：英文、数字、符号）。</summary>
        /// <param name="text">正文。</param>
        /// <remarks>
        /// <para>
        /// 这一路**不进入组合态**：组合态只由 <see cref="ImeComposition"/> 打开、
        /// 由 <see cref="ImeCommit"/> 关闭。宿主在"桥关断"的负对照下走的就是这一路。
        /// </para>
        /// <para>
        /// 投递走 <see cref="WinUiImeBridgePolicy"/>：代理只读时这条被拒掉
        /// （代理只读时它本就不该产生文本；真出现了就是重复投递）。
        /// </para>
        /// </remarks>
        public void ImeText(string text)
        {
            if (!_imePolicy.TryDeliverProxyText(text)) return;
            ReportTextInput(text);
        }

        /// <summary>
        /// 键盘还原出来的字符（桥关断时唯一能产出 ASCII 的路）。
        /// </summary>
        /// <param name="text">还原出来的字符。</param>
        /// <remarks>
        /// 与 <see cref="ImeText"/> 互斥：桥开着的时候这条被拒掉，
        /// 同一个字符就不会被投两遍（"关掉桥不影响 ASCII 输入"这条断言要的是 "a" 不是 "aa"）。
        /// </remarks>
        public void ImeKeyText(string text)
        {
            if (!_imePolicy.TryDeliverKeyText(text)) return;
            ReportTextInput(text);
        }

        /// <summary>组合串变化（拼音未上屏）。</summary>
        /// <param name="composing">组合串。</param>
        /// <param name="caretOffset">组合串内的插入符位置。</param>
        /// <remarks>
        /// 这里**只投递，不广播**：组合态的对外广播由基座的那三个钩子做
        /// （<see cref="OnStartComposition"/> / <see cref="OnUpdateComposition"/> /
        /// <see cref="OnEndComposition"/>，它们是 UiEventHandler 走到内核组合路径时
        /// 必然回调的）。本类再 Invoke 一次就是同一个事件通知两遍宿主——
        /// 症状是候选窗每按一键重建一次，字还没选完就跳回第一个候选。
        /// </remarks>
        public void ImeComposition(string composing, int caretOffset)
        {
            ReportComposition(composing, caretOffset);
            _imePolicy.SetComposing(IsComposing);
        }

        /// <summary>组合提交（输入法上屏）。</summary>
        /// <param name="text">上屏文本。</param>
        /// <remarks>
        /// 与 <see cref="ImeComposition"/> 同一条纪律：提交后的"组合结束"由基座的
        /// <see cref="OnEndComposition"/> 广播一次，这里不再自己补一次。
        /// </remarks>
        public void ImeCommit(string text)
        {
            ReportCompositionCompleted(text);
            _imePolicy.SetComposing(IsComposing);
        }

        // ---------------------------------------------------------------- 焦点

        /// <summary>把焦点交给网格。</summary>
        public void FocusGrid()
        {
            Root.SetFocus(_grid);
        }

        /// <summary>把焦点从网格上拿走（并结掉未决的编辑）。</summary>
        /// <remarks>
        /// 这里**不**广播"插入符没了"：那个矩形是内核的产物，内核在没有插入符时
        /// 根本不发（见文件头那条内核缺口），宿主凭空造一个空矩形就是第二个生产者。
        /// 缓存的旧矩形由框架壳只在"正在组合"时取用，因此不会摆错地方。
        /// </remarks>
        public void BlurGrid()
        {
            Root.SetFocus(null);
        }

        // ---------------------------------------------------------------- 弹层

        /// <summary>
        /// 重量层弹层的实现。返回 true 表示真的开出了一块独立表面，
        /// false 表示宿主开不了（内核自动降级到轻量层，轻量层会被父容器裁切）。
        /// 本腿的接线在 <see cref="WinUiPopupLayerLogic"/> 的构造函数里，
        /// 没有接上它时 <see cref="TryOpenPopup"/> 返回 false，弹层降级为轻量层。
        /// </summary>
        public Func<PopupRequest, bool>? HeavyPopupProvider { get; set; }

        /// <summary>
        /// 请求宿主开一块独立表面（重量层弹层）。
        /// </summary>
        /// <param name="request">弹层请求。</param>
        /// <returns>宿主是否真的开成了。</returns>
        /// <remarks>
        /// 开不成必须返回 false：基座 <c>TryShowPopup</c> 拿这个值决定要不要降级轻量层，
        /// 一律返回 true 的话内核以为重量层在屏幕上，轻量层就不画了，
        /// 表现是"下拉点开了但哪儿都没有"。
        /// </remarks>
        public bool TryOpenPopup(PopupRequest request)
        {
            Func<PopupRequest, bool>? provider = HeavyPopupProvider;
            if (provider == null) return false;
            return provider(request);
        }

        /// <summary>关闭弹层（内核的弹层状态与宿主的独立表面一起收掉）。</summary>
        public void ClosePopup()
        {
            Events.Popups.Close();
        }

        /// <summary>
        /// 重量层里选中一项之后的收层。
        ///
        /// 与 <see cref="ClosePopup"/> 的区别：内容声明"勾完保持打开"（flags 复选）时，
        /// 这里**不收**，返回 false。收不收由内核决定，宿主不自己判断。
        /// </summary>
        /// <returns>弹层已经收掉时 true；保持打开时 false。</returns>
        public bool ClosePopupAfterSelect()
        {
            return Events.Popups.CloseAfterSelect();
        }

        /// <summary>
        /// 重量层里选中一项。宿主那张列表被点中时走这里，
        /// 写回仍由内核完成（走编辑器的写回事件），宿主不直接改模型。
        /// </summary>
        /// <param name="index">候选项下标。</param>
        /// <returns>是否选上了。</returns>
        public bool SelectPopupItem(int index)
        {
            IPopupContent? content = Events.Popups.Content;
            if (content == null) return false;
            return content.SelectItem(index);
        }

        // ---------------------------------------------------------------- 原生路径选择器（异步契约）

        /// <summary>
        /// 真正的选择器处理函数，由框架壳层注入（A 层编在 netstandard2.0，
        /// <c>Windows.Storage.Pickers</c> 在这个面上根本不存在，所以本层只能持委托）。
        /// 返回 true = 已发起；false = 连发起都失败，此时契约规定**不得**调用回调。
        /// </summary>
        public Func<UiPathPickerRequest, Action<string?>, bool>? PathPickerHandler { get; set; }

        /// <summary>
        /// 把回调投回"发起这次点击的那个线程"的钩子；返回 false 表示投不进去（调度器已关）。
        /// 钩子自己抛异常也算投不进去（见 <see cref="PostToOriginatingThread"/>）。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 为什么"回线程"这件事放在本层而不是交给每条委托自己办：契约里
        /// "回调必须投回发起线程、且恰好一次"是**每条腿都要满足**的不变量，
        /// 交给壳层就是七份各自的理解。本层把回调包一层再交给委托，
        /// 于是这条不变量只有一份实现。
        /// </para>
        /// <para>
        /// 无头测试怎么验到它：钩子是可注入的，测试给一个"只入队不执行"的假钩子，
        /// 就能把"委托当场给了结果"与"编辑器真正收到结果"这两件事拆开断言
        /// ——见 tests/OODD.Ui.Hosts.WinUi.Tests/PathPickerHostTests.cs。
        /// 钩子为 null 时就地同步投递（无头进程里发起与回调本来就在同一个线程）。
        /// </para>
        /// </remarks>
        public Func<Action, bool>? PathPickerThreadPost { get; set; }

        /// <inheritdoc />
        /// <remarks>
        /// <para>
        /// 这里的判据只有"委托在不在"，而契约要求 CanPick 是**活判据**。
        /// 这个分工是 A 层承担不了的那一半：本层看不见窗口，也就判不出
        /// "此刻拿不拿得到 hwnd"。所以真正的活判据落在壳层的委托里
        /// （拿不到句柄 ⇒ <see cref="BeginPick"/> 返回 false ⇒ 不投回调）。
        /// </para>
        /// <para>
        /// 为什么不在这里加一个"能不能拿到窗口"的回调来把判据做活：
        /// PathEditor 每帧都要问 HasButton，多一次跨层询问就是每帧一次的窗口探测，
        /// 而它换来的只是"按钮少画一帧"，点击本来就已经是安全的 false。不值得。
        /// </para>
        /// </remarks>
        public bool CanPick
        {
            get { return PathPickerHandler != null; }
        }

        /// <inheritdoc />
        public bool BeginPick(UiPathPickerRequest request, Action<string?> callback)
        {
            Func<UiPathPickerRequest, Action<string?>, bool>? handler = PathPickerHandler;

            // 委托不在 = 这条腿压根没接线；回调不在 = 结果无处可去。两种都是"发起失败"。
            if (handler == null) return false;
            if (callback == null) return false;

            // 包一层：壳层那边尽管从续体里调，回到发起线程这件事由本层保证。
            //
            // 这里**不**补重绘。上一版在本层 `callback(result)` 之后补过一记 `Root.RequestFrame()`，
            // 依据是当时实测到的"选了文件格子不动"——那确实是真缺陷，但它不是本层的事实：
            // 任何一次值提交都该有一帧，异步回调只是第一个把它暴露出来的调用方
            // （同步腿蹭的是 UiEventHandler 在输入派发尾部顺手那一踢）。
            // 现在这条承诺立在内核唯一的写回出口上（PropertyGridWidget.OnEditorValueChanged），
            // 七条腿共用一份口径；本层再补一记就成了"各腿局部补丁"，还会把内核的回归遮掉。
            Action<string?> posting = result => PostToOriginatingThread(() => callback(result));

            return handler(request, posting);
        }

        /// <summary>
        /// 把一次回调投回发起线程。投不进去（钩子报 false 或钩子自己抛）时就地执行。
        /// </summary>
        /// <param name="work">要投的工作。</param>
        /// <remarks>
        /// "就地执行"不是降级凑合：钩子返回 false 在 WinUI 那边只有一种情况——
        /// DispatcherQueue 已经关了，也就是进程正在退出。此时"宁可丢掉这一次"与
        /// "在非 UI 线程上调它"都换不来比"当场调一次"更多的正确性，而契约要的
        /// 恰好一次至少还能兑现。
        /// <para>
        /// 钩子抛异常按"投不进去"同一档处理，理由是把不变量留在本层：契约里
        /// "恰好一次"是 A 层承诺的，如果钩子的异常形态（返回 false / 抛）能决定
        /// 这次结果是被丢掉还是被执行，那这条承诺就取决于壳层怎么写——而壳层那边
        /// 调用点是 async 续体，抛出去既没人接也可能把回调彻底吞掉。就地执行至少
        /// 不会让"用户明明选了文件、格子却一动不动"这种表现出现。
        /// </para>
        /// </remarks>
        private void PostToOriginatingThread(Action work)
        {
            Func<Action, bool>? post = PathPickerThreadPost;
            if (post == null)
            {
                work();
                return;
            }

            bool posted;
            try
            {
                posted = post(work);
            }
            catch (Exception)
            {
                posted = false;
            }

            if (posted) return;
            work();
        }

        // ---------------------------------------------------------------- 宿主事件出口

        /// <summary>请求重绘。参数是设备像素脏矩形；全零表示整面重绘。</summary>
        public Action<SKRectI>? InvalidateRequested { get; set; }

        /// <summary>宿主设置光标。</summary>
        public Action<UiCursor>? CursorRequested { get; set; }

        /// <summary>内核开了一块独立表面（重量层弹层）——观察用，开窗由 <see cref="HeavyPopupProvider"/> 负责。</summary>
        public Action<PopupRequest>? PopupRequested { get; set; }

        /// <summary>重量层被收掉（内核关闭弹层或宿主自行关闭）。</summary>
        public Action? PopupClosedRequested { get; set; }

        /// <summary>插入符位置（设备像素，内核产出）。宿主摆放 IME 候选窗时**只在这一处**除一次 scale。</summary>
        public Action<SKRect>? CaretRectRequested { get; set; }

        /// <summary>内核最近一次交下来的插入符位置（设备像素）。内核没发过时是空矩形。</summary>
        public SKRect CaretDeviceRect { get; private set; }

        /// <summary>读剪贴板。</summary>
        public Func<string>? ClipboardGet { get; set; }

        /// <summary>写剪贴板。</summary>
        public Action<string>? ClipboardSet { get; set; }

        /// <summary>组合状态变化：true = 进入组合，false = 组合结束。由基座的三个钩子广播，一次不多。</summary>
        public Action<bool>? CompositionStateChanged { get; set; }

        // ---------------------------------------------------------------- 生命周期

        /// <summary>
        /// 释放被承载的属性网格持有的原生资源（行、编辑器、画笔）。
        /// </summary>
        /// <remarks>
        /// 基座的 <see cref="IDisposable.Dispose"/> 只能释放内核根对象（文本引擎、常驻画笔），
        /// 网格自己那份资源要单独放——所以这里给一个具名入口，框架壳的
        /// <c>DisposeHost()</c> 把它和基座的 Dispose 一起调。
        /// </remarks>
        public void DisposeGrid()
        {
            _grid.Dispose();
        }

        // ---------------------------------------------------------------- 基座钩子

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

        /// <inheritdoc />
        protected override bool OnShowPopup(PopupRequest request)
        {
            PopupRequested?.Invoke(request);
            return TryOpenPopup(request);
        }

        /// <inheritdoc />
        protected override void OnHidePopup()
        {
            PopupClosedRequested?.Invoke();
        }

        /// <inheritdoc />
        protected override void OnStartComposition()
        {
            CompositionStateChanged?.Invoke(true);
        }

        /// <inheritdoc />
        protected override void OnUpdateComposition(string composing, int caretOffset)
        {
            CompositionStateChanged?.Invoke(true);
        }

        /// <inheritdoc />
        protected override void OnEndComposition(string? committedText)
        {
            CompositionStateChanged?.Invoke(false);
        }

        /// <inheritdoc />
        protected override void OnCaretDeviceRect(SKRect deviceRect)
        {
            // 唯一的插入符来源：内核的 PushCaretToDevice()（见文件头）。
            CaretDeviceRect = deviceRect;
            CaretRectRequested?.Invoke(deviceRect);
        }

        /// <inheritdoc />
        protected override string OnClipboardGet()
        {
            Func<string>? get = ClipboardGet;
            if (get == null) return string.Empty;
            return get() ?? string.Empty;
        }

        /// <inheritdoc />
        protected override void OnClipboardSet(string text)
        {
            Action<string>? set = ClipboardSet;
            if (set == null) return;
            set(text ?? string.Empty);
        }

        /// <summary>WinUI 有独立的顶层窗口（WinUiPopupLayer），所以支持重量层弹层。</summary>
        protected override bool SupportsHeavyPopup
        {
            get { return true; }
        }

        // ---------------------------------------------------------------- 内部

        /// <summary>控件级的重绘请求（设备像素脏区）。走同一条宿主出口。</summary>
        /// <param name="dirtyPixelRect">设备像素脏矩形。</param>
        private void OnRenderRequested(SKRectI dirtyPixelRect)
        {
            InvalidateRequested?.Invoke(dirtyPixelRect);
        }

        /// <summary>逻辑单位下的 dpi。内核的 PointerPoint.Dpi 只用于"换算只做一次"的自证。</summary>
        private double Dpi
        {
            get { return 96d * (ScaleFactor > 0f ? ScaleFactor : 1f); }
        }

        /// <summary>
        /// 把每一行下拉编辑器的锚点下标刷成行下标。
        ///
        /// 内核的 <c>PopupRequest.OwnerCellIndex</c> 就靠它：
        /// <c>PropertyGridWidget.CreateEditor</c>（src/OODD.PropertyGrid/PropertyGridWidget.cs）
        /// 建下拉编辑器时没有填 <c>DropdownEditor.OwnerCellIndex</c>，默认 -1，
        /// 于是内核发出来的请求里这一项恒为 -1，宿主就不知道"用户选的那一项要写回哪一格"。
        /// 这里在宿主侧补上：属性网格一行一格值，行下标就是这一格的锚点。
        ///
        /// 这不是几何反推：下标直接取自网格自己的物化行（<c>Window.FirstMaterializedRow</c>
        /// …<c>LastMaterializedRow</c> + <c>RowWidgetAt</c>），不做坐标反算。
        /// 曾经这里另有一版"从命中测试的控件反推行下标"，命中测试返回的是**编辑器**而不是行，
        /// 于是那一版一次都没生效过（弹层请求里的锚点仍是 -1）——换成现在这版是为了不再靠命中。
        /// </summary>
        private void SyncPopupAnchors()
        {
            PropertyGridWidget grid = _grid;
            VirtualWindow window = grid.Window;
            int first = window.FirstMaterializedRow;
            int last = window.LastMaterializedRow;
            for (int i = first; i <= last; i++)
            {
                PropertyGridRowWidget? row = grid.RowWidgetAt(i);
                if (row == null) continue;
                var hosting = row.Editor as IPopupHostingEditor;
                if (hosting != null) hosting.OwnerCellIndex = i;
            }
        }
    }
}
