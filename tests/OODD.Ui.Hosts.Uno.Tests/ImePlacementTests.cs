// 输入法代理的摆放锚点：纯函数取证。
//
// 这个函数是本次收敛后**这条腿关于插入符落点的唯一算式**：
// 内核（UiEventHandler.PushCaretToDevice）把设备像素矩形交下来，
// 这里只做两件事——**除一次 scale 得到 DIP**、**加原点与一个固定间隙**，
// 再外加一条"没有高度就没有可锚点"的拒收。
//
// 曾经的相反形态：壳层自己按编辑器几何反推一份矩形（第二份真相），
// 于是候选窗压在已打出的字上、画面光标在别处。那份几何已经删掉，
// 这里的输入变成"内核给什么就摆什么"，所以断言只钉换算口径与拒收条件。
//
// 期望值里的间隙一律读 **UnoImePlacement.CaretGapDip** 本身，不写死数字：
// 那是个"上机核对后才谈得上最优"的量，本机不允许启动 GUI，所以现在是 0。
// 把它改成 4 时这些断言仍然成立，而"间隙加在除法之前"这种改法会被立刻抓到。

using SkiaSharp;
using OODD.PropertyGrid.Samples;
using Xunit;

namespace OODD.Ui.Hosts.Uno.Tests
{
    public sealed class ImePlacementTests
    {
        /// <summary>固定间隙（DIP），断言当下从被测对象上读。</summary>
        private static double Gap
        {
            get { return UnoImePlacement.CaretGapDip; }
        }

        /// <summary>
        /// 换算只有一步除法：设备像素 100 在 200% 下就是 50 DIP，
        /// 既不是 100（没换算）、不是 200（乘了两次）、也不是 25（除了两次）。
        /// 这四个取值是刻意挑的：任何一次多余/缺失的换算都会落到互不相同的数上。
        /// </summary>
        [Theory]
        [InlineData(100.0, 48.0, 2.0, 50.0, 24.0)]
        [InlineData(100.0, 48.0, 1.0, 100.0, 48.0)]
        [InlineData(75.0, 36.0, 1.5, 50.0, 24.0)]
        [InlineData(0.0, 24.0, 2.0, 0.0, 12.0)]
        public void 设备矩形除一次缩放再加间隙(
            double deviceLeft, double deviceTop, double scale,
            double expectedX, double expectedY)
        {
            SKRect caret = new SKRect(
                (float)deviceLeft,
                (float)deviceTop,
                (float)deviceLeft + 1f,
                (float)deviceTop + 16f);

            double x, y;
            Assert.True(UnoImePlacement.TryGetProxyAnchor(caret, scale, 0.0, 0.0, out x, out y));

            Assert.Equal(expectedX + Gap, x, 6);
            Assert.Equal(expectedY + Gap, y, 6);
        }

        /// <summary>
        /// 原点是 DIP，直接加、不参与换算：把原点挪 (10,20)，锚点就正好挪 (10,20)，
        /// 与缩放系数无关。这条挡住"把表面原点也乘/除一次"的写法——
        /// 那种写法在 100% 下完全看不出来。
        /// </summary>
        [Theory]
        [InlineData(1.0)]
        [InlineData(2.0)]
        [InlineData(1.5)]
        public void 表面原点按DIP平移不经过缩放(double scale)
        {
            SKRect caret = new SKRect(200f, 96f, 201f, 120f);

            double baseX, baseY;
            Assert.True(UnoImePlacement.TryGetProxyAnchor(caret, scale, 0.0, 0.0, out baseX, out baseY));

            double movedX, movedY;
            Assert.True(UnoImePlacement.TryGetProxyAnchor(caret, scale, 10.0, 20.0, out movedX, out movedY));

            Assert.Equal(baseX + 10.0, movedX, 6);
            Assert.Equal(baseY + 20.0, movedY, 6);
        }

        /// <summary>
        /// 反证：零高度（甚至负高度）的矩形没有可锚点，必须拒收，
        /// 而且两个出参要被清成 0——不能留着上一次的值，也不能"顺手摆到表面原点"。
        /// 只读格、复选格、没有格子在打字时就是这个形状；
        /// 把它当成一个位置，候选窗会钉死在窗口左上角。
        /// </summary>
        [Theory]
        [InlineData(10.0, 20.0, 11.0, 20.0)]    // 零高
        [InlineData(10.0, 20.0, 11.0, 4.0)]     // 负高（上下颠倒的矩形）
        [InlineData(0.0, 0.0, 0.0, 0.0)]        // 全零
        public void 反证_没有高度的插入符拒收(
            float left, float top, float right, float bottom)
        {
            SKRect caret = new SKRect(left, top, right, bottom);
            Assert.False(caret.Height > 0f, "构造的样本本身得有高度，否则这条没测到判据");

            double x = 12345.0;
            double y = 67890.0;
            Assert.False(UnoImePlacement.TryGetProxyAnchor(caret, 2.0, 30.0, 40.0, out x, out y));
            Assert.Equal(0.0, x, 6);
            Assert.Equal(0.0, y, 6);
        }

        /// <summary>
        /// 上面那条拒收的正对照：同一块台子上，只把高度从 0 变成 1，就必须锚得住。
        /// 没有这一条，"拒收"可以靠一个永远返回 false 的实现通过。
        /// </summary>
        [Fact]
        public void 正对照_同样坐标一有高度就锚得住()
        {
            SKRect empty = new SKRect(10f, 20f, 11f, 20f);
            double x, y;
            Assert.False(UnoImePlacement.TryGetProxyAnchor(empty, 1.0, 0.0, 0.0, out x, out y));

            SKRect hairline = new SKRect(10f, 20f, 11f, 21f);
            Assert.True(UnoImePlacement.TryGetProxyAnchor(hairline, 1.0, 0.0, 0.0, out x, out y));
            Assert.Equal(10.0 + Gap, x, 6);
            Assert.Equal(20.0 + Gap, y, 6);
        }

        /// <summary>
        /// 宽度为 0 **不是**拒收理由：行首的插入符就是一个零宽、有高的矩形。
        /// 壳层原来那份守卫写的是"宽高都非正才拒"，落到这里必须是"只看高度"。
        /// 拒掉零宽插入符的后果：光标停在第一个字符前面时，候选窗干脆不出来。
        /// </summary>
        [Fact]
        public void 零宽但有高的插入符照样锚()
        {
            SKRect caret = new SKRect(64f, 32f, 64f, 48f);
            Assert.Equal(0f, caret.Width);
            Assert.True(caret.Height > 0f);

            double x, y;
            Assert.True(UnoImePlacement.TryGetProxyAnchor(caret, 2.0, 0.0, 0.0, out x, out y));
            Assert.Equal(32.0 + Gap, x, 6);
            Assert.Equal(16.0 + Gap, y, 6);
        }

        /// <summary>
        /// 间隙只加一份、而且加在除法**之后**：横竖各加一次同一个常量。
        /// 判据的形式是"除完再加"，所以 CaretGapDip 一旦不是 0，
        /// "加在除法前"（会被 scale 折半/翻倍）就立刻不成立。
        /// </summary>
        [Fact]
        public void 间隙加在除法之后且横竖各一份()
        {
            SKRect caret = new SKRect(200f, 200f, 201f, 220f);

            double x2, y2;
            Assert.True(UnoImePlacement.TryGetProxyAnchor(caret, 2.0, 0.0, 0.0, out x2, out y2));
            Assert.Equal(100.0 + Gap, x2, 6);
            Assert.Equal(100.0 + Gap, y2, 6);

            double x1, y1;
            Assert.True(UnoImePlacement.TryGetProxyAnchor(caret, 1.0, 0.0, 0.0, out x1, out y1));
            Assert.Equal(200.0 + Gap, x1, 6);

            // 间隙在两个倍率下贡献的是同一个 DIP 数（差值不随缩放变）。
            Assert.Equal(x1 - 200.0, x2 - 100.0, 6);
        }

        /// <summary>
        /// 接到真实内核上的口径：内核广播的矩形是设备像素，
        /// 直接喂给这个函数，得到的 DIP 必须落回**逻辑坐标**那一格里去
        /// （与测试台按 scale=1 量到的值格左右对齐）。
        /// </summary>
        [Fact]
        public void 内核广播的矩形喂进来落在逻辑行带上()
        {
            var model = new DeviceModel();
            using UnoHarness harness = new UnoHarness(model);
            harness.Render(1f);

            int rowIndex = harness.RowIndexOfEditableValue(model.Name);
            Assert.True(rowIndex >= 0, "样例模型里找不到可编辑的名称那一格");
            harness.ClickValueCell(rowIndex);

            Assert.NotEmpty(harness.CaretRects);
            SKRect caret = harness.CaretRects[harness.CaretRects.Count - 1];
            Assert.True(caret.Height > 0f, "内核给的插入符矩形没有高度");

            double x, y;
            Assert.True(UnoImePlacement.TryGetProxyAnchor(caret, 1.0, 0.0, 0.0, out x, out y));

            SKRectI value = harness.ValueRect(rowIndex);
            Assert.True(x >= value.Left - 1.0 && x <= value.Right + 1.0,
                "候选窗锚点跑到了值格之外：x=" + x + "，值格=" + value);
            Assert.True(y >= value.Top - 1.0 && y <= value.Bottom + 1.0,
                "候选窗锚点跑到了值格之外：y=" + y + "，值格=" + value);
        }
    }
}
