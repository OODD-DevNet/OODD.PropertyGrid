// 字体描述（增量七里"字体"那一项的落点）。
//
// 为什么不借 System.Drawing.Font：
//   · Font 是 IDisposable 的非托管句柄包装，属性网格里只是四个标量，
//     每次读写都造一个字体对象既贵又会把平台字体枚举拖进模型层；
//   · netstandard2.0 上 System.Drawing.Font 的行为在不同运行时不一致。
// 与 Vector2D / IntRange 一样放在属性模型层：样例模型与 PropertyValueConverter
// 都能引用，内核（OODD.Ui）不认识它，只认它格式化出来的文本。
//
// 文本口径："族名, 字号, 样式"，与 MultiFieldEditor 的 "x, y" 拼接完全同构。
// 三段式决定了**族名里不能带逗号**（CSS 那种字体族回退列表不在此列）；
// TryParse 遇到多段会明确失败，不会悄悄截断。

using System;
using System.Globalization;

namespace OODD.PropertyModel
{
    /// <summary>字体描述：族名 / 字号 / 粗斜体。</summary>
    public struct FontSpec : IEquatable<FontSpec>
    {
        /// <summary>字体族名。不能含逗号，也不能为空。</summary>
        public string Family;

        /// <summary>字号（逻辑单位）。必须大于 0。</summary>
        public double Size;

        /// <summary>是否粗体。</summary>
        public bool Bold;

        /// <summary>是否斜体。</summary>
        public bool Italic;

        /// <summary>构造字体描述。</summary>
        /// <param name="family">字体族名。</param>
        /// <param name="size">字号（必须大于 0）。</param>
        /// <param name="bold">粗体。</param>
        /// <param name="italic">斜体。</param>
        public FontSpec(string family, double size, bool bold = false, bool italic = false)
        {
            Family = family ?? string.Empty;
            Size = size;
            Bold = bold;
            Italic = italic;
        }

        /// <summary>样式的规范文本：Regular / Bold / Italic / Bold Italic。</summary>
        public string Style
        {
            get
            {
                if (Bold && Italic) return "Bold Italic";
                if (Bold) return "Bold";
                if (Italic) return "Italic";
                return "Regular";
            }
        }

        /// <summary>与转换器同口径的显示文本："族名, 字号, 样式"（不变文化）。</summary>
        /// <returns>逗号分隔的三段。</returns>
        public override string ToString()
        {
            return (Family ?? string.Empty) + ", "
                   + Size.ToString(CultureInfo.InvariantCulture) + ", "
                   + Style;
        }

        /// <inheritdoc />
        public bool Equals(FontSpec other)
        {
            return string.Equals(Family ?? string.Empty, other.Family ?? string.Empty, StringComparison.Ordinal)
                   && Size.Equals(other.Size) && Bold == other.Bold && Italic == other.Italic;
        }

        /// <inheritdoc />
        public override bool Equals(object? obj)
        {
            return obj is FontSpec other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            return (Family ?? string.Empty).GetHashCode() * 31
                   ^ Size.GetHashCode() * 17
                   ^ (Bold ? 2 : 0) ^ (Italic ? 1 : 0);
        }

        /// <summary>
        /// 解析 "族名, 字号, 样式"。这是模型层唯一的解析入口——
        /// PropertyValueConverter.TryConvert 与样例的默认值都走它。
        /// </summary>
        /// <param name="text">三段式文本。</param>
        /// <param name="spec">解析结果；失败时是 default。</param>
        /// <returns>合法 true。</returns>
        public static bool TryParse(string? text, out FontSpec spec)
        {
            spec = default;
            if (string.IsNullOrEmpty(text)) return false;

            string[] parts = text!.Split(',');
            if (parts.Length != 3) return false;

            string family = parts[0].Trim();
            if (family.Length == 0) return false;

            if (!double.TryParse(parts[1].Trim(), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out double size)) return false;
            if (size <= 0d || double.IsNaN(size) || double.IsInfinity(size)) return false;

            if (!TryParseStyle(parts[2].Trim(), out bool bold, out bool italic)) return false;

            spec = new FontSpec(family, size, bold, italic);
            return true;
        }

        /// <summary>解析样式段。大小写不敏感，只认四个规范名。</summary>
        /// <param name="text">样式文本。</param>
        /// <param name="bold">粗体。</param>
        /// <param name="italic">斜体。</param>
        /// <returns>合法 true。</returns>
        public static bool TryParseStyle(string? text, out bool bold, out bool italic)
        {
            bold = false;
            italic = false;
            if (text == null) return false;

            string t = text.Trim();
            if (string.Equals(t, "Regular", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(t, "Bold", StringComparison.OrdinalIgnoreCase)) { bold = true; return true; }
            if (string.Equals(t, "Italic", StringComparison.OrdinalIgnoreCase)) { italic = true; return true; }
            if (string.Equals(t, "Bold Italic", StringComparison.OrdinalIgnoreCase)
                || string.Equals(t, "Italic Bold", StringComparison.OrdinalIgnoreCase))
            {
                bold = true;
                italic = true;
                return true;
            }

            return false;
        }
    }
}
