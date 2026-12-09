// 数值编辑器：整数与浮点。
//
// 它是 v1 编辑器清单里的**参考实现**——单字段编辑器一律派生 TextEditor。
// 打字的那部分（插入符、选区、IME、脏值闸门、失焦即提交）只有 TextEditor 一份实现，
// 重新写一套就是第二套插入符语义，迟早与第一套对不上。
// 数值编辑器改的是"显示成什么样"与"提交前怎么收拾文本"：
//
//   · 显示：右对齐（数值列上下对齐才好看）+ 单位后缀弱化在右侧 + 格式串。
//   · 收拾：剥掉单位与千分位 → 解析 → 钳制到区间 → 按格式串写回。
//   · 步进：↑↓ 各加一步，撞到区间边界就停在边界（不越界）。
//
// 三条口径：
//   1. 非法字符在**输入口**就拒掉，缓冲区一个字符都不变。
//      "abc" 写不进去，也就不存在"提交时才发现自己写错了"这回事。
//   2. 钳制在**提交口**做，屏幕上的数字与写回模型的值永远一致。
//      用户打了 999 而上限是 10，屏幕显示 10，模型里也是 10。
//   3. 步进是即改即见的：一步就写回模型，上层的撤销栈能记这一笔。

using System;
using System.Globalization;
using System.Text;
using SkiaSharp;

namespace OODD.Ui.Editors
{
    /// <summary>数值编辑器（整数与浮点）。</summary>
    public class NumericEditor : TextEditor
    {
        private double? _minimum;
        private double? _maximum;
        private double _step = 1d;
        private bool _isInteger;
        private string? _format;
        private bool _useThousandsSeparators;

        /// <summary>构造数值编辑器。</summary>
        /// <param name="label">属性名。</param>
        /// <param name="initialValue">初始值文本。</param>
        public NumericEditor(string label, string initialValue)
            : base(label, initialValue)
        {
            // 数值列右对齐：一列数字上下对齐才好看。左边距留给标签，右边缘留给单位。
            AlignValue = SKTextAlign.Right;
        }

        /// <summary>下界。给定时提交与步进都会把值钳制到这个下界。</summary>
        public double? Minimum
        {
            get { return _minimum; }
            set { _minimum = value; }
        }

        /// <summary>上界。给定时提交与步进都会把值钳制到这个上界。</summary>
        public double? Maximum
        {
            get { return _maximum; }
            set { _maximum = value; }
        }

        /// <summary>步长。默认 1。浮点属性通常给 0.1、0.5 这类。</summary>
        public double Step
        {
            get { return _step; }
            set { _step = value; }
        }

        /// <summary>是否是整数值。整数值不接受小数点与指数，步进也不产生小数。</summary>
        public bool IsInteger
        {
            get { return _isInteger; }
            set { _isInteger = value; }
        }

        /// <summary>格式串（如 "0.00"）。空时按不变文化的默认写法。</summary>
        public string? Format
        {
            get { return _format; }
            set { _format = value; }
        }

        /// <summary>单位后缀。非空时在值右侧画弱化后缀，值文本右对齐到后缀左边。</summary>
        public string? Unit
        {
            get { return UnitSuffix; }
            set { UnitSuffix = value; }
        }

        /// <summary>
        /// 是否按千分位分组显示（如 1234567 → "1,234,567"）。缺省 false，行为与过去一字不差。
        /// 开启后分组同时作用于显示与写回文本（屏幕与写回同源），模型层转换器剥掉组分隔符再解析；
        /// 输入口也放行逗号，让用户能直接敲/粘贴带分组的数。
        /// </summary>
        public bool UseThousandsSeparators
        {
            get { return _useThousandsSeparators; }
            set { _useThousandsSeparators = value; }
        }

        // ---------- 步进 ----------

        /// <summary>加一步。撞到上界就停在上界，返回 false（没有变化）。</summary>
        public bool StepUp()
        {
            return StepBy(_step);
        }

        /// <summary>减一步。撞到下界就停在下界，返回 false（没有变化）。</summary>
        public bool StepDown()
        {
            return StepBy(-_step);
        }

        private bool StepBy(double delta)
        {
            if (IsReadOnly) return false;

            double current = ParseNumber(StripDecorations(Text)) ?? 0d;
            double next = Clamp(current + delta);
            if (_isInteger) next = Math.Truncate(next);

            // 到头了：数字没变，就不要发写回事件。
            // 否则模型层会收到一次"值没变"的改动，撤销栈多出一笔没发生过的修改。
            if (next == current) return false;

            SetBuffer(FormatNumber(next));
            CommitValue();
            return true;
        }

        // ---------- 输入 ----------

        /// <inheritdoc />
        public override bool OnKey(KeyInfo key)
        {
            switch (key.Action)
            {
                case KeyAction.Up:
                    if (!IsEditing) return false;
                    return StepUp();
                case KeyAction.Down:
                    if (!IsEditing) return false;
                    return StepDown();
                default:
                    return base.OnKey(key);
            }
        }

        /// <inheritdoc />
        public override bool OnTextInput(string text)
        {
            if (!IsAcceptable(text)) return false;
            return base.OnTextInput(text);
        }

        /// <inheritdoc />
        public override bool OnComposition(string composing, int start, int length)
        {
            if (!IsAcceptable(composing)) return false;
            return base.OnComposition(composing, start, length);
        }

        /// <inheritdoc />
        public override bool OnCompositionCompleted(string text)
        {
            if (!IsAcceptable(text)) return false;
            return base.OnCompositionCompleted(text);
        }

        /// <summary>
        /// 这个字符能不能进缓冲区。数值编辑器只收数字、小数点、正负号，
        /// 指数记号（e/E）只有浮点收。
        ///
        /// 整条拒掉而不是逐字符过滤：逐字符过滤会让 "1a2" 变成 "12"，
        /// 用户以为自己写的是 12，实际输入的是 "1a2"——那才是真的错。
        /// </summary>
        private bool IsAcceptable(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c >= '0' && c <= '9') continue;
                if (c == '.' || c == '-' || c == '+') continue;
                if (!_isInteger && (c == 'e' || c == 'E')) continue;
                if (_useThousandsSeparators && c == ',') continue;
                return false;
            }

            return true;
        }

        // ---------- 提交 ----------

        /// <inheritdoc />
        protected override string PrepareCommitText(string text)
        {
            string cleaned = StripDecorations(text);
            double? number = ParseNumber(cleaned);

            // 解析不了就原样交出去：模型层的转换器会拒绝它，网格把错误显示出来。
            // 编辑器不自己吞错误——吞了的话用户看不到"这个值没写进去"。
            if (!number.HasValue) return cleaned;

            return FormatNumber(Clamp(number.Value));
        }

        /// <inheritdoc />
        public override void ShowValue(object? value, string displayText)
        {
            if (value == null)
            {
                base.ShowValue(value, displayText);
                return;
            }

            double? number = ToDouble(value);
            if (!number.HasValue)
            {
                base.ShowValue(value, displayText);
                return;
            }

            base.ShowValue(value, FormatNumber(number.Value));
        }

        // ---------- 收拾 ----------

        /// <summary>剥掉单位后缀与千分位分隔符，剩下的才是能解析的数值文本。</summary>
        private string StripDecorations(string text)
        {
            string result = text ?? string.Empty;

            string unit = UnitSuffix ?? string.Empty;
            if (unit.Length > 0 && result.EndsWith(unit, StringComparison.Ordinal))
            {
                result = result.Substring(0, result.Length - unit.Length);
            }

            result = RemoveThousandsSeparators(result);
            result = result.Replace(" ", string.Empty);
            return result.Trim();
        }

        /// <summary>
        /// 去掉千分位逗号。判据是"逗号后面恰好三位数字、且这三位之后不是数字"——
        /// 少了这个判据，"1,23"（欧洲写法的小数逗号）会被错当成千分位变成 123。
        /// </summary>
        private static string RemoveThousandsSeparators(string text)
        {
            if (text.IndexOf(',') < 0) return text;

            StringBuilder sb = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c != ',')
                {
                    sb.Append(c);
                    continue;
                }

                int digits = 0;
                int j = i + 1;
                while (j < text.Length && text[j] >= '0' && text[j] <= '9')
                {
                    digits++;
                    j++;
                }

                bool isGroup = digits == 3 && (j >= text.Length || text[j] < '0' || text[j] > '9');
                if (isGroup) continue;

                sb.Append(c);
            }

            return sb.ToString();
        }

        private static double? ParseNumber(string text)
        {
            if (text.Length == 0) return null;
            double value;
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return null;
            return value;
        }

        private static double? ToDouble(object value)
        {
            if (value is double d) return d;
            if (value is float f) return f;
            if (value is decimal m) return (double)m;
            try
            {
                return Convert.ToDouble(value, CultureInfo.InvariantCulture);
            }
            catch (Exception ex) when (ex is FormatException || ex is OverflowException || ex is InvalidCastException)
            {
                return null;
            }
        }

        private double Clamp(double value)
        {
            if (_minimum.HasValue && value < _minimum.Value) value = _minimum.Value;
            if (_maximum.HasValue && value > _maximum.Value) value = _maximum.Value;
            return value;
        }

        private string FormatNumber(double value)
        {
            if (_isInteger) value = Math.Truncate(value);

            string text = FormatPlain(value);
            return _useThousandsSeparators ? InsertGroupSeparators(text) : text;
        }

        private string FormatPlain(double value)
        {
            if (!string.IsNullOrEmpty(_format))
            {
                try
                {
                    return value.ToString(_format, CultureInfo.InvariantCulture);
                }
                catch (FormatException)
                {
                    // 格式串本身不合法时退回默认写法：编辑器不该因为一个格式串崩掉。
                }
            }

            return value.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// 往已格式化的不变文化数值文本的整数部分插千分位逗号（小数部分与符号不动）。
        /// 格式串已自带分组（含逗号）或科学计数法时原样返回，不叠加。
        /// </summary>
        private static string InsertGroupSeparators(string text)
        {
            if (text.IndexOf(',') >= 0) return text;
            if (text.IndexOf('e') >= 0 || text.IndexOf('E') >= 0) return text;

            int sign = text.Length > 0 && (text[0] == '-' || text[0] == '+') ? 1 : 0;
            int dot = text.IndexOf('.');
            string intPart = dot < 0 ? text.Substring(sign) : text.Substring(sign, dot - sign);
            if (intPart.Length <= 3) return text;

            string rest = dot < 0 ? string.Empty : text.Substring(dot);
            StringBuilder sb = new StringBuilder(text.Length + text.Length / 3);
            if (sign > 0) sb.Append(text[0]);

            int lead = intPart.Length % 3;
            if (lead > 0) sb.Append(intPart.Substring(0, lead));
            for (int i = lead; i < intPart.Length; i += 3)
            {
                if (sb.Length > sign) sb.Append(',');
                sb.Append(intPart.Substring(i, 3));
            }

            sb.Append(rest);
            return sb.ToString();
        }
    }
}
