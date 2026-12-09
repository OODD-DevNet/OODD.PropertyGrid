// 字体回退链：把"这个码位用哪个字体画"这件事显式化。
//
// TextEngine.FaceFor 已经会按码位去找字体（MatchCharacter），找不到时退回基准字体。
// 但"退回基准字体"是一个隐式动作：它把"找不到"这件事吞掉了，
// 界面上表现为一片空白或者一串豆腐块，而日志里什么也没有。
//
// 回退链把这层显式化：宿主/主题可以按优先级列出若干回退字体，
// 码位在系统里找不到字体时，逐个回退下去，直到某个字体真的画得出这个码位；
// 一个都没有时，严格解析返回 null（"确实画不出"），
// 宽松解析退回基准字体（"至少别抛异常"）。
//
// 判断"画得出"用的是 typeface 的字形映射：映射到 0 就是 .notdef，即没有这个字形。
// 这一条是实测出来的，不是推的。

using System;
using System.Collections.Generic;
using SkiaSharp;

namespace OODD.Ui.Text
{
    /// <summary>字体回退链。</summary>
    public sealed class FontFallbackChain
    {
        private readonly TextEngine _engine;
        private readonly Func<int, SKTypeface?> _matcher;
        private readonly List<SKTypeface> _fallbacks = new List<SKTypeface>();
        private int _matchHits;
        private int _fallbackHits;
        private int _fallbackSkips;

        /// <summary>构造回退链，使用系统的字体匹配。</summary>
        /// <param name="engine">文本引擎。</param>
        public FontFallbackChain(TextEngine engine)
            : this(engine, null)
        {
        }

        /// <summary>
        /// 构造回退链。
        /// </summary>
        /// <param name="engine">文本引擎。</param>
        /// <param name="matcher">
        /// 码位到字体的匹配函数。传 null 表示用系统的字体匹配
        /// （<see cref="SKFontManager.MatchCharacter(int)"/>）。
        /// 注入匹配函数是为了让"系统里找不到这个码位"这条路径可测——
        /// 否则测试只能寄希望于某台机器上恰好没装某个字体。
        /// </param>
        public FontFallbackChain(TextEngine engine, Func<int, SKTypeface?>? matcher)
        {
            _engine = engine ?? throw new ArgumentNullException(nameof(engine));
            _matcher = matcher ?? DefaultMatcher;
        }

        private static SKTypeface? DefaultMatcher(int codepoint)
        {
            SKFontManager? manager = SKFontManager.Default;
            if (manager == null) return null;
            return manager.MatchCharacter(codepoint);
        }

        /// <summary>回退字体，按优先级排列。</summary>
        public IList<SKTypeface> Fallbacks
        {
            get { return _fallbacks; }
        }

        /// <summary>系统里直接匹配到字体的次数。</summary>
        public int MatchHits
        {
            get { return _matchHits; }
        }

        /// <summary>由回退链顶上的次数。</summary>
        public int FallbackHits
        {
            get { return _fallbackHits; }
        }

        /// <summary>回退链里有字体画不出这个码位而被跳过的次数。</summary>
        public int FallbackSkips
        {
            get { return _fallbackSkips; }
        }

        /// <summary>
        /// 严格解析：系统匹配不到时在回退链里找，找不到就返回 null。
        /// null 的含义是"确实没有字体能画这个码位"。
        /// </summary>
        /// <param name="codepoint">Unicode 码位。</param>
        public SKTypeface? ResolveStrict(int codepoint)
        {
            SKTypeface? matched = _matcher(codepoint);
            if (matched != null)
            {
                _matchHits++;
                return matched;
            }

            for (int i = 0; i < _fallbacks.Count; i++)
            {
                SKTypeface candidate = _fallbacks[i];
                if (candidate == null) continue;
                if (candidate.GetGlyph(codepoint) == 0)
                {
                    // 字形映射到 0 就是 .notdef：这个字体画不出这个码位，往下试下一个。
                    _fallbackSkips++;
                    continue;
                }
                _fallbackHits++;
                return candidate;
            }
            return null;
        }

        /// <summary>
        /// 宽松解析：严格解析失败时退回基准字体。永远不返回 null，也不抛异常。
        /// </summary>
        /// <param name="codepoint">Unicode 码位。</param>
        public SKTypeface Resolve(int codepoint)
        {
            SKTypeface? strict = ResolveStrict(codepoint);
            if (strict != null) return strict;
            return _engine.BaseFace;
        }

        /// <summary>
        /// 整段文本用同一个字体。整段同字体时才这么用；
        /// 混排请交给 <see cref="TextEngine.SplitRuns"/> 按码位切段。
        /// </summary>
        /// <param name="text">文本。</param>
        public SKTypeface ResolveText(string text)
        {
            if (string.IsNullOrEmpty(text)) return _engine.BaseFace;
            int cp = char.ConvertToUtf32(text, 0);
            return Resolve(cp);
        }
    }
}
