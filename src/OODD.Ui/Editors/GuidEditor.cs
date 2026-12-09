// GUID 编辑器。
//
// 派生自 TextEditor。改的是"显示成什么样"与"提交前怎么收拾文本"：
//
//   · 显示：规范化写法（大写、带连字符的 D 格式）。
//     模型里存的是 Guid，与显示成什么样无关；但屏幕上摆一个
//     "6f9619ff-8b86-d011-b42d-00cf4fc964ff" 谁也看不出哪段是版本号。
//   · 收拾：能解析就归一成规范写法，解析不了就原样交出去让模型层报错。
//   · 输入：非十六进制字符就地拒掉。GUID 的字符集是封闭的，
//     让用户敲进去一个 "z"，只会得到一句"不是合法的 Guid"。

using System;
using System.Globalization;
using SkiaSharp;

namespace OODD.Ui.Editors
{
    /// <summary>GUID 编辑器。</summary>
    public class GuidEditor : TextEditor
    {
        /// <summary>构造 GUID 编辑器。</summary>
        /// <param name="label">属性名。</param>
        /// <param name="initialValue">初始值文本。</param>
        public GuidEditor(string label, string initialValue)
            : base(label, initialValue)
        {
            AlignValue = SKTextAlign.Left;
        }

        /// <summary>当前值。解析不了时返回 null。</summary>
        public Guid? CurrentGuid
        {
            get { return Guid.TryParse(Text, out Guid value) ? value : (Guid?)null; }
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
        /// 这个字符能不能进缓冲区。GUID 只由十六进制数字与连字符组成。
        /// </summary>
        private static bool IsAcceptable(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c >= '0' && c <= '9') continue;
                if (c >= 'a' && c <= 'f') continue;
                if (c >= 'A' && c <= 'F') continue;
                if (c == '-' || c == '{' || c == '}') continue;
                return false;
            }

            return true;
        }

        /// <inheritdoc />
        protected override string PrepareCommitText(string text)
        {
            // 一次性求值：同一句里既写 "text ?? string.Empty" 又写 "text.Trim()"，
            // 编译器按前者的口径认为 text 可能为 null，后半句就成了 CS8602。
            // 缓冲区文本按契约不会为 null，但归一化这里仍走一遍空串兜底，不给警告留口子。
            string trimmed = (text ?? string.Empty).Trim();
            if (!Guid.TryParse(trimmed, out Guid value)) return trimmed;
            return FormatValue(value);
        }

        /// <inheritdoc />
        public override void ShowValue(object? value, string displayText)
        {
            if (value is Guid guid)
            {
                base.ShowValue(value, FormatValue(guid));
                return;
            }

            base.ShowValue(value, displayText);
        }

        private static string FormatValue(Guid value)
        {
            return value.ToString("D", CultureInfo.InvariantCulture).ToUpperInvariant();
        }
    }
}
