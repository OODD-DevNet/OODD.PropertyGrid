// 第二十四批：搜索索引预拼文本的语义等价判据。
//
// 索引把「路径 / 显示名 / 分类 / 描述 / 值」五字段拼成一份文本，每个词项就只做一次
// IndexOf 而不是最多五次。快是有代价的：拼接口径一旦和五字段匹配漂移，命中集合就会
// 悄悄变样，而「索引 ↔ 慢路径逐字一致」那条老判据用的是同一份索引，抓不到这种同源错误。
//
// 所以这里**手写**合并串（不调用产品里的拼接函数），把分隔符与字段顺序当成契约钉死：
// 判据同时断言「五字段版 == 期望值」与「合并版 == 五字段版」。
// 分隔符 '\n' 的合法性由 SearchIndexWiringTests 的源码级判据守住（词项按空白切分，
// 不可能含换行，因此不会跨字段拼出假命中）。

using OODD.PropertyModel;
using Xunit;

namespace OODD.PropertyGrid.Tests
{
    /// <summary>MatchesCombined 与五字段 Matches 逐字等价，且两者都等于期望值。</summary>
    public sealed class SearchCombinedTextTests
    {
        private const string Sep = "\n";

        private static string Combined(string path, string display, string? category,
            string? description, string? value)
        {
            return path + Sep + display + Sep + (category ?? string.Empty) + Sep +
                   (description ?? string.Empty) + Sep + (value ?? string.Empty);
        }

        [Theory]
        // 五个字段各命中一次，确认合并后没有漏掉哪一列。
        [InlineData("alpha", "alpha.beta", "标签", null, null, null, true)]
        [InlineData("标签", "alpha.beta", "标签", null, null, null, true)]
        [InlineData("分类", "p", "d", "分类A", null, null, true)]
        [InlineData("说明", "p", "d", null, "说明文字", null, true)]
        [InlineData("42", "p", "d", null, null, "值42", true)]
        // 大小写、多词 AND、词项分散在不同字段。
        [InlineData("LEAF", "p", "leaf 7", null, null, null, true)]
        [InlineData("leaf 42", "p", "Leaf", null, null, "42", true)]
        [InlineData("leaf 99", "p", "Leaf", null, null, "42", false)]
        [InlineData("alpha delta", "alpha", "d", null, "delta", null, true)]
        [InlineData("p d", "p", "d", null, null, null, true)]
        // 不命中 / 空字段 / 空搜索 / 分隔符不得制造跨字段假命中。
        [InlineData("zzz", "p", "d", "c", "desc", "v", false)]
        [InlineData("x", "x", "d", null, null, null, true)]
        [InlineData("", "p", "d", null, null, null, true)]
        [InlineData("bc", "p", "ab", "cd", null, null, false)]
        public void 合并文本与五字段匹配逐字一致(
            string text, string path, string display, string? category,
            string? description, string? value, bool expected)
        {
            var search = new PropertySearch(text);
            bool five = search.Matches(path, display, category, description, value);
            bool combined = search.MatchesCombined(Combined(path, display, category, description, value));

            // 先钉住期望值，再钉住等价：否则"两边一起错"会假绿。
            Assert.True(five == expected,
                "五字段版语义变了：text=" + text + " 期望=" + expected + " 实际=" + five);
            Assert.True(combined == five,
                "合并版与五字段版漂移：text=" + text + " 五字段=" + five + " 合并=" + combined);
        }

        [Fact]
        public void 合并文本为null时_有词项不命中_无词项恒真()
        {
            Assert.False(new PropertySearch("x").MatchesCombined(null));
            Assert.True(new PropertySearch("").MatchesCombined(null));
        }

        [Fact]
        public void 合并文本为空串时_等价于五字段全空()
        {
            var search = new PropertySearch("x");
            Assert.False(search.MatchesCombined(string.Empty));
            Assert.False(search.Matches(string.Empty, string.Empty, null, null, null));
        }
    }
}
