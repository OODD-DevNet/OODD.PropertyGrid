using System;
using System.Collections.Generic;

namespace OODD.PropertyModel
{
    /// <summary>
    /// 属性搜索。命中范围是路径、显示名、分类、描述、值五个字段。
    /// </summary>
    /// <remarks>
    /// 多字段匹配是这个场景的硬需求：用户记得"地址"这个词时，
    /// 它可能出现在分类里也可能出现在字段名里，只搜字段名会漏掉一半。
    /// 值也纳入命中范围：用户常按网格里看到的"内容"反查对象，
    /// 例如一个 5 万条的集合里按标签文本定位某一条。
    /// </remarks>
    public sealed class PropertySearch
    {
        private readonly string[] _terms;

        /// <summary>创建搜索。</summary>
        /// <param name="text">搜索文本，空或空白表示不搜索。</param>
        public PropertySearch(string? text)
        {
            Text = text ?? string.Empty;
            _terms = SplitTerms(Text);
        }

        /// <summary>搜索文本。</summary>
        public string Text { get; }

        /// <summary>是否处于搜索状态。</summary>
        public bool IsActive => _terms.Length > 0;

        /// <summary>节点是否命中。</summary>
        /// <param name="node">节点。</param>
        public bool Matches(PropertyNode node)
        {
            if (node == null)
            {
                return false;
            }

            return Matches(
                node.Path.ToString(),
                node.DisplayName,
                node.Descriptor?.Category,
                node.Descriptor?.Description,
                FormatValue(node.Value));
        }

        /// <summary>
        /// 五个字段的命中判定。索引条目与 <see cref="PropertyNode"/> 共用这一份逻辑——
        /// 两边各自实现"看起来一样"的匹配是漂移的温床，必须有唯一的判据。
        /// </summary>
        /// <param name="path">路径文本。</param>
        /// <param name="display">显示名。</param>
        /// <param name="category">分类。</param>
        /// <param name="description">描述。</param>
        /// <param name="value">值的文本表示。</param>
        public bool Matches(string path, string display, string? category, string? description, string? value)
        {
            for (int i = 0; i < _terms.Length; i++)
            {
                string term = _terms[i];
                if (!Contains(path, term) &&
                    !Contains(display, term) &&
                    !Contains(category, term) &&
                    !Contains(description, term) &&
                    !Contains(value, term))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// 在"预拼的可搜索文本"里匹配全部词项。搜索索引把上面五个字段用换行符拼成一份文本，
        /// 于是每个词项只需一次 <c>IndexOf</c> 而不是最多五次。
        /// </summary>
        /// <remarks>
        /// 词项由 <see cref="SplitTerms"/> 按空白切分而来，绝不含换行符，所以不会跨字段边界
        /// 拼出假命中；大小写口径、AND 语义、空搜索（无词项恒真）都与五字段版逐字一致。
        /// 索引条目与 <see cref="PropertyNode"/> 慢路径仍共用这一份匹配规则，避免两条路漂移。
        /// </remarks>
        /// <param name="combined">五个字段拼成的可搜索文本；null 或空表示无文本可匹配。</param>
        /// <returns>所有词项都命中时为 true。</returns>
        public bool MatchesCombined(string? combined)
        {
            for (int i = 0; i < _terms.Length; i++)
            {
                if (!Contains(combined, _terms[i]))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool Contains(string? source, string term)
        {
            if (source == null || source.Length == 0)
            {
                return false;
            }

            return source.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// 把节点值压成可搜索的文本。字符串原样保留（标签文本反查靠它）；
        /// 其它类型用不改变大小写形式的紧凑表示，避免把整个对象图塞进一行。
        /// </summary>
        internal static string? FormatValue(object? value)
        {
            if (value == null) return null;
            if (value is string text) return text;
            return value.ToString();
        }

        private static string[] SplitTerms(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return Array.Empty<string>();
            }

            var terms = new List<string>();
            string[] parts = text.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i].Length > 0)
                {
                    terms.Add(parts[i]);
                }
            }

            return terms.ToArray();
        }
    }
}
