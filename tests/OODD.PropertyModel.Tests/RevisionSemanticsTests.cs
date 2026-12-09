using Xunit;

namespace OODD.PropertyModel.Tests
{
    /// <summary>
    /// 0.31 批：Revision 的语义口径——只有「模型内容变化」才递增。
    /// 搜索索引靠 <c>PropertyNodeTree.Revision</c> 判断缓存是否过期；
    /// 行投影作废（换搜索词、展开折叠、物化命中）不改内容，若也 bump，
    /// 每次换词都会把 15 万条索引全量重建——bigperf 实测「索引已建后再搜
    /// 窄词仍要 919ms」的真实根因就在 RowFlattener.Invalidate 里那次 bump。
    /// 源码级判据见 OODD.PropertyGrid.Tests 的 SearchIndexWiringTests 第 ④ 条。
    /// </summary>
    public sealed class RevisionSemanticsTests
    {
        [Fact]
        public void 行投影作废不递增内容版本号()
        {
            var session = new PropertyModelSession(new GapHistoryRoot());
            int before = session.Tree.Revision;

            session.Rows.Invalidate();

            Assert.Equal(before, session.Tree.Revision);
        }

        [Fact]
        public void 写回递增内容版本号_搜索索引随之失效()
        {
            var session = new PropertyModelSession(new GapHistoryRoot());
            PropertyPath text = PropertyPath.Root.AppendName("Text");
            int before = session.Tree.Revision;

            Assert.True(session.SetValue(text, "新值"));

            Assert.True(session.Tree.Revision > before,
                "内容变化必须递增 Revision，否则搜索索引会一直读到陈旧数据");
        }

        [Fact]
        public void 撤销重读也递增内容版本号()
        {
            var session = new PropertyModelSession(new GapHistoryRoot());
            PropertyPath text = PropertyPath.Root.AppendName("Text");
            // 先把行枚举一遍：Tree.Refresh 只重读「已物化」的节点，
            // 没物化的格子不在 _nodes 里，RefreshNode 找不到就直接返回、不 bump。
            foreach (var row in session.Rows.Flatten())
            {
                _ = row;
            }
            Assert.True(session.SetValue(text, "新值"));
            int afterWrite = session.Tree.Revision;

            Assert.True(session.Undo());

            Assert.True(session.Tree.Revision > afterWrite,
                "Undo 走 Tree.Refresh 重读节点值，同样要递增 Revision 让索引失效");
        }
    }
}
