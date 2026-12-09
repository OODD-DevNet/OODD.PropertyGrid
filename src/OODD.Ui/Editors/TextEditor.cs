// 单行文本编辑器。
//
// 三条硬口径（探针阶段量过的）：
//   1. 按键只改缓冲区，属性写回发生在 Enter 或失焦时——逐键提交会把 "0."、"-" 这种
//      中间态写进对象图，数值绑定与撤销栈全被灌进假值。
//   2. 写回要过脏值闸门：缓冲区与上次提交值相同就不发事件。
//      "改完再改回原值"必须一条事件都不发，否则上层撤销栈会记一笔没发生过的改动。
//   3. 只读格位拒绝输入，缓冲区一个字符都不能变。
//
// 缓冲区与插入符语义全部走契约里的 TextCell，内核不自己实现第二套。

using System;
using SkiaSharp;
using OODD.Ui.Core;
using OODD.Ui.Frame;
using OODD.Ui.Input;
using OODD.Ui.Text;

namespace OODD.Ui.Editors
{
    /// <summary>
    /// 单行文本编辑器。
    ///
    /// 不是 sealed 的理由：v1 编辑器清单里的数值、日期时间、颜色、标识这些都要"能打字"，
    /// 而打字的那部分（插入符、选区、IME、脏值闸门、失焦即提交）只有这一份实现。
    /// 重新写一套就是第二套插入符语义，迟早与第一套对不上。
    /// 派生类要改的是"显示成什么样"和"提交前怎么收拾文本"，不是打字本身。
    /// </summary>
    public class TextEditor : UiValueEditor, IUiInlineEditor, IUiValueChannel, IUiCaretRectProvider
    {
        private readonly TextCell _cell;
        private string _committedValue;
        private bool _editing;
        private bool _dragging;
        private bool _readOnly;
        private float _textLeft;
        private float _fontSize = 14f;
        private UiCaretBlink? _blink;
        private bool _blinkAttached;

        // 编辑框背景与选区的常驻画笔：绘制热路径不新建 SKPaint。
        private static readonly SKPaint _boxFill = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill };
        private static readonly SKPaint _selectFill = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill };

        /// <summary>构造编辑器。</summary>
        /// <param name="label">属性名，绘制时由宿主决定是否显示。</param>
        /// <param name="initialValue">初始值，同时也是"上次提交值"。</param>
        public TextEditor(string label, string initialValue)
        {
            _cell = new TextCell(label ?? string.Empty, initialValue ?? string.Empty);
            _committedValue = _cell.Text;
        }

        /// <summary>缓冲区与插入符。契约里的 TextCell，语义不在内核里重写一遍。</summary>
        public TextCell Cell
        {
            get { return _cell; }
        }

        /// <summary>当前字号（逻辑单位）。派生类画装饰时要跟正文对齐就取它。</summary>
        protected float FontSize
        {
            get { return _fontSize; }
        }

        /// <summary>正文左边界（逻辑单位）。派生类画装饰要知道正文从哪儿起。</summary>
        protected float TextLeft
        {
            get { return _textLeft; }
        }

        /// <summary>当前值。外部写入视为已提交（不触发写回事件）。</summary>
        public string Text
        {
            get { return _cell.Text; }
            set { WriteExternal(value); }
        }

        /// <summary>是否处于编辑态。F2 或按下进入，Enter/Esc 退出。</summary>
        public bool IsEditing
        {
            get { return _editing; }
        }

        /// <summary>是否正在拖选。</summary>
        public bool IsDragging
        {
            get { return _dragging; }
        }

        /// <summary>只读。拒绝一切输入，缓冲区不变。</summary>
        public bool IsReadOnly
        {
            get { return _readOnly; }
            set
            {
                _readOnly = value;
                _cell.ReadOnly = value;
            }
        }

        /// <summary>
        /// 值列对齐。数值属性用 <see cref="SKTextAlign.Right"/>——尾字符贴右边缘，
        /// 一列数字上下对齐才好看。默认左对齐，保持既有文本行为。
        /// </summary>
        public SKTextAlign AlignValue { get; set; } = SKTextAlign.Left;

        /// <summary>
        /// 值区左侧预留宽度（逻辑像素）。色块这类画在值格左端的装饰占这一块，
        /// 值文本与插入符一起退到 <c>Bounds.Left + 4 + ValueInsetLeft</c>。
        /// 不让的话装饰会盖住开头几个字符（颜色格的 "#" 曾被色块吃掉）。
        /// </summary>
        public float ValueInsetLeft { get; set; }

        /// <summary>
        /// 值区右侧预留宽度（逻辑像素）。数值后缀（单位、微调按钮）占这一块，
        /// 值文本的右边退到 <c>Bounds.Right - 4 - ValueInsetRight</c>。
        /// </summary>
        public float ValueInsetRight { get; set; }

        /// <summary>单位后缀文本（如 "kW"）。非空时在值右侧画弱化后缀。默认无。</summary>
        public string? UnitSuffix { get; set; }

        /// <summary>上次提交的值。派生类做钳制、归一化时要拿它当基准。</summary>
        protected string CommittedValue
        {
            get { return _committedValue; }
        }

        /// <summary>值写回宿主。已过脏值闸门，触发即代表值确实变了。</summary>
        public event Action<string>? ValueChanged;

        /// <summary>
        /// 当前显示文本（取值通道）。
        /// 网格用它做复制粘贴与比较，不必知道编辑器是哪一族。
        /// </summary>
        public string DisplayText
        {
            get { return _cell.Text; }
        }

        /// <summary>
        /// 外部刷新：把模型里的值重新显示到编辑器上，不触发写回事件。
        /// 派生类可以覆写它按自己的格式串格式化（例如数值编辑器的 "0.00"）。
        /// </summary>
        /// <param name="value">模型里的值，可能为 null。</param>
        /// <param name="displayText">模型值格式化后的文本。</param>
        public virtual void ShowValue(object? value, string displayText)
        {
            WriteExternal(displayText);
        }

        /// <inheritdoc />
        public override SKSize Measure(SKSize available)
        {
            float height = _fontSize + 8f;
            if (height < 20f) height = 20f;
            float width = available.Width < 160f ? available.Width : 160f;
            return new SKSize(width, height);
        }

        /// <inheritdoc />
        public override void Arrange(SKRect finalRect)
        {
            Bounds = finalRect;
            _textLeft = finalRect.Left + 4f + ValueInsetLeft;
        }

        /// <inheritdoc />
        public override void Paint(SKCanvas canvas, UiTheme theme)
        {
            SyncTheme(theme);

            SKRect bounds = Bounds;
            TextEngine engine = Engine;
            LayoutCell(engine, theme);

            // 单位后缀画在值区最右端；值文本右对齐时给它让出宽度，
            // 两者的相对位置只在这里定一次，绘制与点击定位都从它反推。
            string suffix = UnitSuffix ?? string.Empty;
            float suffixWidth = suffix.Length > 0 ? engine.Measure(suffix, _fontSize) : 0f;
            float suffixRight = bounds.Right - 4f;

            float originX = _cell.OriginX;
            float baseline = bounds.Top + (bounds.Height + _fontSize * 0.7f) * 0.5f;
            string text = _cell.Text;

            bool modern = theme.ModernChrome;
            float radius = modern ? Math.Min(theme.CornerRadius, bounds.Height * 0.35f) : 3f;
            bool enabled = IsEnabled;

            if (_editing)
            {
                // 编辑时画成一个真正的文本框：圆角填色底 + 焦点色圆角边框。
                // 注意门控用 _editing 而不是 IsFocused——内核把焦点留在网格上，
                // 编辑器自己永远"没焦点"，用 IsFocused 判断会导致边框永远画不出来。
                float pad = modern ? 2f : 1.5f;
                SKRect box = new SKRect(bounds.Left + pad, bounds.Top + pad, bounds.Right - pad, bounds.Bottom - pad);

                _boxFill.Color = !enabled ? theme.StateDisabledSurfaceColor
                    : (modern ? SKColors.White : theme.PanelColor);
                canvas.DrawRoundRect(box, radius, radius, _boxFill);

                Brush.IsAntialias = true;
                Brush.Style = SKPaintStyle.Stroke;
                Brush.StrokeWidth = 1.5f;
                Brush.Color = theme.FocusColor;
                canvas.DrawRoundRect(box, radius, radius, Brush);

                if (modern)
                {
                    // 组件库式焦点＝双层：里面 1px 实边框，外面 2px 半透明环。
                    // 环色取语义令牌，宽度与扩散取基础尺度令牌。
                    Brush.StrokeWidth = OODD.Ui.Theme.UiTokenScale.FocusRingWidth;
                    Brush.Color = theme.StateFocusRingColor;
                    float spread = OODD.Ui.Theme.UiTokenScale.FocusRingSpread;
                    SKRect ring = new SKRect(box.Left - spread, box.Top - spread,
                                             box.Right + spread, box.Bottom + spread);
                    canvas.DrawRoundRect(ring, radius + spread, radius + spread, Brush);
                }
            }
            else if (!IsReadOnly)
            {
                // 常态也要有输入框的样子：1px 浅色圆角边框。
                // 用户不必点进去才知道"这里能编辑"——可编辑格静止时就该看得出是个输入框。
                Brush.IsAntialias = true;
                Brush.Style = SKPaintStyle.Stroke;
                Brush.StrokeWidth = 1f;
                Brush.Color = !enabled ? theme.BorderSubtleColor
                    : (modern ? theme.ToolbarBorderColor : theme.GridLineColor);
                SKRect rest = modern
                    ? new SKRect(bounds.Left + 2f, bounds.Top + 2f, bounds.Right - 2f, bounds.Bottom - 2f)
                    : new SKRect(bounds.Left + 0.5f, bounds.Top + 0.5f, bounds.Right - 0.5f, bounds.Bottom - 0.5f);
                canvas.DrawRoundRect(rest, radius, radius, Brush);
            }

            if (_cell.HasSelection)
            {
                float startX = originX + engine.OffsetAtIndex(text, _cell.SelectionStart, _fontSize);
                float endX = originX + engine.OffsetAtIndex(text, _cell.SelectionEnd, _fontSize);
                _selectFill.Color = theme.SelectionColor;
                canvas.DrawRect(new SKRect(Math.Min(startX, endX), bounds.Top + 2f,
                    Math.Max(startX, endX), bounds.Bottom - 2f), _selectFill);
            }

            Brush.Style = SKPaintStyle.Fill;
            Brush.Color = theme.ValueColor;
            float pen = engine.Draw(canvas, text, originX, baseline, _fontSize, SKTextAlign.Left, Brush);

            string composing = _cell.Composing;
            if (composing.Length > 0)
            {
                Brush.Color = theme.AccentColor;
                pen = engine.Draw(canvas, composing, pen, baseline, _fontSize, SKTextAlign.Left, Brush);
            }

            // 单位后缀：弱化色，右端对齐。它是提示不是值，颜色比正文浅一档。
            if (suffixWidth > 0f)
            {
                Brush.Style = SKPaintStyle.Fill;
                Brush.Color = theme.LabelColor;
                engine.Draw(canvas, suffix, suffixRight, baseline, _fontSize, SKTextAlign.Right, Brush);
            }

            if (_editing && !IsReadOnly && (!_blinkAttached || _blink!.CaretVisible))
            {
                // 门控与边框同口径：焦点永远在网格上，编辑器永远"没焦点"，
                // 旧条件里带 IsFocused 的后果就是光标永远画不出来（用户报的"输入框没有光标"）。
                // 闪烁动画挂不上时钟时按常亮画——宁可不动，不可没有。
                float caretX = CaretX(engine, originX, _fontSize);
                Brush.Style = SKPaintStyle.Stroke;
                Brush.StrokeWidth = theme.CaretWidth > 0f ? theme.CaretWidth : 1f;
                Brush.Color = theme.CaretColor;
                canvas.DrawLine(caretX, bounds.Top + 2f, caretX, bounds.Bottom - 2f, Brush);
            }
        }

        /// <inheritdoc />
        public SKRect CaretLogicalRect
        {
            get
            {
                SKRect bounds = Bounds;
                if (IsReadOnly || bounds.Height <= 0f) return SKRect.Empty;

                TextEngine engine = Engine;
                LayoutCell(engine, Theme);

                float x = CaretX(engine, _cell.OriginX, _fontSize);
                return new SKRect(x - 1f, bounds.Top, x + 1f, bounds.Bottom);
            }
        }

        /// <summary>
        /// 值格的排版：算出值文本的绘制原点。
        ///
        /// 绘制、插入符矩形、点击定位三处都必须从这一处反推——
        /// 各算各的必然错位，右对齐时错得最明显：
        /// 原点按左对齐算，点击落点就会整体偏一个文本宽度。
        /// </summary>
        /// <param name="engine">文本引擎。</param>
        /// <param name="theme">主题。</param>
        private void LayoutCell(TextEngine engine, UiTheme theme)
        {
            _fontSize = theme.ValueFontSize;

            string suffix = UnitSuffix ?? string.Empty;
            float suffixWidth = suffix.Length > 0 ? engine.Measure(suffix, _fontSize) : 0f;
            float suffixRight = Bounds.Right - 4f;

            _cell.ValueLeft = _textLeft;
            // 编辑态一律左对齐：像普通文本框那样文字从左边起，光标/选区/点击定位也跟着左起点，三方一致。
            // 静止态沿用各字段自己的对齐（数值右对齐、文本左对齐）。
            _cell.Align = _editing ? SKTextAlign.Left : AlignValue;
            _cell.ValueRight = AlignValue == SKTextAlign.Right
                ? suffixRight - (suffixWidth > 0f ? suffixWidth + 4f : 0f) - ValueInsetRight
                : 0f;
            _cell.Layout(engine, theme);
        }

        /// <summary>
        /// 插入符的 x（逻辑单位）。绘制与交给宿主的候选窗定位矩形从这一处算，
        /// 分成两处算的表现是候选窗跟着光标跑，但光标本身停在别处。
        ///
        /// 组合期间光标落在组合串末尾，不是已提交文本末尾——拼音输入时
        /// 后者会让人看不出正在改的是哪一段字。
        /// </summary>
        private float CaretX(TextEngine engine, float originX, float fontSize)
        {
            string composing = _cell.Composing;
            if (composing.Length == 0)
            {
                return originX + engine.OffsetAtIndex(_cell.Text, _cell.CaretIndex, fontSize);
            }
            return new CompositionRenderer(engine)
                .CaretX(_cell.Text, composing, composing.Length, originX, fontSize);
        }

        // ---------- 输入 ----------

        /// <summary>
        /// 进入/退出编辑态的唯一入口：进入时挂上插入符闪烁（内核唯一常驻动画），
        /// 退出时摘掉——空闲停表的判据随之成立，编辑一结束宿主就停表。
        /// </summary>
        private void SetEditing(bool value)
        {
            if (_editing == value) return;
            _editing = value;
            UpdateBlink();
        }

        /// <summary>
        /// 把闪烁动画挂到/摘出动画时钟。
        /// 时钟取不到（控件还没被画过一帧）时保持 null：光标按常亮画，绝不"看不见"。
        /// </summary>
        private void UpdateBlink()
        {
            UiRoot? root = Context.Root;
            UiAnimationClock? clock = root?.Frames.Clock;

            if (_editing && !IsReadOnly)
            {
                // 每次进入编辑都换新实例：相位从"亮"起步，用户一进来就能看见光标。
                _blink = new UiCaretBlink();
                if (clock != null)
                {
                    clock.Attach(_blink);
                    _blinkAttached = true;
                    return;
                }
            }
            else if (clock != null && _blink != null)
            {
                clock.Detach(_blink);
            }

            _blinkAttached = false;
        }

        /// <summary>进入编辑态。宿主若能直接识别 F2（各框架都有 Key.F2），直接调它比走归一化输入更稳。</summary>
        public void BeginEdit()
        {
            if (IsReadOnly) return;
            SetEditing(true);
        }

        /// <inheritdoc />
        public virtual bool OnKey(KeyInfo key)
        {
            switch (key.Action)
            {
                case UiEditKey.Action:
                    if (IsReadOnly) return false;
                    BeginEdit();
                    return true;
                case KeyAction.Enter:
                    if (!_editing) return false;
                    CommitEdit();
                    return true;
                case KeyAction.Escape:
                    if (!_editing) return false;
                    CancelEdit();
                    return true;
                case KeyAction.Backspace:
                    if (!_editing || IsReadOnly) return false;
                    _cell.Backspace();
                    return true;
                case KeyAction.Delete:
                    if (!_editing || IsReadOnly) return false;
                    _cell.ForwardDelete();
                    return true;
                case KeyAction.Left:
                    if (!_editing) return false;
                    _cell.CaretLeft(key.Shift);
                    return true;
                case KeyAction.Right:
                    if (!_editing) return false;
                    _cell.CaretRight(key.Shift);
                    return true;
                case KeyAction.Home:
                    if (!_editing) return false;
                    _cell.MoveCaret(0, key.Shift);
                    return true;
                case KeyAction.End:
                    if (!_editing) return false;
                    _cell.MoveCaret(_cell.Text.Length, key.Shift);
                    return true;
                default:
                    return false;
            }
        }

        /// <inheritdoc />
        public virtual bool OnPointerDown(PointerPoint point)
        {
            PlaceCaret(point.X, false);
            _dragging = true;
            if (!IsReadOnly) SetEditing(true);
            return true;
        }

        /// <inheritdoc />
        public virtual bool OnPointerMove(PointerPoint point)
        {
            if (!_dragging) return false;
            PlaceCaret(point.X, true);
            return true;
        }

        /// <inheritdoc />
        public virtual bool OnPointerUp(PointerPoint point)
        {
            if (!_dragging) return false;
            _dragging = false;
            return true;
        }

        /// <summary>
        /// 捕获丢失：放弃这次拖选。缓冲区不动——未提交的文本由 Enter 或失焦去结，
        /// 拖选本身没有"半截"状态可言，结束它就是全部。
        /// </summary>
        public virtual void OnPointerCaptureLost()
        {
            _dragging = false;
        }

        /// <inheritdoc />
        public virtual bool OnTextInput(string text)
        {
            if (IsReadOnly || string.IsNullOrEmpty(text)) return false;
            SetEditing(true);
            int before = _cell.Text.Length;
            _cell.Insert(text);
            return _cell.Text.Length != before;
        }

        /// <inheritdoc />
        public virtual bool OnComposition(string composing, int start, int length)
        {
            if (IsReadOnly) return false;
            SetEditing(true);
            _cell.SetComposing(composing);
            return true;
        }

        /// <inheritdoc />
        public virtual bool OnCompositionCompleted(string text)
        {
            if (IsReadOnly) return false;
            SetEditing(true);
            _cell.CommitComposition(text);
            return true;
        }

        // ---------- 提交 ----------

        /// <summary>
        /// 失焦即提交：焦点离开时把未决编辑结掉，用户改完直接点走不能丢值。
        /// </summary>
        protected override void OnFocusOut()
        {
            CommitValue();
            SetEditing(false);
            _dragging = false;
        }

        /// <summary>
        /// 提交缓冲区。脏值闸门：与上次提交值相同就不发事件。
        ///
        /// 提交前的收拾（钳制、归一化）会改写缓冲区——用户打了 "999" 而上限是 10，
        /// 屏幕上的数字必须变成 10，否则缓冲区与写回值对不上，
        /// 下一次提交会把同一个 "10" 再当成一次改动发出去。
        /// </summary>
        protected void CommitValue()
        {
            string value = PrepareCommitText(_cell.Text);
            if (!string.Equals(value, _cell.Text, StringComparison.Ordinal)) WriteCell(value);
            if (string.Equals(value, _committedValue, StringComparison.Ordinal)) return;
            _committedValue = value;
            Action<string>? handler = ValueChanged;
            if (handler != null) handler(value);
            RaiseValueCommitted();
        }

        /// <inheritdoc />
        public bool CommitEdit()
        {
            if (!_editing) return false;
            CommitValue();
            SetEditing(false);
            return true;
        }

        /// <summary>
        /// 提交前的文本收拾。派生类在这里把"人能看的写法"换成"模型能接的写法"——
        /// 数值编辑器去掉千分位逗号，日期编辑器把 "2026/11/2" 归一成 ISO。
        /// 默认原样返回。
        /// </summary>
        /// <param name="text">缓冲区里的原始文本。</param>
        /// <returns>要写回给模型的文本。</returns>
        protected virtual string PrepareCommitText(string text)
        {
            return text;
        }

        /// <summary>取消编辑：缓冲区回到上次提交值，不发写回事件。</summary>
        /// <returns>true 表示确实处在编辑态并执行了取消。</returns>
        public bool CancelEdit()
        {
            if (!_editing) return false;
            if (!string.Equals(_cell.Text, _committedValue, StringComparison.Ordinal)) WriteCell(_committedValue);
            SetEditing(false);
            return true;
        }

        /// <summary>
        /// 往缓冲区写一段文本（不算提交）。派生类用它做步进这类"就地改写"——
        /// 写完由派生类自己决定要不要提交。
        /// </summary>
        /// <param name="text">要写进缓冲区的文本。</param>
        protected void SetBuffer(string text)
        {
            WriteCell(text);
        }

        /// <summary>外部写入。视为已提交，不触发写回事件。</summary>
        private void WriteExternal(string? value)
        {
            string text = value ?? string.Empty;
            _committedValue = text;
            WriteCell(text);
        }

        /// <summary>
        /// 往缓冲区写值。只读时也要能写（外部刷新只读格的显示），所以临时解开只读锁。
        /// </summary>
        private void WriteCell(string value)
        {
            bool readOnly = _cell.ReadOnly;
            _cell.ReadOnly = false;
            try
            {
                _cell.SetText(value);
            }
            finally
            {
                _cell.ReadOnly = readOnly;
            }
        }

        /// <summary>点击定位。口径与绘制同源：原点取自 TextCell 的 Layout。</summary>
        private void PlaceCaret(float absoluteX, bool extend)
        {
            TextEngine engine = Engine;
            LayoutCell(engine, Theme);
            _cell.PlaceCaretAt(engine, _fontSize, absoluteX, extend);
        }
    }
}
