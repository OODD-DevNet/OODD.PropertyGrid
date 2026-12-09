// E 腿：轻量层的绘制宿主。
//
// 这份用例守的是 src/OODD.Ui/Controls/UiLayerHost.cs 顶上那段注释里的口径：
//   1. 层宿主不参与命中：它只是块画布，铺满视口却不该把下面的格子的点击吃掉；
//   2. 轻量层为什么会被裁：它画在视口的绘制上下文里，视口的裁切照样作用在它身上；
//      重量层不由这个控件画：宿主在自己的表面上画，内核只发请求。
//
// 像素用例的正对照与负对照取自同一块表面：标记块是"这里一定有墨"的正对照，
// 弹层区是"这里不该有墨"的负对照。

using System.Collections.Generic;
using SkiaSharp;
using OODD.Ui;
using OODD.Ui.Controls;
using OODD.Ui.Core;
using OODD.Ui.Layer;
using OODD.Ui.Tests.LegE;
using Xunit;

namespace OODD.Ui.Tests.Controls
{
    public sealed class UiLayerHostTests
    {
        private static readonly SKRect MarkerRect = new SKRect(120f, 120f, 170f, 170f);
        private static readonly SKRect PopupRect = new SKRect(10f, 10f, 60f, 60f);

        [Fact]
        public void TheLayerHost_DoesNotTakeHits()
        {
            using (LegEHost host = new LegEHost(200, 200, 1f))
            using (UiRoot root = new UiRoot(host))
            {
                LegEStack scene = new LegEStack();
                root.Root.AutoStack = false;
                root.Root.Add(scene);

                LegEWidget cell = new LegEWidget { Id = "cell" };
                using (UiLayerHost layerHost = new UiLayerHost())
                {
                    scene.AddAt(cell, new SKRect(0f, 0f, 100f, 40f));
                    scene.AddAt(layerHost, new SKRect(0f, 0f, 200f, 200f));
                    root.Root.Arrange(new SKRect(0f, 0f, 200f, 200f));

                    // 层宿主铺满视口，但它自己不参与命中。
                    Assert.False(layerHost.HitTest(new SKPoint(10f, 10f)));
                    Assert.False(layerHost.HitTest(new SKPoint(150f, 150f)));

                    // 下面的格子照样能命中——点击没有被层宿主吃掉。
                    Assert.Same(cell, scene.HitChild(new SKPoint(10f, 10f)));
                }
            }
        }

        [Fact]
        public void TheLayerHost_PaintsNothing_WhenThereIsNoPopup()
        {
            using (LegEHost host = new LegEHost(200, 200, 1f))
            using (UiRoot root = new UiRoot(host))
            {
                host.Clear(SKColors.White);

                UiLayerHost layerHost = new UiLayerHost(new PopupLayerManager(root));
                layerHost.Arrange(new SKRect(0f, 0f, 200f, 200f));

                layerHost.Paint(host.Canvas, UiTheme.Light());
                host.Flush();

                SKPixmap? pixmap = host.PeekPixels();
                Assert.NotNull(pixmap);
                Assert.Equal(0, LegEPixels.CountNonWhite(pixmap!, new SKRectI(0, 0, 200, 200)));
            }
        }

        [Fact]
        public void TheLayerHost_PaintsTheLightweightPopup_ButLeavesTheHeavyOneToTheHost()
        {
            using (LegEHost host = new LegEHost(200, 200, 1f))
            using (UiRoot root = new UiRoot(host))
            {
                PopupLayerManager manager = new PopupLayerManager(root);

                using (UiLayerHost layerHost = new UiLayerHost(manager))
                {
                    layerHost.Arrange(new SKRect(0f, 0f, 200f, 200f));

                    // 正对照：标记块始终有墨，两次测量用的是同一块表面上的同一块区域。
                    LegEWidget marker = new LegEWidget { PaintBody = true, BodyColor = new SKColor(20, 20, 20) };
                    marker.Arrange(MarkerRect);
                    layerHost.Add(marker);

                    // 轻量层：宿主拒绝重量层，内核降级，层宿主负责画。
                    host.Popups.AcceptHeavy = false;
                    Assert.True(manager.Show(new BlockPopupContent(PopupRect)));
                    Assert.Equal(PopupMode.Lightweight, manager.Mode);

                    host.Clear(SKColors.White);
                    layerHost.Paint(host.Canvas, UiTheme.Light());
                    host.Flush();

                    SKPixmap? light = host.PeekPixels();
                    Assert.NotNull(light);
                    int popupInk = LegEPixels.CountNonWhite(light!, new SKRectI(10, 10, 60, 60));
                    int markerInk = LegEPixels.CountNonWhite(light!, new SKRectI(120, 120, 170, 170));
                    Assert.True(popupInk > 0, "轻量层应当由层宿主画出来，实测墨像素 " + popupInk);
                    Assert.True(markerInk > 0, "正对照：标记块在同一块表面上必须有墨，实测 " + markerInk);

                    // 重量层：宿主另开一块表面，内核不画，弹层区必须没有墨。
                    host.Popups.AcceptHeavy = true;
                    Assert.True(manager.Show(new BlockPopupContent(PopupRect)));
                    Assert.Equal(PopupMode.Heavy, manager.Mode);

                    host.Clear(SKColors.White);
                    layerHost.Paint(host.Canvas, UiTheme.Light());
                    host.Flush();

                    SKPixmap? heavy = host.PeekPixels();
                    Assert.NotNull(heavy);
                    int heavyPopupInk = LegEPixels.CountNonWhite(heavy!, new SKRectI(10, 10, 60, 60));
                    int heavyMarkerInk = LegEPixels.CountNonWhite(heavy!, new SKRectI(120, 120, 170, 170));
                    Assert.Equal(0, heavyPopupInk);
                    Assert.True(heavyMarkerInk > 0, "正对照：标记块在同一块表面上必须有墨，实测 " + heavyMarkerInk);
                }
            }
        }

        /// <summary>在给定矩形里画一块实心色的弹层内容。</summary>
        private sealed class BlockPopupContent : IPopupContent
        {
            private readonly List<string> _items = new List<string>();

            /// <summary>构造内容。</summary>
            /// <param name="rect">表面坐标下的矩形。</param>
            public BlockPopupContent(SKRect rect)
            {
                SurfaceBounds = rect;
                ContentBounds = rect;
                ItemHeight = 20f;
                _items.Add("one");
            }

            /// <inheritdoc />
            public IReadOnlyList<string> Items
            {
                get { return _items; }
            }

            /// <inheritdoc />
            public int SelectedIndex { get; set; } = -1;

            /// <inheritdoc />
            public int OwnerCellIndex { get; set; } = -1;

            /// <inheritdoc />
            public object? Payload
            {
                get { return null; }
            }

            /// <inheritdoc />
            public float ItemHeight { get; }

            /// <inheritdoc />
            public SKRect ContentBounds { get; }

            /// <inheritdoc />
            public SKRect SurfaceBounds { get; }

            /// <inheritdoc />
            public void PaintContent(SKCanvas canvas, UiTheme theme, UiPaints paints)
            {
                canvas.DrawRect(SurfaceBounds, paints.Value);
            }

            /// <inheritdoc />
            public bool SelectItem(int index)
            {
                SelectedIndex = index;
                return true;
            }
        }
    }
}
