// Uri 编辑器。
//
// 派生自 TextEditor。改的是"显示成什么样"与"提交前怎么收拾文本"：
//
//   · 显示：Uri.ToString()——模型里存的是什么就摆什么，不自作主张改写它。
//   · 收拾：能解析就归一，解析不了原样交出去让模型层报错。
//   · 输入：含空白字符就地拒掉。
//
// 为什么要就地拒空白：Uri.TryCreate(RelativeOrAbsolute) 连 "hello world" 都收（实测），
// 所以模型层额外加了一道空白闸门。编辑器这一层也拒，
// 是为了让用户当场就知道"这个地址写不进去"，而不是提交后才看到一句报错。

using System;
using SkiaSharp;

namespace OODD.Ui.Editors
{
    /// <summary>Uri 编辑器。</summary>
    public class UriEditor : TextEditor
    {
        /// <summary>构造 Uri 编辑器。</summary>
        /// <param name="label">属性名。</param>
        /// <param name="initialValue">初始值文本。</param>
        public UriEditor(string label, string initialValue)
            : base(label, initialValue)
        {
            AlignValue = SKTextAlign.Left;
        }

        /// <summary>当前值。解析不了时返回 null。</summary>
        public Uri? CurrentUri
        {
            get { return TryParseUri(Text, out Uri uri) ? uri : (Uri?)null; }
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
        /// 这个字符能不能进缓冲区。含空白的一律拒。
        /// </summary>
        private static bool IsAcceptable(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < text.Length; i++)
            {
                if (char.IsWhiteSpace(text[i])) return false;
            }

            return true;
        }

        /// <inheritdoc />
        protected override string PrepareCommitText(string text)
        {
            string trimmed = (text ?? string.Empty).Trim();
            if (!TryParseUri(trimmed, out Uri uri)) return trimmed;
            return uri.ToString();
        }

        /// <inheritdoc />
        public override void ShowValue(object? value, string displayText)
        {
            if (value is Uri uri)
            {
                base.ShowValue(value, uri.ToString());
                return;
            }

            base.ShowValue(value, displayText);
        }

        /// <summary>
        /// 解析 Uri。与模型层同一道闸门：非空、不含空白。
        /// 两边口径必须一致，否则编辑器说能写、模型说写不进去。
        /// </summary>
        private static bool TryParseUri(string text, out Uri uri)
        {
            uri = null!;
            string trimmed = (text ?? string.Empty).Trim();
            if (trimmed.Length == 0) return false;
            for (int i = 0; i < trimmed.Length; i++)
            {
                if (char.IsWhiteSpace(trimmed[i])) return false;
            }

            return Uri.TryCreate(trimmed, UriKind.RelativeOrAbsolute, out uri!);
        }
    }
}
