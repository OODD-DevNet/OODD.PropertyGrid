// 多字段内联编辑器基类（增量五：点 / 尺寸 / 向量 / 区间）。
//
// 它是第一个不继承 TextEditor 纯文本实现的编辑器：TextEditor 只管一个文本框，
// 这里管理 N 个子字段（X/Y、W/H、Min/Max …），每个子字段复用 TextCell 的
// 缓冲 / 光标 / 选区状态机，但文本度量与绘制由本类统一完成（不重造度量）。
//
// 提交契约与单行编辑器一致：失焦 / Enter 才提交，且带"脏判定"门（dirty gate）——
// 提交内容与上次成功提交相同则不上抛 ValueChanged，避免无意义的模型往返。

using System;
using System.Collections.Generic;
using System.Globalization;
using SkiaSharp;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Input;
using OODD.Ui.Text;

namespace OODD.Ui.Editors
{
    /// <summary>
    /// 多字段内联编辑器基类。子类只负责用 <see cref="AddField"/> 定义字段与标签，
    /// 以及（可选）<see cref="ValidateCommit"/> 做跨字段校验。值的读写走
    /// <see cref="CombinedText"/>（字段文本用 ", " 拼接），与 PropertyValueConverter
    /// 既有 "x, y" / "x, y, w, h" 约定完全一致，因此转换器无需改动。
    /// </summary>
    public abstract class MultiFieldEditor : UiValueEditor,
        IUiInlineEditor, IUiValueChannel, IUiCaretRectProvider,
        IUiKeyHandler, IUiPointerHandler, IUiTextInputHandler
    {
        /// <summary>单个子字段：一个 TextCell 缓冲 + 一个标签 + 数值 / 范围约束。</summary>
        protected sealed class Field
        {
            public TextCell Cell;
            public string Label;
            public bool IsNumber;
            public Field(TextCell cell, string label, bool isNumber)
            {
                Cell = cell;
                Label = label ?? string.Empty;
                IsNumber = isNumber;
            }
        }

        private readonly List<Field> _fields = new List<Field>();
        private bool _editing;
        private int _activeField;
        private bool _dragging;
        private bool _readOnly;
        private string _committedCombined = string.Empty;
        private string? _validationError;

        // 布局缓存（绘制与命中测试共享同一套坐标）。
        private readonly List<float> _fieldLeft = new List<float>();
        private readonly List<float> _valueLeft = new List<float>();
        private readonly List<float> _fieldWidth = new List<float>();
        private float _fontSize = 14f;

        public event Action<string>? ValueChanged;

        /// <summary>
        /// 跨字段校验失败。参数是给状态面板看的说明——校验不只是"不写回"，
        /// 还得让用户知道为什么没写回（交接文档 7.3 增量五的硬要求）。
        /// 触发时字段已回滚到上次提交值，编辑态已结束。
        /// </summary>
        public event Action<string>? ValidationFailed;

        protected MultiFieldEditor() { }

        // ---- 字段定义 ----------------------------------------------------

        protected void AddField(string label, string value, bool isNumber = false)
        {
            var cell = new TextCell(label, value ?? string.Empty);
            cell.ReadOnly = _readOnly;
            _fields.Add(new Field(cell, label ?? string.Empty, isNumber));
        }

        /// <summary>字段数量（测试 / 派生只读访问）。</summary>
        public int FieldCount { get { return _fields.Count; } }

        /// <summary>第 i 个字段的文本（测试 / 调试用）。</summary>
        public string GetFieldText(int i) { return _fields[i].Cell.Text; }

        /// <summary>直接设置第 i 个字段的文本（测试用）。</summary>
        public void SetFieldText(int i, string value) { _fields[i].Cell.SetText(value ?? string.Empty); }

        public int ActiveFieldIndex { get { return _activeField; } }

        private TextCell ActiveCell() { return _fields[_activeField].Cell; }

        // ---- 只读 --------------------------------------------------------

        public bool IsReadOnly
        {
            get { return _readOnly; }
            set
            {
                _readOnly = value;
                foreach (var f in _fields) f.Cell.ReadOnly = value;
            }
        }

        // ---- IUiInlineEditor --------------------------------------------

        public bool IsEditing { get { return _editing; } }

        public string DisplayText { get { return CombinedText(); } }

        public void BeginEdit()
        {
            if (_readOnly) return;
            _editing = true;
            if (_activeField < 0 || _activeField >= _fields.Count) _activeField = 0;
        }

        public bool CommitEdit()
        {
            if (!_editing) return false;
            CommitValue();
            _editing = false;
            return true;
        }

        public bool CancelEdit()
        {
            if (!_editing) return false;
            RestoreFromCommitted();
            _editing = false;
            return true;
        }

        /// <summary>
        /// 失焦即提交：与 TextEditor 同一条纪律。网格的 FocusOut 会兜底提交，
        /// 但编辑器单独挂进别的控件树时也得自己结掉未决编辑，否则改完直接点走就丢值。
        /// 校验失败的那条路由 CommitValue 自己回滚并报错，不会把非法值写出去。
        /// </summary>
        protected override void OnFocusOut()
        {
            if (_editing) CommitEdit();
            _dragging = false;
        }

        // ---- 提交与脏判定 ------------------------------------------------

        /// <summary>
        /// 跨字段校验钩子。基类守"数值字段必须真是数值"——
        /// <c>Field.IsNumber</c> 若没有这个消费者，就只是个没人读的标记（本项目明令禁止的假功能）。
        /// 子类（如 RangeEditor）覆写时**必须先调 base**，再补自己的 Min ≤ Max 之类。
        /// </summary>
        /// <param name="combined">各字段拼起来的提交文本。</param>
        /// <returns>true 放行；false 拒绝写回。</returns>
        protected virtual bool ValidateCommit(string combined)
        {
            for (int i = 0; i < _fields.Count; i++)
            {
                Field field = _fields[i];
                if (!field.IsNumber) continue;
                string part = field.Cell.Text.Trim();
                if (!double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                {
                    Reject("字段 " + field.Label + " 不是合法数值：\"" + part + "\"。");
                    return false;
                }
            }

            return true;
        }

        /// <summary>覆写校验钩子时用它带上给用户的说明。</summary>
        /// <param name="message">错误说明。</param>
        protected void Reject(string message)
        {
            _validationError = message;
        }

        private void CommitValue()
        {
            _validationError = null;
            string combined = CombinedText();
            if (!ValidateCommit(combined))
            {
                // 校验失败不能把非法文本留在格子里：用户看到 "50, 20" 而模型是 "10, 90"，
                // 那比静默不写回更糟。回滚 + 报错 + 结束编辑态，三件事一起做。
                RestoreFromCommitted();
                ValidationFailed?.Invoke(_validationError ?? "输入不合法。");
                return;
            }

            if (string.Equals(combined, _committedCombined, StringComparison.Ordinal)) return;
            _committedCombined = combined;
            ValueChanged?.Invoke(combined);
            RaiseValueCommitted();
        }

        /// <summary>所有字段文本用 ", " 拼接。与转换器约定一致。</summary>
        protected string CombinedText()
        {
            var parts = new string[_fields.Count];
            for (int i = 0; i < _fields.Count; i++) parts[i] = _fields[i].Cell.Text;
            return string.Join(", ", parts);
        }

        private void RestoreFromCommitted()
        {
            string[] parts = SplitComma(_committedCombined);
            ApplyFields(parts);
        }

        /// <summary>把若干段文本写入各字段，并刷新已提交基线。</summary>
        protected void ApplyFields(string[] values)
        {
            for (int i = 0; i < _fields.Count && i < values.Length; i++)
                _fields[i].Cell.SetText(values[i] ?? string.Empty);
            _committedCombined = CombinedText();
            _activeField = 0;
        }

        // ---- IUiValueChannel --------------------------------------------

        /// <summary>
        /// 默认实现：直接把外部给的显示文本（已经是 "x, y" / "x, y, w, h" 口径）按逗号切分填入字段。
        /// 网格在传入时已经用 PropertyValueConverter 把结构化值格式化过，内核不需要再认识转换器。
        /// 字段数量需与子类定义的字段数一致。
        /// </summary>
        public virtual void ShowValue(object? value, string displayText)
        {
            ApplyFields(SplitComma(displayText));
        }

        protected static string[] SplitComma(string text)
        {
            if (string.IsNullOrEmpty(text)) return Array.Empty<string>();
            string[] parts = text.Split(',');
            for (int i = 0; i < parts.Length; i++) parts[i] = parts[i].Trim();
            return parts;
        }

        // ---- 键盘 --------------------------------------------------------

        public virtual bool OnKey(KeyInfo key)
        {
            switch (key.Action)
            {
                case KeyAction.Enter:
                    if (!_editing) return false;
                    CommitEdit();
                    return true;
                case KeyAction.Escape:
                    if (!_editing) return false;
                    CancelEdit();
                    return true;
                case KeyAction.Tab:
                    if (!_editing) return false;
                    MoveField(key.Shift ? -1 : 1);
                    return true;
                case KeyAction.Up:
                    if (!_editing) return false;
                    MoveField(-1);
                    return true;
                case KeyAction.Down:
                    if (!_editing) return false;
                    MoveField(1);
                    return true;
                case KeyAction.Left:
                    if (!_editing) return false;
                    ActiveCell().CaretLeft(key.Shift);
                    return true;
                case KeyAction.Right:
                    if (!_editing) return false;
                    ActiveCell().CaretRight(key.Shift);
                    return true;
                case KeyAction.Home:
                    if (!_editing) return false;
                    ActiveCell().MoveCaret(0, key.Shift);
                    return true;
                case KeyAction.End:
                    if (!_editing) return false;
                    ActiveCell().MoveCaret(ActiveCell().Text.Length, key.Shift);
                    return true;
                case KeyAction.Backspace:
                    if (!_editing || _readOnly) return false;
                    ActiveCell().Backspace();
                    return true;
                case KeyAction.Delete:
                    if (!_editing || _readOnly) return false;
                    ActiveCell().ForwardDelete();
                    return true;
                default:
                    return false;
            }
        }

        private void MoveField(int delta)
        {
            int next = _activeField + delta;
            if (next < 0) next = 0;
            if (next > _fields.Count - 1) next = _fields.Count - 1;
            _activeField = next;
        }

        // ---- 指针（命中字段 + 放置光标 + 拖拽选区） ----------------------

        public bool OnPointerDown(PointerPoint point)
        {
            return OnPointerDownCore(point);
        }

        /// <summary>
        /// 指针按下的核心逻辑。抽成虚方法给子类（FontEditor）在前插弹层按钮分支：
        /// 按钮命中开下拉，其余落回字段命中/光标。公共的 IUiPointerHandler 面不变。
        /// </summary>
        protected virtual bool OnPointerDownCore(PointerPoint point)
        {
            if (_fields.Count == 0) return false;
            int idx = FieldAt(point.X);
            if (idx < 0) idx = _activeField;
            _activeField = idx;
            if (!_readOnly) _editing = true;
            _dragging = true;
            PlaceCaretInActive(point.X, false);
            return true;
        }

        public bool OnPointerMove(PointerPoint point)
        {
            if (!_dragging) return false;
            PlaceCaretInActive(point.X, true);
            return true;
        }

        public bool OnPointerUp(PointerPoint point)
        {
            if (!_dragging) return false;
            _dragging = false;
            return true;
        }

        public void OnPointerCaptureLost() { _dragging = false; }

        private int FieldAt(float x)
        {
            for (int i = 0; i < _fields.Count; i++)
            {
                if (x >= _fieldLeft[i] && x <= _fieldLeft[i] + _fieldWidth[i]) return i;
            }
            // 落在字段间隙时，取最近的字段中心。
            int best = -1;
            float bestDist = float.MaxValue;
            for (int i = 0; i < _fields.Count; i++)
            {
                float center = _fieldLeft[i] + _fieldWidth[i] * 0.5f;
                float d = Math.Abs(center - x);
                if (d < bestDist) { bestDist = d; best = i; }
            }
            return best;
        }

        /// <summary>
        /// 第 <paramref name="index"/> 个字段的矩形（最近一次布局的缓存）。
        /// 字段内挂 affordance（如字体族名的下拉按钮）按它取位——命中与绘制读同一份，
        /// 不许子类自己再量一遍文本宽度，否则"按钮画在哪"和"按钮点在哪"会漂移。
        /// </summary>
        protected SKRect FieldRect(int index)
        {
            if (index < 0 || index >= _fields.Count || _fieldLeft.Count <= index) return SKRect.Empty;
            return new SKRect(_fieldLeft[index], Bounds.Top, _fieldLeft[index] + _fieldWidth[index], Bounds.Bottom);
        }

        private void PlaceCaretInActive(float x, bool extend)
        {
            if (_activeField < 0 || _activeField >= _fields.Count) return;
            float valueX = _valueLeft.Count > _activeField ? _valueLeft[_activeField] : Bounds.Left;
            string text = ActiveCell().Text;
            int idx = Engine.IndexAtOffset(text, _fontSize, x - valueX);
            ActiveCell().MoveCaret(idx, extend);
        }

        // ---- 文本输入（含 IME 组合） ------------------------------------

        public bool OnTextInput(string text)
        {
            if (!_editing || _readOnly || string.IsNullOrEmpty(text)) return false;
            string accepted = _fields[_activeField].IsNumber ? FilterNumeric(text) : text;
            if (accepted.Length == 0) return false;
            ActiveCell().Insert(accepted);
            return true;
        }

        /// <summary>
        /// 数值字段只收数值字符。逗号尤其要挡：字段文本里混进逗号，
        /// 提交时拼出来的 "x, y" 就会被 SplitComma 拆成三段，字段与值全部错位。
        /// 允许 e/E 是为了科学计数法；最终合不合法仍由 ValidateCommit 判定。
        /// </summary>
        private static string FilterNumeric(string text)
        {
            var sb = new System.Text.StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (char.IsDigit(c) || c == '-' || c == '+' || c == '.' || c == 'e' || c == 'E')
                    sb.Append(c);
            }
            return sb.ToString();
        }

        public bool OnComposition(string composing, int start, int length)
        {
            if (!_editing || _readOnly) return false;
            ActiveCell().SetComposing(composing);
            return true;
        }

        public bool OnCompositionCompleted(string text)
        {
            if (!_editing || _readOnly) return false;
            string accepted = _fields[_activeField].IsNumber ? FilterNumeric(text ?? string.Empty) : text;
            ActiveCell().CommitComposition(accepted);
            return true;
        }

        // ---- IUiCaretRectProvider（IME 候选窗定位） ---------------------

        public SKRect CaretLogicalRect
        {
            get
            {
                if (!_editing || _activeField < 0 || _activeField >= _fields.Count) return SKRect.Empty;
                float cx = (_valueLeft.Count > _activeField ? _valueLeft[_activeField] : Bounds.Left)
                    + Engine.OffsetAtIndex(ActiveCell().Text, ActiveCell().CaretIndex, _fontSize);
                return new SKRect(cx - 1f, Bounds.Top, cx + 1f, Bounds.Bottom);
            }
        }

        // ---- 布局与绘制 --------------------------------------------------

        public override SKSize Measure(SKSize available)
        {
            float height = _fontSize + 8f;
            if (height < 20f) height = 20f;
            float width = available.Width;
            if (width < 160f) width = 160f;
            return new SKSize(width, height);
        }

        public override void Arrange(SKRect finalRect)
        {
            Bounds = finalRect;
        }

        public override void Paint(SKCanvas canvas, UiTheme theme)
        {
            SyncTheme(theme);
            _fontSize = theme.ValueFontSize;
            ComputeLayout(Engine, _fontSize);

            float baseline = Bounds.Top + (Bounds.Height + _fontSize * 0.7f) * 0.5f;
            for (int i = 0; i < _fields.Count; i++)
            {
                Field f = _fields[i];
                string labelText = f.Label.Length > 0 ? f.Label + ":" : string.Empty;
                float valueX = _valueLeft[i];
                string text = f.Cell.Text;

                // 标签
                if (labelText.Length > 0)
                {
                    Brush.Style = SKPaintStyle.Fill;
                    Brush.Color = theme.LabelColor;
                    Engine.Draw(canvas, labelText, _fieldLeft[i], baseline, _fontSize, SKTextAlign.Left, Brush);
                }

                // 值文本
                Brush.Style = SKPaintStyle.Fill;
                Brush.Color = theme.ValueColor;
                float pen = Engine.Draw(canvas, text, valueX, baseline, _fontSize, SKTextAlign.Left, Brush);

                // 选区高亮（仅活动字段）
                if (i == _activeField && f.Cell.HasSelection)
                {
                    float sx = valueX + Engine.OffsetAtIndex(text, f.Cell.SelectionStart, _fontSize);
                    float ex = valueX + Engine.OffsetAtIndex(text, f.Cell.SelectionEnd, _fontSize);
                    Brush.Style = SKPaintStyle.Fill;
                    Brush.Color = theme.SelectionColor;
                    canvas.DrawRect(new SKRect(Math.Min(sx, ex), Bounds.Top + 2f, Math.Max(sx, ex), Bounds.Bottom - 2f), Brush);
                }

                // IME 组合串（青色续接）
                string composing = f.Cell.Composing;
                if (composing.Length > 0)
                {
                    Brush.Style = SKPaintStyle.Fill;
                    Brush.Color = theme.AccentColor;
                    Engine.Draw(canvas, composing, pen, baseline, _fontSize, SKTextAlign.Left, Brush);
                }

                // 活动字段：焦点框 + 光标。
                // 门控只能用 _editing，**不能用 IsFocused**：网格里焦点永远在网格本身
                // （所有编辑器 Focusable=false），编辑器自己永远"没焦点"。
                // 2026-11-04 刚在 TextEditor 上修过同一个坑，这里再写一遍就是重复踩。
                if (i == _activeField && _editing && !_readOnly)
                {
                    Brush.Style = SKPaintStyle.Stroke;
                    Brush.StrokeWidth = theme.CaretWidth > 0 ? theme.CaretWidth : 1f;
                    Brush.Color = theme.FocusColor;
                    canvas.DrawRect(new SKRect(_fieldLeft[i] - 2f, Bounds.Top + 1f,
                        _fieldLeft[i] + _fieldWidth[i] + 2f, Bounds.Bottom - 1f), Brush);

                    Brush.Style = SKPaintStyle.Stroke;
                    Brush.Color = theme.CaretColor;
                    float caretX = valueX + Engine.OffsetAtIndex(text, f.Cell.CaretIndex, _fontSize);
                    canvas.DrawLine(caretX, Bounds.Top + 2f, caretX, Bounds.Bottom - 2f, Brush);
                }
            }
        }

        private void ComputeLayout(TextEngine engine, float fontSize)
        {
            _fieldLeft.Clear();
            _valueLeft.Clear();
            _fieldWidth.Clear();
            float x = Bounds.Left + 4f;
            for (int i = 0; i < _fields.Count; i++)
            {
                Field f = _fields[i];
                string labelText = f.Label.Length > 0 ? f.Label + ":" : string.Empty;
                float labelW = labelText.Length > 0 ? engine.Measure(labelText, fontSize) : 0f;
                float valueW = engine.Measure(f.Cell.Text, fontSize);
                float valueX = x + labelW + 2f;
                _fieldLeft.Add(x);
                _valueLeft.Add(valueX);
                _fieldWidth.Add(labelW + 2f + valueW);
                x = x + (labelW + 2f + valueW) + 8f;
            }
        }
    }
}
