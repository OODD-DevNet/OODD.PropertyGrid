// 语义化时长编辑器：TimeSpan 的友好中文表示。
//
// 派生自 TextEditor。与 TimeSpanEditor（"c" 常量格式 + "1d2h30m" 写法）的区别：
// 这里把值显示成"1天2小时3分4秒"这种人话，输入也优先认这种写法，
// 同时兼容 "1d2h30m" 与 .NET 标准写法，方便从别处粘贴。
//
// 底层值仍是 TimeSpan——时长就是时间跨度，不另立类型。编辑器只管文本口径：
//   · 显示：友好中文（"1天2小时3分4秒"）。
//   · 提交：先把各种写法归一成 "c" 常量格式再交模型，PropertyValueConverter 才接得住；
//     模型回显时再走 ShowValue 翻译成中文，所以单元格看到的永远是中文，写入模型的永远是常量格式。
//   · 步进：↑↓ 按一个单位加减（默认一小时）。
//
// 为什么不让编辑器自己转换类型：编辑器只交文本，翻译成 TimeSpan 是模型层的事
// （PropertyValueConverter）。编辑器只保证"交出去的文本是模型接得住的那一种"。

using System;
using System.Globalization;
using System.Text;
using SkiaSharp;

namespace OODD.Ui.Editors
{
    /// <summary>语义化时长编辑器（TimeSpan 的友好中文表示）。</summary>
    public class DurationEditor : TextEditor
    {
        private TimeSpan _step = TimeSpan.FromHours(1);

        /// <summary>构造语义化时长编辑器。</summary>
        /// <param name="label">属性名。</param>
        /// <param name="initialValue">初始值文本。</param>
        public DurationEditor(string label, string initialValue)
            : base(label, initialValue)
        {
            AlignValue = SKTextAlign.Right;
        }

        /// <summary>步进单位。默认一小时。</summary>
        public TimeSpan Step
        {
            get { return _step; }
            set { _step = value; }
        }

        /// <summary>当前值。解析不了时返回 null。</summary>
        public TimeSpan? CurrentDuration
        {
            get { return TryParseDuration(Text, out TimeSpan value) ? value : (TimeSpan?)null; }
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

            if (!TryParseDuration(Text, out TimeSpan current)) current = TimeSpan.Zero;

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

            SetBuffer(FormatDuration(next));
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
        /// 这个字符能不能进缓冲区。数字、冒号、点，以及天/时/分/秒（中文或 d/h/m/s 缩写）都要，
        /// 空格也放行进得来（粘贴 "1 天 2 小时" 这类写法），其余一律拒——
        /// 模型层只认归一成 "c" 之后的常量格式，写回去不会得到"不是合法的时间跨度"。
        /// </summary>
        private static bool IsAcceptable(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c >= '0' && c <= '9') continue;
                if (c == ':' || c == '.' || c == ' ') continue;
                if (c == '天' || c == '小' || c == '时' || c == '分' || c == '秒') continue;
                if (c == 'd' || c == 'h' || c == 'm' || c == 's') continue;
                return false;
            }

            return true;
        }

        // ---------- 提交 ----------

        /// <inheritdoc />
        protected override string PrepareCommitText(string text)
        {
            // 归一成 "c" 常量格式：模型层 PropertyValueConverter 只接这种写法。
            if (!TryParseDuration(text, out TimeSpan value)) return text.Trim();
            return value.ToString("c", CultureInfo.InvariantCulture);
        }

        /// <inheritdoc />
        public override void ShowValue(object? value, string displayText)
        {
            if (value is TimeSpan span)
            {
                base.ShowValue(value, FormatDuration(span));
                return;
            }

            base.ShowValue(value, displayText);
        }

        // ---------- 收拾 ----------

        /// <summary>把 TimeSpan 翻成友好中文："1天2小时3分4秒"。零值的分量省略，但秒永远在。</summary>
        internal static string FormatDuration(TimeSpan value)
        {
            var builder = new StringBuilder();
            if (value.Days != 0)
            {
                builder.Append(value.Days).Append('天');
            }

            builder.Append(value.Hours).Append("小时");
            builder.Append(value.Minutes).Append('分');
            builder.Append(value.Seconds).Append('秒');
            return builder.ToString();
        }

        /// <summary>
        /// 解析时长。先试友好中文 / 缩写写法（"1天2小时3分4秒"、"1d2h30m15s"），再试 .NET 标准写法。
        /// 人写的写法放在前面：它更具体，不会被标准解析误读。
        /// </summary>
        internal static bool TryParseDuration(string text, out TimeSpan value)
        {
            string trimmed = (text ?? string.Empty).Trim();
            value = TimeSpan.Zero;
            if (trimmed.Length == 0) return false;

            if (TryParseUnits(trimmed, out value)) return true;

            return TimeSpan.TryParse(trimmed, CultureInfo.InvariantCulture, out value);
        }

        private static bool IsUnitChar(char c)
        {
            return c == '天' || c == '小' || c == '时' || c == '分' || c == '秒'
                || c == 'd' || c == 'h' || c == 'm' || c == 's';
        }

        /// <summary>
        /// 解析 "数字+单位" 的拼接串，中文与缩写共用一条扫描：
        /// 单位取 天/d、小时/时/h、分/m、秒/s。每一位必须有单位，否则非法——
        /// "1天2" 这种写法在两种读法里都不是同一个东西，不猜。
        /// </summary>
        private static bool TryParseUnits(string text, out TimeSpan value)
        {
            value = TimeSpan.Zero;
            double days = 0d;
            double hours = 0d;
            double minutes = 0d;
            double seconds = 0d;
            bool any = false;

            int i = 0;
            while (i < text.Length)
            {
                if (text[i] == ' ')
                {
                    i++;
                    continue;
                }

                if (text[i] < '0' || text[i] > '9') return false;

                int start = i;
                while (i < text.Length && text[i] >= '0' && text[i] <= '9') i++;
                if (!double.TryParse(text.Substring(start, i - start), NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out double number))
                {
                    return false;
                }

                int ustart = i;
                while (i < text.Length && IsUnitChar(text[i])) i++;
                string unit = text.Substring(ustart, i - ustart);
                if (unit.Length == 0) return false;

                if (unit.Contains("天") || unit == "d") days += number;
                else if (unit.Contains("小") || unit.Contains("时") || unit == "h") hours += number;
                else if (unit.Contains("分") || unit == "m") minutes += number;
                else if (unit.Contains("秒") || unit == "s") seconds += number;
                else return false;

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
