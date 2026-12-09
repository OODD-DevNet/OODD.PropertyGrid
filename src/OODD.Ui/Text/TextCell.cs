// 自绘文本单元：探针里唯一需要"能打字"的东西，也是内核 L5 的最小可用形态。
//
// 三个通道分开，混在一起是自绘文本框最常见的错：
//   OnChar        —— 无输入法参与的可打印字符
//   OnKey         —— 功能键与修饰键（方向键、Backspace、Enter、Tab…）
//   Composition   —— 输入法组合区（pre-edit），只在界面上显示，不进缓冲区
//   Commit        —— 输入法提交的最终文本，一次性并入缓冲区
//
// 插入符与候选窗的定位一律走 TextEngine.OffsetAtIndex，那里用的是整形后的真实宽度。

using System;
using SkiaSharp;

namespace OODD.Ui
{
    public sealed class TextCell
    {
        private string _text = string.Empty;
        private string _composing = string.Empty;
        private string _committedText = string.Empty;

        public TextCell(string label, string initial)
        {
            Label = label;
            _text = initial ?? string.Empty;
            _committedText = _text;
            CaretIndex = _text.Length;
            SelectionAnchor = -1;
        }

        public string Label { get; }
        public string Text { get { return _text; } }
        public int CaretIndex { get; private set; }
        /// <summary>选区另一端；-1 表示没有选区。</summary>
        public int SelectionAnchor { get; private set; }
        public bool Focused { get; set; }
        public bool ReadOnly { get; set; }

        /// <summary>输入法组合区文本，仅显示用。</summary>
        public string Composing { get { return _composing; } }

        /// <summary>
        /// 值写回外层——等价于内核里的"属性 set"。只在编辑结束（Enter、焦点离开）或整值替换时发，
        /// 且只在缓冲与上次提交值真的不同时发。逐键提交是把中间态（"0."、"-"）写进对象的错法。
        /// </summary>
        public event Action<string>? Committed;

        /// <summary>任何可见状态变化都要请求重绘。</summary>
        public event Action? Changed;

        /// <summary>值区左边界与基线，由 ProbeModel 布局时写入。</summary>
        public float ValueLeft;
        /// <summary>
        /// 值区右边界（逻辑像素）。为 0 时回退到"左边界 + 主题值列宽"的旧口径，保持既有行为；
        /// 非 0 时（编辑器自绘、数值右对齐）直接当作右边缘，数值尾字符贴着它。
        /// </summary>
        public float ValueRight;
        public float Baseline;
        public float RowTop;
        public float RowHeight;
        public SKRect RowBounds = SKRect.Empty;

        public int SelectionStart
        {
            get
            {
                if (SelectionAnchor < 0) return -1;
                return Math.Min(SelectionAnchor, CaretIndex);
            }
        }

        public int SelectionEnd
        {
            get
            {
                if (SelectionAnchor < 0) return -1;
                return Math.Max(SelectionAnchor, CaretIndex);
            }
        }

        public bool HasSelection { get { return SelectionAnchor >= 0 && SelectionAnchor != CaretIndex; } }

        private void Raise()
        {
            Action? h = Changed;
            if (h != null) h();
        }

        private void Commit()
        {
            if (_text == _committedText) return;
            _committedText = _text;
            Action<string>? h = Committed;
            if (h != null) h(_text);
        }

        // ---------- 编辑操作 ----------

        public void Insert(string s)
        {
            if (ReadOnly || string.IsNullOrEmpty(s)) return;
            DeleteSelectionIfAny();
            _text = _text.Substring(0, CaretIndex) + s + _text.Substring(CaretIndex);
            CaretIndex += s.Length;
            Raise();
        }

        /// <summary>整值替换（下拉选中、宿主外部写入）。这是编辑的终点，直接提交。</summary>
        public void SetText(string value)
        {
            if (ReadOnly) return;
            _text = value ?? string.Empty;
            _composing = string.Empty;
            SelectionAnchor = -1;
            if (CaretIndex > _text.Length) CaretIndex = _text.Length;
            Raise();
            Commit();
        }

        public void SetComposing(string composing)
        {
            if (ReadOnly) return;
            _composing = composing ?? string.Empty;
            Raise();
        }

        /// <summary>输入法提交：把组合区落进缓冲区。组合区为空（直接回车确认）时等价于取消。</summary>
        public void CommitComposition(string finalText)
        {
            _composing = string.Empty;
            if (!string.IsNullOrEmpty(finalText)) Insert(finalText);
            else Raise();
        }

        public void Backspace()
        {
            if (ReadOnly) return;
            if (HasSelection) { DeleteSelectionIfAny(); }
            else if (CaretIndex > 0)
            {
                int step = (CaretIndex >= 2 && char.IsLowSurrogate(_text[CaretIndex - 1]) && char.IsHighSurrogate(_text[CaretIndex - 2])) ? 2 : 1;
                _text = _text.Remove(CaretIndex - step, step);
                CaretIndex -= step;
            }
            else return;
            Raise();
        }

        public void ForwardDelete()
        {
            if (ReadOnly) return;
            if (HasSelection) { DeleteSelectionIfAny(); }
            else if (CaretIndex < _text.Length)
            {
                int step = (CaretIndex + 1 < _text.Length && char.IsLowSurrogate(_text[CaretIndex + 1])) ? 2 : 1;
                _text = _text.Remove(CaretIndex, step);
            }
            else return;
            Raise();
        }

        private void DeleteSelectionIfAny()
        {
            if (!HasSelection) return;
            int a = SelectionStart, b = SelectionEnd;
            _text = _text.Remove(a, b - a);
            CaretIndex = a;
            SelectionAnchor = -1;
        }

        public void MoveCaret(int target, bool extend)
        {
            if (target < 0) target = 0;
            if (target > _text.Length) target = _text.Length;
            if (extend)
            {
                if (SelectionAnchor < 0) SelectionAnchor = CaretIndex;
            }
            else SelectionAnchor = -1;
            CaretIndex = target;
            Raise();
        }

        public void CaretLeft(bool extend)
        {
            int t = CaretIndex;
            if (t > 0 && char.IsLowSurrogate(_text[t - 1]) && t >= 2 && char.IsHighSurrogate(_text[t - 2])) t -= 2;
            else t = Math.Max(0, t - 1);
            MoveCaret(t, extend);
        }

        public void CaretRight(bool extend)
        {
            int t = CaretIndex;
            if (t < _text.Length)
            {
                if (t + 1 < _text.Length && char.IsLowSurrogate(_text[t + 1])) t += 2;
                else t += 1;
            }
            MoveCaret(t, extend);
        }

        public void SelectAll()
        {
            SelectionAnchor = 0;
            CaretIndex = _text.Length;
            Raise();
        }

        public string SelectedText
        {
            get { return HasSelection ? _text.Substring(SelectionStart, SelectionEnd - SelectionStart) : string.Empty; }
        }

        /// <summary>Enter/焦点离开时调用。内核里这一步要跑校验，探针只记录。</summary>
        public void EndEdit()
        {
            _composing = string.Empty;
            SelectionAnchor = -1;
            Commit();
            Raise();
        }

        /// <summary>值列对齐。数值属性用 Right——尾空格不该把右边缘推走。</summary>
        public SKTextAlign Align = SKTextAlign.Left;

        /// <summary>本单元值文本的绘制原点，由 <see cref="Layout"/> 算出。
        /// 绘制、选区底色、插入符、点击定位一律从它反推，各算各的必然错位。</summary>
        private float _originX;

        public float OriginX { get { return _originX; } }

        /// <summary>算出值文本的绘制原点。必须在任何绘制与命中测试之前调用。</summary>
        public void Layout(TextEngine engine, UiTheme theme)
        {
            float anchor;
            if (Align == SKTextAlign.Right)
            {
                anchor = ValueRight > 0f ? ValueRight : ValueLeft + theme.ValueColumnWidth;
            }
            else if (Align == SKTextAlign.Center)
            {
                anchor = ValueLeft + theme.ValueColumnWidth / 2f;
            }
            else
            {
                anchor = ValueLeft;
            }

            _originX = engine.OriginFor(_text, anchor, theme.ValueFontSize, Align);
        }

        /// <summary>点击定位。absoluteX 是相对控件表面的逻辑像素。</summary>
        public void PlaceCaretAt(TextEngine engine, float fontSize, float absoluteX, bool extend)
        {
            MoveCaret(engine.IndexAtOffset(_text, fontSize, Math.Max(0f, absoluteX - _originX)), extend);
        }

        // ---------- 绘制 ----------

        /// <summary>绘制缓冲区文本 + 组合区 + 插入符。返回插入符的绝对 x（宿主据此摆候选窗）。
        /// 画笔一律来自 <paramref name="paints"/>，本方法不分配任何 SKPaint。</summary>
        public float Draw(SKCanvas canvas, TextEngine engine, UiTheme theme, UiPaints paints, bool caretVisible)
        {
            float fontSize = theme.ValueFontSize;
            engine.Draw(canvas, Label, theme.LabelLeft, Baseline, fontSize, paints.Text);

            float caretX = _originX + engine.OffsetAtIndex(_text, CaretIndex, fontSize);

            if (HasSelection)
            {
                float sx = _originX + engine.OffsetAtIndex(_text, SelectionStart, fontSize);
                float ex = _originX + engine.OffsetAtIndex(_text, SelectionEnd, fontSize);
                canvas.DrawRect(SKRect.Create(Math.Min(sx, ex), RowTop + 2f, Math.Max(1f, Math.Abs(ex - sx)), RowHeight - 4f), paints.Fill);
            }

            // 缓冲区文本按已算好的原点左对齐绘制：对齐决策在 Layout 里，这里只执行
            float pen = engine.Draw(canvas, _text, _originX, Baseline, fontSize, SKTextAlign.Left, paints.Value);

            if (_composing.Length > 0)
            {
                pen = engine.Draw(canvas, _composing, pen, Baseline, fontSize, SKTextAlign.Left, paints.Accent);
                canvas.DrawLine(caretX, Baseline + theme.UnderlineDrop, pen, Baseline + theme.UnderlineDrop, paints.Grid);
            }

            if (Focused)
            {
                canvas.DrawRect(SKRect.Create(ValueLeft - 3f, RowTop + 1f, theme.ValueColumnWidth + 6f, RowHeight - 2f), paints.Focus);
                if (caretVisible && !ReadOnly)
                    canvas.DrawLine(caretX, RowTop + 3f, caretX, RowTop + RowHeight - 3f, paints.Caret);
            }
            return caretX;
        }
    }
}
