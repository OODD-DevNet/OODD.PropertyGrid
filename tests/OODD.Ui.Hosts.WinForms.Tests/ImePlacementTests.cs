// 候选窗锚点：内核给的插入符矩形 → 屏幕坐标。
//
// 这一条守的是"只加不乘"。插入符矩形已经是设备像素（内核乘过一次缩放），
// 到屏幕只剩一次平移；如果这里再乘一次，100% 下看不出问题，200% 下候选窗
// 会飞到两行之外——而且真机上只会被当成"这台机器输入法不好用"。
//
// 反证口径：每条"锚不出来"都配一条"同一个矩形给个高度就锚得出来"，
// 免得判据被写成"一律返回 false"。

using SkiaSharp;
using Xunit;

namespace OODD.Ui.Hosts.WinForms.Tests
{
    public sealed class ImePlacementTests
    {
        /// <summary>锚点 = 插入符左边 + 底边往下一格，且按表面原点平移一次。</summary>
        [Fact]
        public void 锚点是插入符左下角再平移表面原点()
        {
            SKRect caret = new SKRect(10f, 20f, 12f, 40f);

            Assert.True(WinFormsImePlacement.TryGetCandidateAnchor(caret, 37, 51, out int x, out int y));

            Assert.Equal(37 + 10, x);
            Assert.Equal(51 + 40 + WinFormsImePlacement.GapBelowCaret, y);
        }

        /// <summary>
        /// 只加不乘：原点非零时，落点必须正好是"原点 + 设备矩形坐标"。
        /// 若这里偷偷又乘了一次缩放（比如 2），x 会变成 37+20，一眼就该红。
        /// </summary>
        [Fact]
        public void 只平移不缩放()
        {
            SKRect caret = new SKRect(20f, 0f, 21f, 24f);

            Assert.True(WinFormsImePlacement.TryGetCandidateAnchor(caret, 100, 100, out int x, out int y));
            Assert.Equal(120, x);
        }

        /// <summary>候选窗落在插入符之下，绝不压住正在打字的那一行。</summary>
        [Fact]
        public void 候选窗在插入符下方不压住本行()
        {
            SKRect caret = new SKRect(5f, 8f, 6f, 32f);

            Assert.True(WinFormsImePlacement.TryGetCandidateAnchor(caret, 0, 0, out _, out int y));
            Assert.True(y > caret.Bottom,
                "候选窗锚点没有落在插入符底边之下（y=" + y + "，底边=" + caret.Bottom + "），会盖住预编辑文本");
        }

        /// <summary>
        /// 反证：零高度矩形（这一格没有插入符）锚不出来，且不出售脏值。
        /// </summary>
        [Fact]
        public void 反证_没有高度就没有锚点()
        {
            SKRect flat = new SKRect(10f, 20f, 12f, 20f);

            Assert.False(WinFormsImePlacement.TryGetCandidateAnchor(flat, 37, 51, out int x, out int y));
            Assert.Equal(0, x);
            Assert.Equal(0, y);

            // 正对照：同一块 layer 只是把矩形撑高一个像素就锚得出来——
            // 证明上面那个 false 来自"没有高度"，不是来自"这个函数永远返回 false"。
            SKRect hairline = new SKRect(10f, 20f, 12f, 21f);
            Assert.True(WinFormsImePlacement.TryGetCandidateAnchor(hairline, 37, 51, out _, out _));
        }

        /// <summary>反证：反向矩形（底边在顶边之上）同样锚不出来。</summary>
        [Fact]
        public void 反证_反向矩形没有锚点()
        {
            Assert.False(WinFormsImePlacement.TryGetCandidateAnchor(new SKRect(10f, 40f, 12f, 20f), 0, 0, out int x, out int y));
            Assert.Equal(0, x);
            Assert.Equal(0, y);
        }

        /// <summary>全零矩形（内核还没算出插入符）锚不出来。</summary>
        [Fact]
        public void 反证_全零矩形没有锚点()
        {
            Assert.False(WinFormsImePlacement.TryGetCandidateAnchor(new SKRect(0f, 0f, 0f, 0f), 100, 100, out _, out _));
        }

        /// <summary>非整数按远离零取整，x 与 y 口径一致。</summary>
        [Theory]
        [InlineData(0.5f, 1)]
        [InlineData(1.4f, 1)]
        [InlineData(1.5f, 2)]
        [InlineData(-0.5f, -1)]
        public void 左边按整数像素四舍五入(float left, int expectedOffset)
        {
            SKRect caret = new SKRect(left, 0f, left + 1f, 20f);

            Assert.True(WinFormsImePlacement.TryGetCandidateAnchor(caret, 0, 0, out int x, out _));
            Assert.Equal(expectedOffset, x);
        }

        /// <summary>
        /// 组合串变长 → 插入符右移 → 锚点跟着右移。
        /// 这是"内核产矩形、宿主只平移"这条链在宿主侧的最后一环。
        /// </summary>
        [Fact]
        public void 插入符右移时锚点跟着右移()
        {
            SKRect shortCaret = new SKRect(12f, 30f, 13f, 46f);
            SKRect longCaret = new SKRect(68f, 30f, 69f, 46f);

            Assert.True(WinFormsImePlacement.TryGetCandidateAnchor(shortCaret, 4, 4, out int x1, out int y1));
            Assert.True(WinFormsImePlacement.TryGetCandidateAnchor(longCaret, 4, 4, out int x2, out int y2));

            Assert.True(x2 > x1, "插入符右移了，候选窗却没跟着走（x1=" + x1 + "，x2=" + x2 + "）");
            Assert.Equal(y1, y2);
        }
    }
}
