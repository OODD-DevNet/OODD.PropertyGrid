// 第二十四批：搜索索引优化的「关机制必 FAIL」判据。
//
// 为什么是源码级：PropertySearchIndex 与它的 Entry/诊断量都是 internal，本仓没有
// InternalsVisibleTo，测试程序集拿不到实例；而"快"本身又不能拿墙钟时间做 44 步门（抖动）。
// 于是按 CtrlXHostWiringTests / PopupLifecycleHostWiringTests 的既有口径，读拷进输出目录的
// 产品源码，用剥注释扫描器 + 大括号配对切方法体，钉住四条不随机器快慢变化的事实：
//   ① CollectHits 走单文本 MatchesCombined（而不是每条目最多五次 IndexOf 的五字段版）；
//   ② 拼接分隔符是换行符（词项按空白切分，不含换行，才不会跨字段拼出假命中）；
//   ③ EnsureBuilt 有 Revision 早退（会话内连续搜索不重建索引）；
//   ④ RowFlattener.Invalidate 不连带 BumpRevision（换词搜索不重建索引，0.31 批）。
//
// 负对照：把 ① 改回 search.Matches(entry.PathText, …) / 删掉 ② 的换行 / 删掉 ③ 的早退 /
// 给 ④ 的 Invalidate 重新塞回 BumpRevision，对应用例立刻红；
// 每条都带同方法内的正对照，红的是这一处优化，不是"文件没读到"。
// 语义等价另由 SearchCombinedTextTests（手写合并串）与 PerformanceRegressionTests
// （索引 ↔ 慢路径逐字一致）两处行为判据守住；Revision 的语义口径由
// OODD.PropertyModel.Tests 的 RevisionSemanticsTests（公开 API 行为级）守住。

using System;
using System.IO;
using System.Text;
using Xunit;

namespace OODD.PropertyGrid.Tests
{
    /// <summary>搜索索引的预拼文本、单文本匹配与缓存早退是否都在。</summary>
    public sealed class SearchIndexWiringTests
    {
        private const string File = "PropertySearchIndex.cs";

        private static string RawShell(string file)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Shell", "Core", file);
            Assert.True(System.IO.File.Exists(path), "索引源码没拷进输出目录：" + path);
            return System.IO.File.ReadAllText(path);
        }

        private static string Shell(string file)
        {
            return StripCommentsAndStrings(RawShell(file));
        }

        private static string Body(string code, string signature)
        {
            int at = code.LastIndexOf(signature, StringComparison.Ordinal);
            Assert.True(at >= 0, "找不到方法签名：" + signature);

            int open = code.IndexOf('{', at);
            Assert.True(open > at, "签名后面没有方法体：" + signature);

            int depth = 0;
            for (int i = open; i < code.Length; i++)
            {
                if (code[i] == '{') depth++;
                else if (code[i] == '}')
                {
                    depth--;
                    if (depth == 0) return code.Substring(open, i - open + 1);
                }
            }

            throw new InvalidOperationException("方法体没闭合：" + signature);
        }

        [Fact]
        public void CollectHits走单文本匹配_不再逐条目扫五个字段()
        {
            string body = Body(Shell(File), "internal HashSet<PropertyPath> CollectHits(PropertySearch search)");

            Assert.True(body.IndexOf("MatchesCombined(", StringComparison.Ordinal) >= 0,
                "CollectHits 没走单文本匹配（关机制：改回五字段版该用例必红）");
            Assert.True(body.IndexOf("search.Matches(", StringComparison.Ordinal) < 0,
                "CollectHits 仍在调五字段 Matches，预拼文本没被消费");

            // 正对照：命中项定点物化没丢。
            Assert.True(body.IndexOf("_tree.MaterializePath(path)", StringComparison.Ordinal) >= 0,
                "正对照——命中项定点物化丢了");
        }

        [Fact]
        public void 拼接分隔符是换行符_词项不会跨字段假命中()
        {
            // 字符串字面量要读原文：剥注释扫描器会把它吃掉。
            string raw = RawShell(File);

            Assert.True(raw.IndexOf("FieldSeparator = \"\\n\"", StringComparison.Ordinal) >= 0,
                "分隔符不是换行符：词项按空白切分，只有换行/空白类边界才不会跨字段拼出假命中");

            string code = Shell(File);
            Assert.True(code.IndexOf("FieldSeparator", StringComparison.Ordinal) >= 0,
                "拼接没有用 FieldSeparator（关机制：删掉常量引用该用例必红）");
            Assert.True(code.IndexOf("_entries.Add(", StringComparison.Ordinal) >= 0,
                "正对照——索引条目添加丢了");
        }

        [Fact]
        public void EnsureBuilt有版本早退_连续搜索不重建索引()
        {
            string body = Body(Shell(File), "private void EnsureBuilt()");

            Assert.True(body.IndexOf("_revision == _tree.Revision", StringComparison.Ordinal) >= 0,
                "索引缓存早退没了（关机制：删掉这个判断该用例必红）");
            Assert.True(body.IndexOf("RebuildCount++", StringComparison.Ordinal) >= 0,
                "正对照——重建计数丢了");
            Assert.True(body.IndexOf("_entries.Clear()", StringComparison.Ordinal) >= 0,
                "正对照——重建前的清表丢了");
        }

        /// <summary>
        /// 0.31 批：U18 长尾的真实根因——RowFlattener.Invalidate() 作废投影的同时
        /// 也 bump 了 Revision，而索引缓存比较的就是这个 Revision，于是每次换
        /// 搜索词都强制 15 万条索引全量重建（bigperf 实测窄词第二次搜索 919ms）。
        /// </summary>
        [Fact]
        public void 投影作废不连带索引失效_换词搜索不重建索引()
        {
            string body = Body(Shell("RowFlattener.cs"), "public void Invalidate()");

            Assert.True(body.IndexOf("BumpRevision", StringComparison.Ordinal) < 0,
                "Invalidate 里仍在 BumpRevision：每次换搜索词都会把索引打掉重建（0.31 实测窄词第二次搜索 919ms）");
            Assert.True(body.IndexOf("_cached = null", StringComparison.Ordinal) >= 0,
                "正对照——投影缓存作废丢了");
        }

        /// <summary>与 CtrlXHostWiringTests 同一套扫描器：剥掉注释与字符串字面量，只留代码。</summary>
        private static string StripCommentsAndStrings(string text)
        {
            var sb = new StringBuilder(text.Length);
            bool block = false, line = false, str = false, chr = false, verbatim = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                char n = i + 1 < text.Length ? text[i + 1] : '\0';
                if (line) { if (c == '\n') { line = false; sb.Append('\n'); } continue; }
                if (block) { if (c == '*' && n == '/') { block = false; i++; } continue; }
                if (str)
                {
                    if (!verbatim && c == '\\') { i++; continue; }
                    if (verbatim && c == '"' && n == '"') { i++; continue; }
                    if (c == '"') str = false;
                    continue;
                }
                if (chr) { if (c == '\\') { i++; continue; } if (c == '\'') chr = false; continue; }

                if (c == '/' && n == '/') { line = true; i++; continue; }
                if (c == '/' && n == '*') { block = true; i++; continue; }
                if (c == '@' && n == '"') { str = true; verbatim = true; i++; continue; }
                if (c == '"') { str = true; verbatim = false; continue; }
                if (c == '\'') { chr = true; continue; }
                sb.Append(c);
            }

            return sb.ToString();
        }
    }
}
