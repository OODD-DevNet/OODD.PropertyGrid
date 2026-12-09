// 复选编辑器：布尔 + 三态。
//
// 三态不是花活：可空布尔属性（bool?）在属性网格里必须有"不确定"这一档，
// 否则模型里的 null 会被当成 false 显示，用户看不出"这属性没设"。
//
// 循环顺序：两态 false→true→false；三态 false→true→null→false。

using System;
using SkiaSharp;
using OODD.Ui.Input;

namespace OODD.Ui.Editors
{
    /// <summary>复选编辑器：布尔与三态。</summary>
    public sealed class CheckBoxEditor : UiValueEditor, IUiKeyHandler, IUiPointerHandler, IUiTextInputHandler
    {
        private bool? _value = false;

        /// <summary>构造编辑器。</summary>
        public CheckBoxEditor()
        {
        }

        /// <summary>构造编辑器并给定初值。</summary>
        public CheckBoxEditor(bool? initialValue, bool tristate)
        {
            _value = initialValue;
            Tristate = tristate;
        }

        /// <summary>是否三态。为 false 时只有开/关两档。</summary>
        public bool Tristate { get; set; }

        /// <summary>当前值。null 表示不确定（三态的第三档）。</summary>
        public bool? Value
        {
            get { return _value; }
            set { _value = value; }
        }

        /// <summary>值写回宿主。已过脏值闸门，触发即代表值确实变了。</summary>
        public event Action<bool?>? ValueChanged;

        /// <inheritdoc />
        public override SKSize Measure(SKSize available)
        {
            float size = 16f;
            float width = available.Width < 24f ? available.Width : 24f;
            return new SKSize(width, size);
        }

        /// <inheritdoc />
        public override void Arrange(SKRect finalRect)
        {
            Bounds = finalRect;
        }

        /// <inheritdoc />
        public override void Paint(SKCanvas canvas, UiTheme theme)
        {
            SyncTheme(theme);
            SKRect bounds = Bounds;
            float size = bounds.Height - 8f;
            if (size > 16f) size = 16f;
            if (size < 8f) size = 8f;

            float left = bounds.Left + 4f;
            float top = bounds.Top + (bounds.Height - size) * 0.5f;
            SKRect box = new SKRect(left, top, left + size, top + size);

            bool modern = theme.ModernChrome;
            bool on = _value == true;
            bool indeterminate = _value == null;

            // HandyControl 风格：选中态 = 主题蓝实心圆角方块 + 白色对勾；
            // 未选态 = 白底灰边空框。旧主题保持原样（黑框黑勾），零回归。
            if (modern)
            {
                bool filled = on || indeterminate;
                Brush.Style = SKPaintStyle.Fill;
                Brush.Color = !IsEnabled
                    ? theme.UnknownColor
                    : (filled ? theme.AccentColor : SKColors.White);
                canvas.DrawRoundRect(box, 3f, 3f, Brush);

                Brush.Style = SKPaintStyle.Stroke;
                Brush.StrokeWidth = 1f;
                Brush.Color = !IsEnabled
                    ? theme.UnknownColor
                    : (filled ? theme.AccentColor : new SKColor(180, 194, 210));
                canvas.DrawRoundRect(box, 3f, 3f, Brush);

                Brush.Style = SKPaintStyle.Stroke;
                Brush.StrokeWidth = 2f;
                Brush.Color = SKColors.White;
            }
            else
            {
                Brush.Style = SKPaintStyle.Stroke;
                Brush.StrokeWidth = 1.5f;
                Brush.Color = IsEnabled ? theme.ValueColor : theme.UnknownColor;
                canvas.DrawRect(box, Brush);
                Brush.StrokeWidth = 2f;
            }

            if (on)
            {
                // 对勾：两段线，不走路径，绘制热路径里不新建对象。
                canvas.DrawLine(box.Left + size * 0.22f, box.Top + size * 0.52f,
                    box.Left + size * 0.42f, box.Top + size * 0.74f, Brush);
                canvas.DrawLine(box.Left + size * 0.42f, box.Top + size * 0.74f,
                    box.Left + size * 0.78f, box.Top + size * 0.26f, Brush);
            }
            else if (indeterminate)
            {
                // 不确定：一条横杠。
                canvas.DrawLine(box.Left + size * 0.24f, box.Top + size * 0.5f,
                    box.Left + size * 0.76f, box.Top + size * 0.5f, Brush);
            }

            if (IsFocused)
            {
                Brush.StrokeWidth = theme.CaretWidth > 0f ? theme.CaretWidth : 1f;
                Brush.Color = theme.FocusColor;
                canvas.DrawRect(new SKRect(bounds.Left + 0.5f, bounds.Top + 0.5f,
                    bounds.Right - 0.5f, bounds.Bottom - 0.5f), Brush);
            }
        }

        // ---------- 输入 ----------

        /// <inheritdoc />
        public bool OnKey(KeyInfo key)
        {
            // 归一化输入里没有独立的 Space 动作：空格是可打印字符，走文本输入那条路。
            return false;
        }

        /// <inheritdoc />
        public bool OnPointerDown(PointerPoint point)
        {
            return Toggle();
        }

        /// <inheritdoc />
        public bool OnPointerMove(PointerPoint point)
        {
            return false;
        }

        /// <inheritdoc />
        public bool OnPointerUp(PointerPoint point)
        {
            return false;
        }

        /// <summary>捕获丢失：复选没有拖动状态，丢弃即可。</summary>
        public void OnPointerCaptureLost()
        {
        }

        /// <inheritdoc />
        public bool OnTextInput(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            // 空格是复选的切换键；归一化输入里没有独立的 Space 动作，字符走这条路。
            if (text.IndexOf(' ') < 0) return false;
            return Toggle();
        }

        /// <inheritdoc />
        public bool OnComposition(string composing, int start, int length)
        {
            return false;
        }

        /// <inheritdoc />
        public bool OnCompositionCompleted(string text)
        {
            return false;
        }

        /// <summary>切到下一档并写回。值没变就不发事件。</summary>
        private bool Toggle()
        {
            if (!IsEnabled) return false;

            bool? next;
            if (Tristate)
            {
                if (_value == false) next = true;
                else if (_value == true) next = null;
                else next = false;
            }
            else
            {
                next = !(_value ?? false);
            }

            if (next == _value) return false;
            _value = next;
            Action<bool?>? handler = ValueChanged;
            if (handler != null) handler(next);
            RaiseValueCommitted();
            return true;
        }
    }
}
