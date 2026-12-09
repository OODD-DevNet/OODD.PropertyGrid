// 字体回退链的验收：缺字时按链顺序回退；链上都没有时走最后兜底。
//
// 源文件写明的口径：
//   · 严格解析：系统匹配不到时在回退链里找，找不到就返回 null（"确实画不出"）；
//   · 宽松解析：严格解析失败时退回基准字体（"至少别抛异常"）；
//   · 判断"画得出"用的是 typeface 的字形映射：映射到 0 就是 .notdef。
//
// 匹配函数是注入的——否则"系统里找不到这个码位"这条路径只能寄希望于某台机器上
// 恰好没装某个字体，测不出来。

using System;
using System.Collections.Generic;
using SkiaSharp;
using Xunit;
using OODD.Ui;
using OODD.Ui.Text;

namespace OODD.Ui.Tests.Text
{
    /// <summary>字体回退链测试。</summary>
    public sealed class FontFallbackChainTests
    {
        /// <summary>任何字体都画不出来的码位（非字符区，恒为 .notdef）。</summary>
        private const int UndrawableCodepoint = 0x10FFFD;

        /// <summary>
        /// 链上都没有时，严格解析返回 null，宽松解析退回基准字体。
        /// </summary>
        [Fact]
        public void NothingCanDrawIt_StrictReturnsNull_LenientFallsBackToBaseFace()
        {
            using (TextEngine engine = new TextEngine())
            {
                // 注入的匹配函数永远不匹配：逼走回退链这条路
                FontFallbackChain chain = new FontFallbackChain(engine, cp => null);
                chain.Fallbacks.Add(engine.BaseFace);

                // 前置：基准字体确实画不出这个码位（.notdef → 字形号 0）
                Assert.Equal(0, engine.BaseFace.GetGlyph(UndrawableCodepoint));

                Assert.Null(chain.ResolveStrict(UndrawableCodepoint));
                Assert.Equal(0, chain.MatchHits);
                Assert.Equal(1, chain.FallbackSkips);
                Assert.Equal(0, chain.FallbackHits);

                // 宽松解析：永远不返回 null
                SKTypeface resolved = chain.Resolve(UndrawableCodepoint);
                Assert.Same(engine.BaseFace, resolved);
            }
        }

        /// <summary>
        /// 链上有字体画得出来时，按链上顺序取第一个画得出来的。
        /// </summary>
        [Fact]
        public void ChainResolves_InPriorityOrder()
        {
            using (TextEngine engine = new TextEngine())
            {
                FontFallbackChain chain = new FontFallbackChain(engine, cp => null);

                // 两个都能画出 'A' 的字体，按链上顺序取第一个
                SKTypeface first = SKTypeface.FromFamilyName("Arial") ?? engine.BaseFace;
                SKTypeface second = SKTypeface.FromFamilyName("Verdana") ?? engine.BaseFace;
                chain.Fallbacks.Add(first);
                chain.Fallbacks.Add(second);

                Assert.True(first.GetGlyph('A') != 0, "前置条件：链上第一个字体要画得出 'A'");

                SKTypeface? resolved = chain.ResolveStrict('A');
                Assert.NotNull(resolved);
                Assert.Same(first, resolved);
                Assert.Equal(1, chain.FallbackHits);
                Assert.Equal(0, chain.FallbackSkips);
            }
        }

        /// <summary>
        /// 画不出这个码位的字体被跳过，链上第一个画得出的被选中。
        /// 这一条是回退链的核心：不是"链上第一个非 null 的"，而是"链上第一个真画得出的"。
        /// </summary>
        [Fact]
        public void FontsThatCannotDrawTheCodepoint_AreSkipped()
        {
            int codepoint;
            SKTypeface lacking;
            SKTypeface having;
            Assert.True(TryFindGlyphPair(out codepoint, out lacking, out having),
                "这台机器上找不到“一个'某个字体有、另一个字体没有'的码位，这台用例测不了");

            using (TextEngine engine = new TextEngine())
            {
                FontFallbackChain chain = new FontFallbackChain(engine, cp => null);
                chain.Fallbacks.Add(lacking);
                chain.Fallbacks.Add(having);

                SKTypeface? resolved = chain.ResolveStrict(codepoint);
                Assert.NotNull(resolved);
                Assert.Same(having, resolved);
                Assert.Equal(1, chain.FallbackHits);
                Assert.Equal(1, chain.FallbackSkips);
            }
        }

        /// <summary>
        /// 整段文本用同一个字体：取第一个码位解析。
        /// 空串退回基准字体。
        /// </summary>
        [Fact]
        public void ResolveText_UsesTheFirstCodepoint_AndEmptyTextFallsBackToBaseFace()
        {
            using (TextEngine engine = new TextEngine())
            {
                FontFallbackChain chain = new FontFallbackChain(engine, cp => null);

                SKTypeface? resolved = chain.ResolveText("ABC");
                Assert.NotNull(resolved);
                Assert.Same(engine.BaseFace, resolved);

                Assert.Same(engine.BaseFace, chain.ResolveText(string.Empty));
            }
        }

        /// <summary>
        /// 系统直接匹配到字体的次数被单独计数——回退链不介入。
        /// </summary>
        [Fact]
        public void SystemMatch_IsCountedSeparately()
        {
            using (TextEngine engine = new TextEngine())
            {
                FontFallbackChain chain = new FontFallbackChain(engine);
                SKTypeface? resolved = chain.ResolveStrict('A');

                Assert.NotNull(resolved);
                Assert.Equal(1, chain.MatchHits);
                Assert.Equal(0, chain.FallbackHits);
                Assert.Equal(0, chain.FallbackSkips);
            }
        }

        /// <summary>
        /// 找一对"一个有字形、一个没有"的字体与码位。
        /// 在本机现找而不是写死：不同机器装的字体不一样，
        /// 写死"某个字体没有某个字"在别的机器上会变成 flaky。
        /// </summary>
        private static bool TryFindGlyphPair(out int codepoint, out SKTypeface lacking, out SKTypeface having)
        {
            int[] candidates = new int[] { 0x4E2D, 0x6587, 0x3042, 0x0410, 0x05D0, 0x0627, 0x0915, 0x0E01 };
            for (int i = 0; i < candidates.Length; i++)
            {
                int cp = candidates[i];
                SKTypeface? matched = SKFontManager.Default.MatchCharacter(cp);
                if (matched == null) continue;
                if (matched.GetGlyph(cp) == 0) continue;

                SKTypeface? without = FindTypefaceLacking(cp, matched);
                if (without == null) continue;

                codepoint = cp;
                lacking = without;
                having = matched;
                return true;
            }
            codepoint = 0;
            lacking = null!;
            having = null!;
            return false;
        }

        private static SKTypeface? FindTypefaceLacking(int codepoint, SKTypeface exclude)
        {
            List<string> families = new List<string>(SKFontManager.Default.FontFamilies);
            for (int i = 0; i < families.Count; i++)
            {
                SKTypeface? face = SKTypeface.FromFamilyName(families[i]);
                if (face == null) continue;
                if (ReferenceEquals(face, exclude)) continue;
                if (face.GetGlyph(codepoint) == 0) return face;
            }
            return null;
        }
    }
}
