// 路径编辑器：单字段文本 + 右侧「浏览」按钮。
//
// 沿用「单字段编辑器一律派生 TextEditor」的规矩：打字、插入符、选区、IME、
// 脏值闸门、失焦即提交都只有一份实现。本类只做三件新的事：
//   1. 值区右侧让出按钮宽度（TextEditor.ValueInsetRight 是现成的机制，见 ColorEditor 的 Alpha 条）；
//   2. 按钮命中时向选择器服务要一个路径，写回走同一条提交路径。服务有两份形状：
//      同步（WinForms / WPF / Eto）当场给值，异步（Avalonia / WinUI / Uno / MAUI）发起后由回调给值，
//      两条路都汇进 ApplyPickedPath，取消与"同值不写"的口径只有一份；
//   3. 提交前把换行符剥掉——粘贴多行文本不该把单元格撑成多行。
//
// **没有选择器服务就不画按钮**。这不是保守，是纪律：画一个点了没反应的按钮
// 属于「假功能」，比没有按钮更糟。只读 / 禁用时同理。
//
// 按钮底色用主题焦点色直接填，不混合不近似——那一块像素必须严格等于 theme.FocusColor，
// 这是本项目对「自绘区域真的画出来了」唯一的机检方式。

using System;
using SkiaSharp;
using OODD.Ui.Input;
using OODD.Ui.Layer;

namespace OODD.Ui.Editors
{
    /// <summary>路径编辑器。按 <see cref="Kind"/> 挑文件或目录。</summary>
    public class PathEditor : TextEditor
    {
        /// <summary>按钮宽度（逻辑像素）。</summary>
        internal const float ButtonWidth = 20f;

        private IUiPathPickerService? _picker;
        private bool _pickPending;

        /// <summary>构造路径编辑器。</summary>
        /// <param name="label">属性名。</param>
        /// <param name="initialValue">初始路径文本。</param>
        public PathEditor(string label, string initialValue)
            : base(label, initialValue)
        {
            AlignValue = SKTextAlign.Left;
            Kind = UiPathPickerKind.File;
            Filter = string.Empty;
            Title = string.Empty;
        }

        /// <summary>直接注入的原生路径选择器（测试与显式接线用）。</summary>
        public IUiPathPickerService? Picker
        {
            get { return _picker; }
            set { _picker = value; }
        }

        /// <summary>
        /// 延迟解析器：网格装配时传进来，到按钮判定的那一刻才问宿主拿服务。
        /// 为什么不能装配时给实例——那时 <c>Context.Root</c> 还是 Empty，
        /// 从 <c>Root.Host</c> 取服务必然是 null（甘当"永远没按钮"的假实现）。
        /// 直接注入的 <see cref="Picker"/> 优先于它。
        /// </summary>
        public Func<IUiPathPickerService?>? PickerResolver { get; set; }

        private IUiPathPickerService? EffectivePicker
        {
            get { return _picker ?? PickerResolver?.Invoke(); }
        }

        /// <summary>直接注入的异步选择器（四条只能异步完成的腿用；测试与显式接线用）。</summary>
        public IUiAsyncPathPickerService? AsyncPicker { get; set; }

        /// <summary>
        /// 异步选择器的延迟解析器。与 <see cref="PickerResolver"/> 同一个理由：
        /// 装配时取 <c>Root.Host</c> 必然是 null。
        /// </summary>
        public Func<IUiAsyncPathPickerService?>? AsyncPickerResolver { get; set; }

        private IUiAsyncPathPickerService? EffectiveAsyncPicker
        {
            get { return AsyncPicker ?? AsyncPickerResolver?.Invoke(); }
        }

        /// <summary>
        /// 弹层服务。用来在**发起原生选择器之前**把当前开着的自绘弹层收掉。
        /// 为空时不收（这条腿压根没有弹层能力），此时行为与改动前完全一致。
        /// </summary>
        public IPopupService? PopupService { get; set; }

        /// <summary>
        /// 弹层服务的延迟解析器。和 <see cref="PickerResolver"/> 同一个理由：
        /// 编辑器在首帧布局之前就造好了，那时取到的弹层服务必然是 null。
        /// 网格走的就是这一条（装配期递实例会永远递进一个 null）。
        /// </summary>
        public Func<IPopupService?>? PopupServiceResolver { get; set; }

        private IPopupService? EffectivePopups
        {
            get { return PopupService ?? PopupServiceResolver?.Invoke(); }
        }

        /// <summary>挑文件还是目录。默认文件。</summary>
        public UiPathPickerKind Kind { get; set; }

        /// <summary>文件过滤器（宿主口径）。目录选择器忽略。</summary>
        public string Filter { get; set; }

        /// <summary>对话框标题；空串用宿主默认。</summary>
        public string Title { get; set; }

        /// <summary>按钮矩形（树坐标）。绘制、命中测试、测试断言都取这一份几何。</summary>
        public SKRect ButtonBounds
        {
            get { return HasButton ? ButtonRect() : SKRect.Empty; }
        }

        /// <summary>此刻是否应当显示按钮。同步或异步任一服务可用即算可用。</summary>
        public bool HasButton
        {
            get
            {
                if (!IsEnabled || IsReadOnly) return false;

                IUiPathPickerService? picker = EffectivePicker;
                if (picker != null && picker.CanPick) return true;

                IUiAsyncPathPickerService? asyncPicker = EffectiveAsyncPicker;
                return asyncPicker != null && asyncPicker.CanPick;
            }
        }

        /// <summary>最近一次选择器请求（测试与宿主可核对参数）。</summary>
        public UiPathPickerRequest? LastRequest { get; private set; }

        private SKRect ButtonRect()
        {
            SKRect bounds = Bounds;
            if (bounds.Width <= ButtonWidth + 8f) return SKRect.Empty;

            float height = bounds.Height - 6f;
            if (height > 16f) height = 16f;
            if (height < 8f) height = 8f;
            float top = bounds.Top + (bounds.Height - height) * 0.5f;
            float right = bounds.Right - 4f;
            return new SKRect(right - ButtonWidth, top, right, top + height);
        }

        /// <summary>
        /// 打开选择器并处理结果。
        ///
        /// **返回值在两条分支上语义不同，调用方必须按分支读**（内核与四条异步腿的断言各钉一种）：
        /// · 同步服务：true = 确实发生了写回。用户取消（null / 空串）或选了与已提交值
        ///   完全相同的路径都返回 false——后者是全局脏值闸门，不发多余事件。
        /// · 异步服务：true = **已发起**，此刻缓冲区一个字都没变，结果稍后经回调落到
        ///   <see cref="ApplyPickedPath"/>。取消与否要点开对话框才知道，这里承诺不了。
        /// </summary>
        /// <returns>见上。</returns>
        public bool PickPath()
        {
            if (!IsEnabled || IsReadOnly) return false;

            // 发起原生选择器前先把当前自绘弹层收掉。这不是排版洁癖，是可达性：
            // 独立重量弹层在 WinForms 这类腿上是 topmost 窗口（见 WinFormsPopupForm 的 TopMost），
            // 而原生模态对话框不是——弹层压在对话框上面，用户既看不见也点不着它。
            // "弹层开着就干脆不给按钮"是否掉的不是冲突而是入口，所以不采。
            // 只在确实开着时收：无条件 Close 会给"本来没弹层"的常规点击多领一次重绘，
            // 把各腿"写回后恰好领一帧"那条判据从 1 变成 2。
            IPopupService? popups = EffectivePopups;
            if (popups != null && popups.IsOpen) popups.Close();

            // 每类服务只解析一次：同一个请求必须用同一个服务实例，
            // 也不能出现"HasButton 说有、下一行取到 null"这种两次解析之间的空窗。
            IUiPathPickerService? picker = EffectivePicker;
            if (picker != null && picker.CanPick)
            {
                return ApplyPickedPath(picker.Pick(NewRequest()));
            }

            IUiAsyncPathPickerService? asyncPicker = EffectiveAsyncPicker;
            if (asyncPicker == null || !asyncPicker.CanPick) return false;

            UiPathPickerRequest request = NewRequest();

            // 幂等闸门先落下：BeginPick 在某些后端里是"发起即同步回调"，
            // 所以标记必须在发起之前置好，否则第一次回调会被自己挡掉。
            _pickPending = true;
            bool started;
            try
            {
                started = asyncPicker.BeginPick(request, OnPickedAsync);
            }
            catch
            {
                _pickPending = false;
                throw;
            }

            if (!started) _pickPending = false;
            return started;
        }

        private UiPathPickerRequest NewRequest()
        {
            var request = new UiPathPickerRequest(Kind, Text)
            {
                Filter = Filter ?? string.Empty,
                Title = Title ?? string.Empty,
            };
            LastRequest = request;
            return request;
        }

        private void OnPickedAsync(string? picked)
        {
            // 平台把结果投两遍的表现是"同一路径写两次、撤销栈多一笔"，这里吃掉第二次。
            if (!_pickPending) return;
            _pickPending = false;
            ApplyPickedPath(picked);
        }

        /// <summary>
        /// 写回的唯一出口：同步返回值与异步回调都走它，两边口径不会各写各的。
        /// 空结果（取消）与"和已提交值一模一样"都不发事件。
        /// </summary>
        private bool ApplyPickedPath(string? picked)
        {
            if (string.IsNullOrEmpty(picked)) return false;
            if (string.Equals(picked, CommittedValue, StringComparison.Ordinal)) return false;

            SetBuffer(picked!);
            CommitValue();
            return true;
        }

        /// <inheritdoc />
        public override bool OnPointerDown(PointerPoint point)
        {
            if (HasButton && ButtonRect().Contains(point.X, point.Y))
            {
                PickPath();
                return true;
            }

            return base.OnPointerDown(point);
        }

        /// <summary>提交前收拾文本：路径里不允许换行，粘贴多行时只保留第一行内容。</summary>
        /// <param name="text">缓冲区文本。</param>
        /// <returns>去掉 CR/LF 的文本。</returns>
        protected override string PrepareCommitText(string text)
        {
            if (text == null) return string.Empty;
            if (text.IndexOf('\r') < 0 && text.IndexOf('\n') < 0) return text;
            return text.Replace("\r", string.Empty).Replace("\n", string.Empty);
        }

        /// <inheritdoc />
        public override void Paint(SKCanvas canvas, UiTheme theme)
        {
            // 没有服务时不能残留上一次的让位宽度，否则文本会无故短一截。
            SKRect button = HasButton ? ButtonRect() : SKRect.Empty;
            ValueInsetRight = button.Width > 0f ? button.Width + 4f : 0f;

            base.Paint(canvas, theme);
            if (button.Width <= 0f) return;

            // 纯色底：像素严格等于 theme.FocusColor，不做混合。
            Brush.Style = SKPaintStyle.Fill;
            Brush.Color = theme.FocusColor;
            canvas.DrawRect(button, Brush);

            Brush.Style = SKPaintStyle.Stroke;
            Brush.StrokeWidth = 1f;
            Brush.Color = theme.GridLineColor;
            canvas.DrawRect(new SKRect(button.Left + 0.5f, button.Top + 0.5f,
                button.Right - 0.5f, button.Bottom - 0.5f), Brush);

            // 三个白点：让人一眼看出这是「…」按钮。集中在中线，不碰左上角那块取证区。
            Brush.Style = SKPaintStyle.Fill;
            Brush.Color = new SKColor(255, 255, 255, 255);
            float cy = button.Top + button.Height * 0.5f;
            float cx = button.Left + button.Width * 0.5f;
            for (int i = -1; i <= 1; i++)
            {
                float x = cx + i * 4f;
                canvas.DrawCircle(x, cy, 1.2f, Brush);
            }
        }
    }

    /// <summary>文件路径编辑器：按钮打开"选文件"。</summary>
    public sealed class FilePathEditor : PathEditor
    {
        /// <summary>构造文件路径编辑器。</summary>
        /// <param name="label">属性名。</param>
        /// <param name="initialValue">初始路径。</param>
        public FilePathEditor(string label, string initialValue)
            : base(label, initialValue)
        {
            Kind = UiPathPickerKind.File;
        }
    }

    /// <summary>目录路径编辑器：按钮打开"选目录"。</summary>
    public sealed class DirectoryPathEditor : PathEditor
    {
        /// <summary>构造目录路径编辑器。</summary>
        /// <param name="label">属性名。</param>
        /// <param name="initialValue">初始目录。</param>
        public DirectoryPathEditor(string label, string initialValue)
            : base(label, initialValue)
        {
            Kind = UiPathPickerKind.Directory;
        }
    }
}
