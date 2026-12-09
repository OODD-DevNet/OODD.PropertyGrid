// E 腿：滚动视口。
//
// 这份用例守的是 src/OODD.Ui/Controls/UiViewport.cs 顶上那段注释里的两条纪律：
//   1. 滚轮越界不消费——父级或宿主还要拿它做自己的滚动；
//   2. 内容坐标与表面坐标只差一个滚动偏移。命中测试要把点换到内容坐标，
//      弹层要把矩形换到表面坐标，两边都用同一个偏移，别各算各的。
//
// 期望值全部现场量取：偏移量、步长、可滚动范围都在断言当下从视口上读；
// 像素用例的正对照与负对照取自同一块表面。

using SkiaSharp;
using OODD.Ui;
using OODD.Ui.Controls;
using OODD.Ui.Core;
using OODD.Ui.Tests.LegE;
using Xunit;

namespace OODD.Ui.Tests.Controls
{
    public sealed class UiViewportTests
    {
        private const float Dpi = 96f;

        /// <summary>造一个视口：边界固定，内容高度与步长由调用方给。</summary>
        private static UiViewport MakeViewport(float contentHeight, float rowHeight, float wheelLines)
        {
            UiViewport viewport = new UiViewport { ContentHeight = contentHeight, RowHeight = rowHeight, WheelLines = wheelLines };
            viewport.Arrange(new SKRect(0f, 0f, 100f, 100f));
            return viewport;
        }

        [Fact]
        public void MaxScroll_IsTheContentHeightMinusTheViewportHeight_AndNeverNegative()
        {
            UiViewport viewport = MakeViewport(300f, 20f, 1f);
            Assert.Equal(200f, viewport.MaxScroll, 3);

            // 内容比视口还短：没有可滚的距离。
            UiViewport shortOne = MakeViewport(80f, 20f, 1f);
            Assert.Equal(0f, shortOne.MaxScroll, 3);
        }

        [Fact]
        public void TheScrollOffset_IsClampedToZeroAndToMaxScroll()
        {
            UiViewport viewport = MakeViewport(300f, 20f, 1f);

            viewport.ScrollOffset = -50f;
            Assert.Equal(0f, viewport.ScrollOffset, 3);

            viewport.ScrollOffset = 10_000f;
            Assert.Equal(viewport.MaxScroll, viewport.ScrollOffset, 3);
        }

        [Fact]
        public void TheWheelInTheMiddle_IsConsumed_AndMovesByRowHeightTimesWheelLines()
        {
            UiViewport viewport = MakeViewport(300f, 20f, 3f);
            viewport.ScrollOffset = 100f;

            float step = viewport.RowHeight * viewport.WheelLines;
            bool consumed = viewport.OnWheel(120f, new SKPoint(50f, 50f));

            Assert.True(consumed);
            Assert.Equal(100f - step, viewport.ScrollOffset, 3);
        }

        [Fact]
        public void TheWheelAtTheTop_IsNotConsumed()
        {
            UiViewport viewport = MakeViewport(300f, 20f, 3f);
            viewport.ScrollOffset = 0f;

            Assert.False(viewport.OnWheel(120f, new SKPoint(50f, 50f)));
            Assert.Equal(0f, viewport.ScrollOffset, 3);
        }

        [Fact]
        public void TheWheelAtTheBottom_IsNotConsumed()
        {
            UiViewport viewport = MakeViewport(300f, 20f, 3f);
            viewport.ScrollOffset = viewport.MaxScroll;

            Assert.False(viewport.OnWheel(-120f, new SKPoint(50f, 50f)));
            Assert.Equal(viewport.MaxScroll, viewport.ScrollOffset, 3);
        }

        [Fact]
        public void TheWheelOutsideTheViewport_IsNotConsumed()
        {
            UiViewport viewport = MakeViewport(300f, 20f, 3f);
            viewport.ScrollOffset = 100f;

            Assert.False(viewport.OnWheel(120f, new SKPoint(150f, 150f)));
            Assert.Equal(100f, viewport.ScrollOffset, 3);
        }

        [Fact]
        public void AfterScrolling_TheHitTestStillFindsTheSameSpot()
        {
            UiViewport viewport = MakeViewport(300f, 20f, 1f);
            ContentChild child = new ContentChild { ContentRect = new SKRect(10f, 10f, 50f, 22f) };
            viewport.Add(child);
            viewport.Arrange(new SKRect(0f, 0f, 100f, 100f));
            viewport.ScrollOffset = 10f;

            // 表面点 (20,5) 换算成内容点 (20,15) → 落在子节点上。
            Assert.Same(child, viewport.HitChild(new SKPoint(20f, 5f)));

            // 反证：不换算就命不中——子节点在内容坐标里 y 从 10 起。
            Assert.False(child.HitTest(new SKPoint(20f, 5f)));

            // 偏移只加一次：加两次会落到 (20,25)，那已经在子节点外面了。
            Assert.False(child.HitTest(new SKPoint(20f, 25f)));
        }

        [Fact]
        public void MapToSurface_AndTheHitTest_UseTheSameScrollOffset()
        {
            UiViewport viewport = MakeViewport(300f, 20f, 1f);
            ContentChild child = new ContentChild { ContentRect = new SKRect(10f, 10f, 50f, 22f) };
            viewport.Add(child);
            viewport.Arrange(new SKRect(0f, 0f, 100f, 100f));
            viewport.ScrollOffset = 30f;

            SKRect content = new SKRect(10f, 40f, 50f, 60f);
            SKRect surface = viewport.MapToSurface(content);

            Assert.Equal(content.Top - viewport.ScrollOffset, surface.Top, 3);
            Assert.Equal(content.Bottom - viewport.ScrollOffset, surface.Bottom, 3);
            Assert.Equal(content.Left, surface.Left, 3);
            Assert.Equal(content.Right, surface.Right, 3);

            // 弹层用的坐标换算走的是同一个偏移，两边不许各算各的。
            SKRect mapped = UiSurfaceMapping.ToSurface(content, child);
            Assert.Equal(surface.Top, mapped.Top, 3);
            Assert.Equal(surface.Bottom, mapped.Bottom, 3);
        }

        [Fact]
        public void TheScrollOffsetDoesNotChangeTheMapping_WhenItIsZero()
        {
            UiViewport viewport = MakeViewport(300f, 20f, 1f);
            ContentChild child = new ContentChild { ContentRect = new SKRect(10f, 10f, 50f, 22f) };
            viewport.Add(child);
            viewport.Arrange(new SKRect(0f, 0f, 100f, 100f));
            viewport.ScrollOffset = 0f;

            SKRect content = new SKRect(10f, 40f, 50f, 60f);
            SKRect mapped = UiSurfaceMapping.ToSurface(content, child);

            Assert.Equal(content.Top, mapped.Top, 3);
            Assert.Equal(content.Bottom, mapped.Bottom, 3);
        }

        [Fact]
        public void Painting_ClipsToTheViewport_AndShiftsTheContentByTheScrollOffset()
        {
            using (LegEHost host = new LegEHost(200, 200, 1f))
            {
                host.Clear(SKColors.White);

                UiViewport viewport = MakeViewport(300f, 20f, 1f);
                ContentChild child = new ContentChild
                {
                    ContentRect = new SKRect(10f, 10f, 50f, 30f),
                    PaintBody = true,
                    BodyColor = new SKColor(20, 20, 20),
                };
                viewport.Add(child);
                viewport.Arrange(new SKRect(0f, 0f, 100f, 100f));
                viewport.ScrollOffset = 10f;

                viewport.Paint(host.Canvas, UiTheme.Light());
                host.Flush();

                SKPixmap? pixmap = host.PeekPixels();
                Assert.NotNull(pixmap);

                // 正对照：滚了 10 之后，子节点的内容矩形 (10,10)-(50,30) 落在表面 (10,0)-(50,20)。
                int ink = LegEPixels.CountNonWhite(pixmap!, new SKRectI(10, 0, 50, 20));
                Assert.True(ink > 0, "滚动之后子节点应当画在表面上移后的位置，实测墨像素 " + ink);

                // 负对照：同一块表面上，子节点下面那一段必须是空的。
                int below = LegEPixels.CountNonWhite(pixmap!, new SKRectI(10, 20, 50, 30));
                Assert.Equal(0, below);
            }
        }

        /// <summary>内容坐标固定的子节点：视口排布时按内容坐标摆，不跟着视口矩形走。</summary>
        private sealed class ContentChild : LegEWidget
        {
            /// <summary>内容坐标下的矩形。</summary>
            public SKRect ContentRect { get; set; }

            /// <inheritdoc />
            public override void Arrange(SKRect finalRect)
            {
                Bounds = ContentRect;
            }
        }
    }
}
