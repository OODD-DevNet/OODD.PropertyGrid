// 多行文本编辑器。
//
// 它是 v1 编辑器清单里**唯一不派生 TextEditor** 的一个：缓冲区是"行"的列表，
// 每行复用内核的 TextCell 存文本与行内插入符（不重写第二套插入符语义），
// 跨行导航、跨行选区、垂直滚动由本类负责。
//
// 三条硬口径（与单行 TextEditor 同源）：
//   1. 按键只改缓冲区，写回发生在 Ctrl+Enter 或失焦时——逐键提交会把 "0."、"-" 这类
//      中间态灌进对象图，多行文本还会把半成品换行写进去。
//   2. 写回过脏值闸门：缓冲区与上次提交值相同就不发事件。
//   3. 只读格拒绝输入，缓冲区一个字符都不能变。
//
// 换行语义：Enter 在缓冲里插入换行（多行编辑器，Enter 不能提交否则没法换行）；
// Ctrl+Enter 才是提交；Esc 取消；失焦提交。这条约定是单行编辑器"Enter 提交"的对应物，
// 必须钉死，否则用户不知道怎么结束编辑。

using System;
using System.Collections.Generic;
using System.Text;
using SkiaSharp;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Frame;
using OODD.Ui.Input;
using OODD.Ui.Text;

namespace OODD.Ui.Editors
{
    /// <summary>
    /// 多行文本编辑器。每行一个 <see cref="TextCell"/> 负责存储文本与行内插入符，
    /// 本类负责行号、跨行选区、垂直滚动，以及把多行缓冲拼回单个字符串写回。
    /// </summary>
    public class MultiLineTextEditor : UiValueEditor, IUiInlineEditor, IUiValueChannel, IUiCaretRectProvider
    {
        // 行模型：每行一个 TextCell（Label 恒为空，只当逐行文本单元用）。
        private readonly List<TextCell> _lines = new List<TextCell>();
        private int _activeLine;
        private int _scrollTop;
        // 选区另一端所在行与列；-1 表示没有选区。选区由本类统一管理，不依赖 TextCell 的行内选区。
        private int _anchorLine = -1;
        private int _anchorCol;
        private float _preferredCol;   // 上下移动时尽量保持的像素列
        private bool _editing;
        private bool _readOnly;
        private bool _dragging;
        private string _committedValue = string.Empty;
        private float _fontSize = 14f;
        private float _lineHeight = 18f;
        private float _textLeft;
        private UiCaretBlink? _blink;
        private bool _blinkAttached;

        private static readonly SKPaint _boxFill = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill };
        private static readonly SKPaint _selectFill = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill };

        /// <summary>构造编辑器。</summary>
        /// <param name="label">属性名，绘制时由宿主决定是否显示（本编辑器不画 label）。</param>
        /// <param name="initialValue">初始值，同时也是"上次提交值"，按 '\n' 拆成行。</param>
        public MultiLineTextEditor(string label, string initialValue)
        {
            LoadLines(initialValue ?? string.Empty);
            _committedValue = Joined();
        }

        // ---------- 行模型 ----------

        private void LoadLines(string value)
        {
            _lines.Clear();
            string[] parts = value.Split('\n');
            for (int i = 0; i < parts.Length; i++)
            {
                var cell = new TextCell(string.Empty, parts[i]);
                cell.ReadOnly = _readOnly;
                _lines.Add(cell);
            }
            if (_lines.Count == 0) _lines.Add(new TextCell(string.Empty, string.Empty));
            _activeLine = 0;
            _scrollTop = 0;
            _anchorLine = -1;
            _preferredCol = 0f;
        }

        private string Joined()
        {
            if (_lines.Count == 1) return _lines[0].Text;
            var sb = new StringBuilder();
            for (int i = 0; i < _lines.Count; i++)
            {
                if (i > 0) sb.Append('\n');
                sb.Append(_lines[i].Text);
            }
            return sb.ToString();
        }

        private TextCell Active
        {
            get { return _lines[_activeLine]; }
        }

        /// <summary>当前显示文本（取值通道）。多行用 '\n' 连接。</summary>
        public string DisplayText
        {
            get { return Joined(); }
        }

        /// <summary>是否处于编辑态。</summary>
        public bool IsEditing
        {
            get { return _editing; }
        }

        /// <summary>只读。拒绝一切输入，缓冲区不变。</summary>
        public bool IsReadOnly
        {
            get { return _readOnly; }
            set
            {
                _readOnly = value;
                for (int i = 0; i < _lines.Count; i++) _lines[i].ReadOnly = value;
            }
        }

        /// <summary>值写回宿主。已过脏值闸门，触发即代表值确实变了。</summary>
        public event Action<string>? ValueChanged;

        /// <inheritdoc />
        public void ShowValue(object? value, string displayText)
        {
            LoadLines(displayText ?? string.Empty);
            _committedValue = Joined();
        }

        // ---------- 布局 ----------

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
            _textLeft = finalRect.Left + 4f;
        }

        private int VisibleLines
        {
            get { return Math.Max(1, (int)(Bounds.Height / _lineHeight)); }
        }

        /// <summary>保证活动行在视口内——行数超出可见高度时做垂直滚动。</summary>
        private void EnsureCaretVisible()
        {
            if (Bounds.Height <= 0f) return;
            int vis = VisibleLines;
            if (_activeLine < _scrollTop) _scrollTop = _activeLine;
            else if (_activeLine >= _scrollTop + vis) _scrollTop = _activeLine - vis + 1;
            int maxScroll = Math.Max(0, _lines.Count - vis);
            if (_scrollTop > maxScroll) _scrollTop = maxScroll;
            if (_scrollTop < 0) _scrollTop = 0;
        }

        /// <inheritdoc />
        public override void Paint(SKCanvas canvas, UiTheme theme)
        {
            SyncTheme(theme);
            TextEngine engine = Engine;
            _fontSize = theme.ValueFontSize;
            _lineHeight = _fontSize + 6f;
            SKRect bounds = Bounds;

            bool modern = theme.ModernChrome;
            float radius = modern ? Math.Min(theme.CornerRadius, bounds.Height * 0.22f) : 3f;

            if (_editing)
            {
                // 编辑时画成真正的文本框：圆角填色底 + 焦点色圆角边框（与单行 TextEditor 同口径）。
                // 门控用 _editing 而不是 IsFocused——内核把焦点留在网格上，编辑器自己永远"没焦点"。
                float pad = modern ? 2f : 1.5f;
                SKRect box = new SKRect(bounds.Left + pad, bounds.Top + pad, bounds.Right - pad, bounds.Bottom - pad);
                _boxFill.Color = modern ? SKColors.White : theme.PanelColor;
                canvas.DrawRoundRect(box, radius, radius, _boxFill);

                Brush.IsAntialias = true;
                Brush.Style = SKPaintStyle.Stroke;
                Brush.StrokeWidth = 1.5f;
                Brush.Color = theme.FocusColor;
                canvas.DrawRoundRect(box, radius, radius, Brush);
            }
            else if (!IsReadOnly)
            {
                // 常态也要有输入框的样子：1px 浅色圆角边框。
                Brush.IsAntialias = true;
                Brush.Style = SKPaintStyle.Stroke;
                Brush.StrokeWidth = 1f;
                Brush.Color = modern ? theme.ToolbarBorderColor : theme.GridLineColor;
                SKRect rest = modern
                    ? new SKRect(bounds.Left + 2f, bounds.Top + 2f, bounds.Right - 2f, bounds.Bottom - 2f)
                    : new SKRect(bounds.Left + 0.5f, bounds.Top + 0.5f, bounds.Right - 0.5f, bounds.Bottom - 0.5f);
                canvas.DrawRoundRect(rest, radius, radius, Brush);
            }

            EnsureCaretVisible();
            int vis = VisibleLines;
            for (int i = _scrollTop; i < _lines.Count && i < _scrollTop + vis; i++)
            {
                float lineTop = bounds.Top + (i - _scrollTop) * _lineHeight;
                float baseline = lineTop + (_lineHeight + _fontSize * 0.7f) * 0.5f;
                TextCell cell = _lines[i];

                cell.ValueLeft = _textLeft;
                cell.Align = SKTextAlign.Left;
                cell.Layout(engine, theme);

                DrawLineSelection(canvas, engine, theme, i, lineTop);

                Brush.Style = SKPaintStyle.Fill;
                Brush.Color = theme.ValueColor;
                engine.Draw(canvas, cell.Text, cell.OriginX, baseline, _fontSize, SKTextAlign.Left, Brush);

                if (i == _activeLine && _editing && !IsReadOnly && (!_blinkAttached || _blink!.CaretVisible))
                {
                    float caretX = cell.OriginX + engine.OffsetAtIndex(cell.Text, cell.CaretIndex, _fontSize);
                    Brush.Style = SKPaintStyle.Stroke;
                    Brush.StrokeWidth = theme.CaretWidth > 0f ? theme.CaretWidth : 1f;
                    Brush.Color = theme.CaretColor;
                    canvas.DrawLine(caretX, lineTop + 2f, caretX, lineTop + _lineHeight - 2f, Brush);
                }
            }
        }

        /// <summary>绘制某一行内的选区高亮（跨行选区由本方法按归一化范围逐行算出）。</summary>
        private void DrawLineSelection(SKCanvas canvas, TextEngine engine, UiTheme theme, int line, float lineTop)
        {
            if (_anchorLine < 0) return;
            int cLine = _activeLine;
            int cCol = Active.CaretIndex;
            int aLine = _anchorLine;
            int aCol = _anchorCol;
            int lo = (aLine < cLine || (aLine == cLine && aCol <= cCol)) ? aLine : cLine;
            int hi = (aLine < cLine || (aLine == cLine && aCol <= cCol)) ? cLine : aLine;
            if (line < lo || line > hi) return;

            int start, end;
            if (lo == hi)
            {
                start = Math.Min(aCol, cCol);
                end = Math.Max(aCol, cCol);
                if (start == end) return;
            }
            else if (line == lo)
            {
                start = (aLine == lo) ? aCol : 0;
                end = _lines[line].Text.Length;
            }
            else if (line == hi)
            {
                start = 0;
                end = (cLine == hi) ? cCol : _lines[line].Text.Length;
            }
            else
            {
                start = 0;
                end = _lines[line].Text.Length;
            }

            if (start >= end) return;
            TextCell cell = _lines[line];
            float sx = cell.OriginX + engine.OffsetAtIndex(cell.Text, start, _fontSize);
            float ex = cell.OriginX + engine.OffsetAtIndex(cell.Text, end, _fontSize);
            _selectFill.Color = theme.SelectionColor;
            canvas.DrawRect(new SKRect(Math.Min(sx, ex), lineTop + 2f, Math.Max(sx, ex), lineTop + _lineHeight - 2f), _selectFill);
        }

        /// <inheritdoc />
        public SKRect CaretLogicalRect
        {
            get
            {
                SKRect bounds = Bounds;
                if (IsReadOnly || bounds.Height <= 0f) return SKRect.Empty;
                TextEngine engine = Engine;
                _fontSize = Theme.ValueFontSize;
                _lineHeight = _fontSize + 6f;
                int vis = VisibleLines;
                if (_activeLine < _scrollTop || _activeLine >= _scrollTop + vis) return SKRect.Empty;

                TextCell cell = Active;
                cell.ValueLeft = _textLeft;
                cell.Align = SKTextAlign.Left;
                cell.Layout(engine, Theme);

                float x = cell.OriginX + engine.OffsetAtIndex(cell.Text, cell.CaretIndex, _fontSize);
                float lineTop = bounds.Top + (_activeLine - _scrollTop) * _lineHeight;
                return new SKRect(x - 1f, lineTop, x + 1f, lineTop + _lineHeight);
            }
        }

        // ---------- 选区与移动 ----------

        private bool HasSelection
        {
            get { return _anchorLine >= 0 && !(_anchorLine == _activeLine && _anchorCol == Active.CaretIndex); }
        }

        private void ClearAnchor()
        {
            _anchorLine = -1;
        }

        private void EnsureAnchor()
        {
            if (_anchorLine < 0)
            {
                _anchorLine = _activeLine;
                _anchorCol = Active.CaretIndex;
            }
        }

        /// <summary>
        /// 把插入符移到 (line, col)。extend 为 true 时维护选区另一端（首次扩展前先把另一端钉在当前位置）。
        /// 每次移动都刷新"偏好像素列"，上下移动据此尽量保持水平位置。
        /// </summary>
        private void MoveCaretTo(int line, int col, bool extend)
        {
            if (extend) EnsureAnchor();
            else ClearAnchor();

            _activeLine = line;
            TextCell cell = Active;
            if (col < 0) col = 0;
            if (col > cell.Text.Length) col = cell.Text.Length;
            cell.MoveCaret(col, false);
            _preferredCol = Engine.OffsetAtIndex(cell.Text, col, _fontSize);
            EnsureCaretVisible();
        }

        private static int LeftCol(string text, int idx)
        {
            if (idx <= 0) return 0;
            if (idx >= 2 && char.IsLowSurrogate(text[idx - 1]) && char.IsHighSurrogate(text[idx - 2])) return idx - 2;
            return idx - 1;
        }

        private static int RightCol(string text, int idx)
        {
            if (idx >= text.Length) return text.Length;
            if (idx + 1 < text.Length && char.IsLowSurrogate(text[idx + 1])) return idx + 2;
            return idx + 1;
        }

        // ---------- 编辑动作 ----------

        private void InsertNewline()
        {
            string text = Active.Text;
            int idx = Active.CaretIndex;
            string left = text.Substring(0, idx);
            string right = text.Substring(idx);

            Active.SetText(left);
            var newCell = new TextCell(string.Empty, right);
            newCell.ReadOnly = _readOnly;
            _lines.Insert(_activeLine + 1, newCell);
            MoveCaretTo(_activeLine + 1, 0, false);
        }

        private void JoinWithPreviousLine()
        {
            int prev = _activeLine - 1;
            int joinPos = _lines[prev].Text.Length;
            _lines[prev].SetText(_lines[prev].Text + Active.Text);
            _lines.RemoveAt(_activeLine);
            MoveCaretTo(prev, joinPos, false);
        }

        private void JoinWithNextLine()
        {
            int next = _activeLine + 1;
            Active.SetText(Active.Text + _lines[next].Text);
            _lines.RemoveAt(next);
        }

        /// <summary>删除当前跨行/行内选区，插入符落到选区起点。</summary>
        private void DeleteSelection()
        {
            if (!HasSelection) return;
            int cLine = _activeLine;
            int cCol = Active.CaretIndex;
            int aLine = _anchorLine;
            int aCol = _anchorCol;

            int loLine = aLine < cLine ? aLine : cLine;
            int loCol = aLine < cLine ? aCol : cCol;
            int hiLine = aLine < cLine ? cLine : aLine;
            int hiCol = aLine < cLine ? cCol : aCol;

            if (loLine == hiLine)
            {
                TextCell cell = _lines[loLine];
                cell.SetText(cell.Text.Remove(loCol, hiCol - loCol));
                MoveCaretTo(loLine, loCol, false);
                return;
            }

            string merged = _lines[loLine].Text.Substring(0, loCol) + _lines[hiLine].Text.Substring(hiCol);
            _lines.RemoveRange(loLine + 1, hiLine - loLine);
            _lines[loLine].SetText(merged);
            MoveCaretTo(loLine, loCol, false);
        }

        // ---------- 输入 ----------

        private void SetEditing(bool value)
        {
            if (_editing == value) return;
            _editing = value;
            UpdateBlink();
        }

        private void UpdateBlink()
        {
            UiRoot? root = Context.Root;
            UiAnimationClock? clock = root?.Frames.Clock;

            if (_editing && !IsReadOnly)
            {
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

        /// <summary>进入编辑态。宿主识别 F2 时直接调它比走归一化输入更稳。</summary>
        public void BeginEdit()
        {
            if (IsReadOnly) return;
            SetEditing(true);
        }

        /// <inheritdoc />
        public virtual bool OnKey(KeyInfo key)
        {
            // Ctrl+Enter 提交（多行编辑器里 Enter 被换行占用，提交只能靠 Ctrl+Enter 或失焦）。
            if (key.Control && key.Action == KeyAction.Enter)
            {
                if (!_editing) return false;
                CommitEdit();
                return true;
            }

            switch (key.Action)
            {
                case UiEditKey.Action:
                    if (IsReadOnly) return false;
                    BeginEdit();
                    return true;
                case KeyAction.Enter:
                    if (!_editing) return false;
                    InsertNewline();
                    return true;
                case KeyAction.Escape:
                    if (!_editing) return false;
                    CancelEdit();
                    return true;
                case KeyAction.Backspace:
                    if (!_editing || IsReadOnly) return false;
                    if (HasSelection) { DeleteSelection(); return true; }
                    if (Active.CaretIndex > 0) { Active.Backspace(); MoveCaretTo(_activeLine, Active.CaretIndex, false); }
                    else if (_activeLine > 0) JoinWithPreviousLine();
                    return true;
                case KeyAction.Delete:
                    if (!_editing || IsReadOnly) return false;
                    if (HasSelection) { DeleteSelection(); return true; }
                    if (Active.CaretIndex < Active.Text.Length) { Active.ForwardDelete(); MoveCaretTo(_activeLine, Active.CaretIndex, false); }
                    else if (_activeLine < _lines.Count - 1) JoinWithNextLine();
                    return true;
                case KeyAction.Left:
                    if (!_editing) return false;
                    if (Active.CaretIndex > 0) MoveCaretTo(_activeLine, LeftCol(Active.Text, Active.CaretIndex), key.Shift);
                    else if (_activeLine > 0) MoveCaretTo(_activeLine - 1, _lines[_activeLine - 1].Text.Length, key.Shift);
                    else MoveCaretTo(0, 0, key.Shift);
                    return true;
                case KeyAction.Right:
                    if (!_editing) return false;
                    if (Active.CaretIndex < Active.Text.Length) MoveCaretTo(_activeLine, RightCol(Active.Text, Active.CaretIndex), key.Shift);
                    else if (_activeLine < _lines.Count - 1) MoveCaretTo(_activeLine + 1, 0, key.Shift);
                    else MoveCaretTo(_activeLine, Active.Text.Length, key.Shift);
                    return true;
                case KeyAction.Up:
                    if (!_editing) return false;
                    if (key.Shift) EnsureAnchor(); else ClearAnchor();
                    if (_activeLine > 0)
                    {
                        int line = _activeLine - 1;
                        int col = Engine.IndexAtOffset(_lines[line].Text, _fontSize, _preferredCol);
                        MoveCaretTo(line, col, key.Shift);
                    }
                    else MoveCaretTo(0, 0, key.Shift);
                    return true;
                case KeyAction.Down:
                    if (!_editing) return false;
                    if (key.Shift) EnsureAnchor(); else ClearAnchor();
                    if (_activeLine < _lines.Count - 1)
                    {
                        int line = _activeLine + 1;
                        int col = Engine.IndexAtOffset(_lines[line].Text, _fontSize, _preferredCol);
                        MoveCaretTo(line, col, key.Shift);
                    }
                    else MoveCaretTo(_activeLine, Active.Text.Length, key.Shift);
                    return true;
                case KeyAction.Home:
                    if (!_editing) return false;
                    if (key.Shift) EnsureAnchor(); else ClearAnchor();
                    MoveCaretTo(_activeLine, 0, key.Shift);
                    return true;
                case KeyAction.End:
                    if (!_editing) return false;
                    if (key.Shift) EnsureAnchor(); else ClearAnchor();
                    MoveCaretTo(_activeLine, Active.Text.Length, key.Shift);
                    return true;
                default:
                    return false;
            }
        }

        /// <inheritdoc />
        public virtual bool OnPointerDown(PointerPoint point)
        {
            PlaceCaretAt(point.X, point.Y, false);
            _dragging = true;
            if (!IsReadOnly) SetEditing(true);
            return true;
        }

        /// <inheritdoc />
        public virtual bool OnPointerMove(PointerPoint point)
        {
            if (!_dragging) return false;
            PlaceCaretAt(point.X, point.Y, true);
            return true;
        }

        /// <inheritdoc />
        public virtual bool OnPointerUp(PointerPoint point)
        {
            if (!_dragging) return false;
            _dragging = false;
            return true;
        }

        /// <inheritdoc />
        public virtual void OnPointerCaptureLost()
        {
            _dragging = false;
        }

        /// <summary>
        /// 点击/拖选定位。先按 y 决定落在哪一行（结合滚动偏移），再按 x 在该行内落列。
        /// 拖选（extend）维护跨行选区。
        /// </summary>
        private void PlaceCaretAt(float x, float y, bool extend)
        {
            if (Bounds.Height <= 0f) return;
            int line = _scrollTop + (int)((y - Bounds.Top) / _lineHeight);
            if (line < 0) line = 0;
            if (line >= _lines.Count) line = _lines.Count - 1;

            TextCell cell = _lines[line];
            cell.ValueLeft = _textLeft;
            cell.Align = SKTextAlign.Left;
            cell.Layout(Engine, Theme);
            int col = Engine.IndexAtOffset(cell.Text, _fontSize, Math.Max(0f, x - cell.OriginX));
            MoveCaretTo(line, col, extend);
        }

        /// <inheritdoc />
        public virtual bool OnTextInput(string text)
        {
            if (IsReadOnly || string.IsNullOrEmpty(text)) return false;
            SetEditing(true);
            if (HasSelection) DeleteSelection();
            Active.Insert(text);
            MoveCaretTo(_activeLine, Active.CaretIndex, false);
            return true;
        }

        /// <inheritdoc />
        public virtual bool OnComposition(string composing, int start, int length)
        {
            if (IsReadOnly) return false;
            SetEditing(true);
            Active.SetComposing(composing);
            return true;
        }

        /// <inheritdoc />
        public virtual bool OnCompositionCompleted(string text)
        {
            if (IsReadOnly) return false;
            SetEditing(true);
            Active.CommitComposition(text);
            MoveCaretTo(_activeLine, Active.CaretIndex, false);
            return true;
        }

        // ---------- 提交 ----------

        /// <inheritdoc />
        protected override void OnFocusOut()
        {
            CommitValue();
            SetEditing(false);
            _dragging = false;
        }

        /// <summary>
        /// 提交缓冲区。脏值闸门：与上次提交值相同就不发事件。
        /// 提交前的换行就是缓冲区里的真实换行——用户敲的换行必须原样写回，不能丢。
        /// </summary>
        protected void CommitValue()
        {
            string value = Joined();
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

        /// <summary>取消编辑：缓冲区回到上次提交值（按行还原），不发写回事件。</summary>
        public bool CancelEdit()
        {
            if (!_editing) return false;
            LoadLines(_committedValue);
            SetEditing(false);
            return true;
        }
    }
}
