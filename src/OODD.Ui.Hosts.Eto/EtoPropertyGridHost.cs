// Eto 宿主适配 · **纯逻辑层**。
//
// 这一层里**不得出现任何 Eto / WinForms 类型**（也没有 WPF / Avalonia / WinUI / Uno / MAUI 的类型）。
// 它只认识内核（OODD.Ui）、属性网格（OODD.PropertyGrid）与 SkiaSharp。
// 于是这一层的 100% 行为可以在"没有窗口、没有 Eto 运行时、没有消息循环"的情况下被测到
// ——见 tests/OODD.Ui.Hosts.Eto.Tests。
//
// 分层理由（能被测试看见的那条分界线）：
//   A 层 = 本文件 + EtoHostGeometry.cs：内核接线 + 坐标口径 + 事件出口。**没有框架类型**。
//   B 层 = EtoPropertyGridControl.cs 等：Eto 控件，薄薄一层，只做翻译。
//   测试里有一条断言专门守着这条线（见 tests/.../HostLayeringTests.cs）：
//   A 层的那几个文件里 grep 不到 "Eto." 前缀的框架类型引用，也 grep 不到 netstandard2.0 之外的 API。
//
// 坐标口径（全工程只在这一层出现一次乘除）：
//   * 内核一律用逻辑单位（96dpi 基准）绘制；
//   * **Eto 没有把缩放预乘进 CTM**（交给宿主的是 GDI+ 的 Graphics，缩放是宿主自己乘的），
//     所以 CanvasPreScaled 恒为 false，基座替它乘一次 scale；
//   * 宿主给的指针坐标是**逻辑坐标**，这里不再换算、不再除 scale；
//   * 设备像素矩形（脏区、IME 候选窗、弹层位置）由内核产出，
//     宿主摆放时**只在摆放那一处**除一次 scale（见 B 层）。
//
// 输入法口径（Eto 这条腿的实测降级，写在代码里而不是只写在报告里）：
//   Eto 的抽象层**没有输入法组合区（pre-edit）通道**——整个 Eto.dll 里与文本输入有关的事件类型
//   只有 TextInputEventArgs(string Text)，没有任何 Composition/PreEdit 类型（ilspycmd -l c 实证，
//   见 tools/probes/OODD.Probe.Eto/FINDINGS.md 第 1 条）。
//   WinForms 后端把 TextInput 从 swf 的 KeyPress（也就是 WM_CHAR）里发出来，于是
//   **英文直输与 IME 提交后的汉字挤在同一条通道上**，宿主无法从事件本身区分两者。
//   所以本腿显式降级为"**提交通路可达**"：ImeText 是提交通道；ImeComposition 一律按"没有组合"处理。
//   本适配层**不接 Win32 IMM32/TSF**——那是绕过 Eto 抽象层，探针没做，本腿也不做。

using System;
using SkiaSharp;
using OODD.PropertyGrid;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Editors;
using OODD.Ui.Hosting;
using OODD.Ui.Input;

namespace OODD.Ui.Hosts.Eto
{
    /// <summary>
    /// Eto 宿主适配的纯逻辑层：把属性网格接到自绘内核上，并把内核的事件翻译成宿主出口。
    /// </summary>
    /// <remarks>
    /// <para>用法（框架壳那一侧）：</para>
    /// <code>
    /// var host = new EtoPropertyGridHost(new PropertyGridWidget(root));
    /// host.InvalidateRequested += rect => control.Invalidate();
    /// host.PopupRequested  += req  => control.OpenPopup(req);
    /// ...
    /// </code>
    /// <para>
    /// 本类型不引用任何 Eto 类型，因此可以在没有 Eto 运行时的进程里被完整地测。
    /// </para>
    /// </remarks>
    public sealed class EtoPropertyGridHost : UiHostBase, IUiPathPickerService
    {
        private readonly PropertyGridWidget _grid;

        /// <summary>
        /// 构造宿主并把网格挂进内核根对象。
        /// </summary>
        /// <param name="grid">被承载的属性网格。宿主取得它的所有权（挂进自己的根对象）。</param>
        public EtoPropertyGridHost(PropertyGridWidget grid)
        {
            _grid = grid ?? throw new ArgumentNullException(nameof(grid));
            Root.Root.Add(_grid);
        }

        /// <summary>被承载的属性网格。</summary>
        public PropertyGridWidget Grid
        {
            get { return _grid; }
        }

        /// <summary>
        /// 本宿主交给基座的画布**没有**预乘缩放。
        /// </summary>
        /// <remarks>
        /// <para>
        /// Eto 的绘制回调给的是 GDI+ 的 <c>Graphics</c>，不是 Skia 的画布；
        /// 本适配层自建一块 SKSurface 再贴回去，而那块表面是**设备像素**的。
        /// 基座的 <see cref="UiHostBase.RenderFrame"/> 因此会替我们乘一次 scale——
        /// <c>canvas.Scale(scale)</c> 在内核里只发生这一次。
        /// </para>
        /// <para>
        /// 暴露成 public 是为了让无头测试能直接断言这一条：
        /// "内核有没有再乘一次 scale"正是这条腿最容易翻车的地方
        /// （乘两次 → 200% 下只画半幅且内容偏上）。
        /// </para>
        /// </remarks>
        public bool IsCanvasPreScaled
        {
            get { return base.CanvasPreScaled; }
        }

        // ---------------------------------------------------------------- 渲染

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
        }

        // ---------------------------------------------------------------- 指针

        /// <summary>
        /// 指针按下。坐标必须是逻辑坐标（96dpi 基准），这里不再换算。
        /// </summary>
        /// <param name="x">逻辑 x。</param>
        /// <param name="y">逻辑 y。</param>
        /// <param name="button">按键。</param>
        public void PointerDown(float x, float y, PointerButton button)
        {
            AnchorPopupToHitRow(x, y);
            Root.OnPointerDown(new PointerPoint(x, y, Dpi, button));
        }

        /// <summary>指针移动。坐标必须是逻辑坐标。</summary>
        /// <param name="x">逻辑 x。</param>
        /// <param name="y">逻辑 y。</param>
        /// <param name="button">按键（拖动中一般为 None）。</param>
        public void PointerMove(float x, float y, PointerButton button = PointerButton.None)
        {
            Root.OnPointerMove(new PointerPoint(x, y, Dpi, button));
        }

        /// <summary>指针抬起。坐标必须是逻辑坐标。</summary>
        /// <param name="x">逻辑 x。</param>
        /// <param name="y">逻辑 y。</param>
        /// <param name="button">按键。</param>
        public void PointerUp(float x, float y, PointerButton button = PointerButton.None)
        {
            Root.OnPointerUp(new PointerPoint(x, y, Dpi, button));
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
        //
        // KeyDown / KeyUp 直接继承基座的实现（基座转给 Root.OnKeyDown / Root.OnKeyUp）。
        // 这里不重新声明：重声明会触发 CS0108（隐藏基座成员），而本工程要求 0 警告。

        // ---------------------------------------------------------------- 输入法

        /// <summary>
        /// 文本进入内核。Eto 这条腿上它是**提交通路**：
        /// 英文直输与 IME 提交后的汉字都从这里进来（WinForms 后端只有 WM_CHAR 一条字符通道）。
        /// </summary>
        /// <param name="text">正文。</param>
        public void ImeText(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            ReportTextInput(text);
        }

        /// <summary>
        /// 组合串变化（拼音未上屏）。
        /// </summary>
        /// <param name="composing">组合串。</param>
        /// <param name="caretOffset">组合串内的插入符位置。</param>
        /// <remarks>
        /// <para>
        /// **本宿主没有组合区通道**，所以这里显式降级：组合状态一律按"未组合"处理，
        /// <see cref="UiHostBase.IsComposing"/> 恒为 <c>false</c>。
        /// </para>
        /// <para>
        /// 这里**故意不调**基座的 <see cref="UiHostBase.ReportComposition"/>：
        /// 那会把 IsComposing 置成 true，让宿主以为"拼音下划线该出现了"，
        /// 而实际上 Eto 侧没有任何东西会画它——那是一个永远兑现不了的承诺。
        /// 降级的事实通过 <see cref="CompositionStateChanged"/> 报给宿主。
        /// </para>
        /// </remarks>
        public void ImeComposition(string composing, int caretOffset)
        {
            EndComposition(null);
        }

        /// <summary>
        /// 组合提交（输入法上屏）。
        /// </summary>
        /// <param name="text">上屏文本。</param>
        /// <remarks>
        /// Eto 侧**不会**走到这里：它分不清"英文直输"与"IME 提交"（同一条 WM_CHAR 通道），
        /// 提交也是走 <see cref="ImeText"/>。这个入口保留给"能区分提交与直输"的宿主口径，
        /// 以及无头测试。
        /// </remarks>
        public void ImeCommit(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            ReportCompositionCompleted(text);
        }

        // ---------------------------------------------------------------- 焦点

        /// <summary>把焦点交给网格。</summary>
        public void FocusGrid()
        {
            Root.SetFocus(_grid);
        }

        /// <summary>把焦点从网格上拿走（并结掉未决的编辑）。</summary>
        public void BlurGrid()
        {
            Root.SetFocus(null);
        }

        // ---------------------------------------------------------------- 剪贴板快捷键
        //
        // 键位"动作"放在这一层，键位"识别"放在壳层（EtoKeyMap.ToClipboardKey）：
        // 内核的归一化输入（OODD.Ui.Input.KeyInfo）刻意不承载字母键，所以"按住 Ctrl 再按 C"这件事
        // 只能是下面这三档；而"这一档该调哪个网格 API"是网格的语义，与其余六腿同一条路径
        // （U7：网格才是 IUiClipboard 的消费者，宿主腿不再各写一份取值/写回逻辑）。

        /// <summary>
        /// 派发一档剪贴板快捷键，动作直接落在网格 API 上。
        /// </summary>
        /// <param name="key">归一化后的剪贴板键位。</param>
        /// <returns>
        /// 网格是否真的消费了这次按键。没有选中行、选中的是分组标题、拿不到剪贴板、
        /// 文本为空都返回 false——与 <see cref="PropertyGridWidget.CopySelection"/> 同口径。
        /// </returns>
        public bool TryHandleClipboardKey(EtoClipboardKey key)
        {
            switch (key)
            {
                case EtoClipboardKey.Copy: return _grid.CopySelection();
                case EtoClipboardKey.Cut: return _grid.CutSelection();
                case EtoClipboardKey.Paste: return _grid.PasteFromClipboard();
                default: return false;     // None：不是剪贴板键，交回调用方继续走常规键位
            }
        }

        // ---------------------------------------------------------------- 弹层

        /// <summary>
        /// 请求宿主开一块独立表面（重量层弹层）。
        /// </summary>
        /// <param name="request">弹层请求。</param>
        /// <returns>宿主是否接下了。</returns>
        public bool TryOpenPopup(PopupRequest request)
        {
            return TryShowPopup(request);
        }

        /// <summary>关闭弹层（内核的弹层状态与宿主的独立表面一起收掉）。</summary>
        public void ClosePopup()
        {
            Events.Popups.Close();
        }

        // ---------------------------------------------------------------- 宿主事件出口

        /// <summary>请求重绘。参数是设备像素脏矩形；全零表示整面重绘。</summary>
        public Action<SKRectI>? InvalidateRequested { get; set; }

        /// <summary>宿主设置光标。</summary>
        public Action<UiCursor>? CursorRequested { get; set; }

        /// <summary>宿主开一块独立表面（重量层弹层）。</summary>
        public Action<PopupRequest>? PopupRequested { get; set; }

        /// <summary>重量层被收掉（内核关闭弹层或宿主自行关闭）。</summary>
        public Action? PopupClosedRequested { get; set; }

        /// <summary>插入符位置（设备像素）。宿主摆放 IME 候选窗时**只在这一处**除一次 scale。</summary>
        public Action<SKRect>? CaretRectRequested { get; set; }

        /// <summary>读剪贴板。</summary>
        public Func<string>? ClipboardGet { get; set; }

        /// <summary>写剪贴板。</summary>
        public Action<string>? ClipboardSet { get; set; }

        /// <summary>组合状态变化：true = 进入组合，false = 组合结束。</summary>
        public Action<bool>? CompositionStateChanged { get; set; }

        // ---------------------------------------------------------------- 原生路径选择器
        //
        // 本层编在 netstandard2.0 上，csproj 用 Compile Remove 把框架壳层整个剔掉，
        // 于是这里**写不出** Eto 类型（实测：global::Eto.Forms 报 CS0400）。
        // 所以和 WinForms / WPF 腿一样只挂一个委托，Eto 的对话框留在壳层 new，
        // CanPick 的判据也落在"壳层有没有注入处理函数"上——
        // 无头自检拿不到注入 ⇒ false ⇒ 路径编辑器不画一个点了没反应的假按钮。

        /// <summary>真正的对话框处理函数，由框架壳层（net8.0-windows）注入。</summary>
        public Func<UiPathPickerRequest, string?>? PathPickerHandler { get; set; }

        /// <inheritdoc />
        public bool CanPick
        {
            get { return PathPickerHandler != null; }
        }

        /// <inheritdoc />
        public string? Pick(UiPathPickerRequest request)
        {
            Func<UiPathPickerRequest, string?>? handler = PathPickerHandler;
            return handler == null || request == null ? null : handler(request);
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
            return true;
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

        /// <summary>
        /// Eto 支持重量层弹层：无边框顶层 Form 是 Eto 抽象层里唯一能逃出父容器裁剪的机制
        /// （Eto 2.10.0 没有 Popup / OverlayPopup，见 FINDINGS 第 5 条）。
        /// </summary>
        protected override bool SupportsHeavyPopup
        {
            get { return true; }
        }

        // ---------------------------------------------------------------- 内部

        /// <summary>逻辑单位下的 dpi。内核的 PointerPoint.Dpi 只用于"换算只做一次"的自证。</summary>
        private double Dpi
        {
            get { return EtoHostGeometry.ToDpi(ScaleFactor); }
        }

        /// <summary>
        /// 弹层锚点补写。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 内核的 <c>PropertyGridWidget.CreateEditor</c> 建下拉编辑器时**没有**把行下标写进
        /// <c>DropdownEditor.OwnerCellIndex</c>，于是经点击打开的下拉弹层请求里
        /// <c>PopupRequest.OwnerCellIndex</c> 恒为 -1——宿主拿不到"用户选的那一项该写回哪一格"。
        /// 这是内核的缺口（见交付报告"内核改动建议"），本适配层在派发指针事件之前补上：
        /// 命中行由**内核自己的命中测试**给出（<see cref="UiEventHandler.HitTest"/>），
        /// 适配层不另算一套几何，也就不存在两套几何漂移的问题。
        /// </para>
        /// </remarks>
        /// <param name="x">逻辑 x。</param>
        /// <param name="y">逻辑 y。</param>
        private void AnchorPopupToHitRow(float x, float y)
        {
            // 弹层开着的时候不要再补锚点：弹层的位置就压在下面几行上面，
            // 那时命中测试会打到**别的**行，把别人的 OwnerCellIndex 改掉。
            // 弹层开着时本来也不需要补锚点——它是上一次点击开出来的。
            if (Events.Popups.IsOpen) return;

            UiWidget? hit = Events.HitTest(new SKPoint(x, y));
            var row = hit as PropertyGridRowWidget;
            if (row == null) return;

            var hosting = row.Editor as IPopupHostingEditor;
            if (hosting == null) return;

            hosting.OwnerCellIndex = row.RowIndex;
        }
    }

    /// <summary>
    /// 剪贴板快捷键的归一化形状。**没有框架类型**：壳层把 <c>Eto.Forms.Keys</c> 翻译成这三档，
    /// 这一层只认得档位，不认得按键码（见 <see cref="EtoPropertyGridHost.TryHandleClipboardKey"/>）。
    /// </summary>
    public enum EtoClipboardKey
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
