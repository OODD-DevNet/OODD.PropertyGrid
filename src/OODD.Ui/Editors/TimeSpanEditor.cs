// 时间跨度编辑器：TimeSpan。
//
// 派生自 TextEditor。这里改的是"显示成什么样"与"提交前怎么收拾文本"：
//
//   · 显示：可读格式。默认用 .NET 的常量格式（"3.00:00:00"），
//     也认人写的 "1d2h30m"——那才是"运行时长"该有的样子。
//   · 收拾：把各种写法归一成同一个格式，写回模型的值因此永远是一个口径。
//   · 步进：↑↓ 按一个单位加减（默认一小时）。
//
// 为什么不让编辑器自己转换类型：编辑器只交文本，翻译成 TimeSpan 是模型层的事
// （PropertyValueConverter）。编辑器只保证"交出去的文本是模型接得住的那一种"。

using System;
using System.Globalization;
using SkiaSharp;

namespace OODD.Ui.Editors
{
    /// <summary>时间跨度编辑器。</summary>
    public class TimeSpanEditor : TextEditor
    {
        private string _format = "c";
        private TimeSpan _step = TimeSpan.FromHours(1);

        /// <summary>构造时间跨度编辑器。</summary>
        /// <param name="label">属性名。</param>
        /// <param name="initialValue">初始值文本。</param>
        public TimeSpanEditor(string label, string initialValue)
            : base(label, initialValue)
        {
            AlignValue = SKTextAlign.Right;
        }

        /// <summary>显示与写回用的格式串。默认 "c"（.NET 的常量格式）。</summary>
        public string Format
        {
            get { return _format; }
            set { _format = string.IsNullOrEmpty(value) ? "c" : value; }
        }

        /// <summary>步进单位。默认一小时。</summary>
        public TimeSpan Step
        {
            get { return _step; }
            set { _step = value; }
        }

        /// <summary>当前值。解析不了时返回 null。</summary>
        public TimeSpan? CurrentTimeSpan
        {
            get { return TryParseSpan(Text, out TimeSpan value) ? value : (TimeSpan?)null; }
        }

        // ---------- 步进 ----------

        /// <summary>加一个步进单位。撞到上界就停住，返回 false（没有变化）。</summary>
        public bool StepUp()
        {
            return StepBy(_step);
        }

        /// <summary>减一个步进单位。撞到下界就停住，返回 false（没有变化）。</summary>
        public bool StepDown()
        {
            return StepBy(-_step);
        }

        private bool StepBy(TimeSpan delta)
        {
            if (IsReadOnly) return false;

            if (!TryParseSpan(Text, out TimeSpan current)) current = TimeSpan.Zero;

            TimeSpan next;
            try
            {
                next = current + delta;
            }
            catch (OverflowException)
            {
                return false;
            }

            if (next == current) return false;

            SetBuffer(FormatValue(next));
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

        /// <summary>
        /// 这个字符能不能进缓冲区。数字、冒号、点、天/时/分/秒的单位字母都要，
        /// 其余（尤其是空格）一律拒——"1 h"这种写法看起来没问题，
        /// 但模型层解析不了，写回去只会得到一句"不是合法的时间跨度"。
        /// </summary>
        private static bool IsAcceptable(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c >= '0' && c <= '9') continue;
                if (c == ':' || c == '.') continue;
                if (c == 'd' || c == 'h' || c == 'm' || c == 's') continue;
                return false;
            }

            return true;
        }

        // ---------- 提交 ----------

        /// <inheritdoc />
        protected override string PrepareCommitText(string text)
        {
            if (!TryParseSpan(text, out TimeSpan value)) return text.Trim();
            return FormatValue(value);
        }

        /// <inheritdoc />
        public override void ShowValue(object? value, string displayText)
        {
            if (value is TimeSpan span)
            {
                base.ShowValue(value, FormatValue(span));
                return;
            }

            base.ShowValue(value, displayText);
        }

        // ---------- 收拾 ----------

        private string FormatValue(TimeSpan value)
        {
            return value.ToString(_format, CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// 解析时间跨度。先试人写的 "1d2h30m"，再试 .NET 的标准写法。
        /// 人写的写法放在前面：它更具体，"1d"不会被标准解析当成 "1 天 00:00:00" 之外的任何东西。
        /// </summary>
        private static bool TryParseSpan(string text, out TimeSpan value)
        {
            string trimmed = (text ?? string.Empty).Trim();
            value = TimeSpan.Zero;
            if (trimmed.Length == 0) return false;

            if (TryParseHuman(trimmed, out value)) return true;

            return TimeSpan.TryParse(trimmed, out value);
        }

        /// <summary>
        /// 解析 "1d2h30m15s" 这种写法。
        /// 每一位是"数字 + 单位"，单位取 d/h/m/s。缺单位就是非法——
        /// "1d2" 这种写法在两种读法里都不是同一个东西，不猜。
        /// </summary>
        private static bool TryParseHuman(string text, out TimeSpan value)
        {
            value = TimeSpan.Zero;
            if (text.Length == 0) return false;

            double days = 0d;
            double hours = 0d;
            double minutes = 0d;
            double seconds = 0d;
            bool any = false;

            int i = 0;
            while (i < text.Length)
            {
                int start = i;
                while (i < text.Length && text[i] >= '0' && text[i] <= '9') i++;
                if (i == start || i >= text.Length) return false;

                double number;
                if (!double.TryParse(text.Substring(start, i - start), NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out number))
                {
                    return false;
                }

                char unit = text[i];
                i++;
                switch (unit)
                {
                    case 'd': days = number; break;
                    case 'h': hours = number; break;
                    case 'm': minutes = number; break;
                    case 's': seconds = number; break;
                    default: return false;
                }

                any = true;
            }

            if (!any) return false;

            try
            {
                value = TimeSpan.FromDays(days) + TimeSpan.FromHours(hours)
                      + TimeSpan.FromMinutes(minutes) + TimeSpan.FromSeconds(seconds);
            }
            catch (OverflowException)
            {
                return false;
            }

            return true;
        }
    }
}
