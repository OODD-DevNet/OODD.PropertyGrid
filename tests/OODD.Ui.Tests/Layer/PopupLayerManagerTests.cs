// E 腿：弹层管理器。
//
// 这份用例守的是 src/OODD.Ui/Layer/PopupLayerManager.cs 顶上那段注释里的口径：
//   1. 择路只有一条规矩：先问宿主能不能开重量层，宿主拒绝或不支持就降级到轻量层；
//      降级不是失败——轻量层照样能用，只是会被裁。
//   2. 一条不能错的纪律：设备矩形 = 逻辑矩形 × ScaleFactor，只乘一次。
//   3. 弹层矩形要同时报两个：树坐标（内核画轻量层用）与表面坐标（宿主开重量层、命中测试用），
//      两者只差滚动偏移。
//
// 期望值全部现场量取：缩放系数从宿主上读，矩形从弹层内容上读。

using System;
using System.Collections.Generic;
using SkiaSharp;
using OODD.Ui;
using OODD.Ui.Controls;
using OODD.Ui.Core;
using OODD.Ui.Layer;
using OODD.Ui.Tests.LegE;
using Xunit;

namespace OODD.Ui.Tests.Layer
{
    public sealed class PopupLayerManagerTests
    {
        [Fact]
        public void Show_AsksTheHostFirst_AndGoesHeavyWhenTheHostAccepts()
        {
            using (LegEHost host = new LegEHost())
            using (UiRoot root = new UiRoot(host))
            {
                PopupLayerManager manager = new PopupLayerManager(root);

                Assert.True(manager.Show(new ListPopupContent(new SKRect(10f, 20f, 70f, 80f), 3, 20f)));
                Assert.True(manager.IsOpen);
                Assert.Equal(PopupMode.Heavy, manager.Mode);

                // 宿主确实收到了请求，并且拿到了候选项与锚点。
                Assert.Equal(1, host.Popups.ShowCount);
                Assert.True(host.Popups.LastRequest.HasValue, "宿主没有收到弹层请求");
                Assert.Equal(3, host.Popups.LastRequest!.Value.Items.Count);
            }
        }

        [Fact]
        public void Show_FallsBackToTheLightweightLayer_WhenTheHostRefuses()
        {
            using (LegEHost host = new LegEHost())
            using (UiRoot root = new UiRoot(host))
            {
                host.Popups.AcceptHeavy = false;
                PopupLayerManager manager = new PopupLayerManager(root);

                // 降级不是失败：弹层照样打开。
                Assert.True(manager.Show(new ListPopupContent(new SKRect(10f, 20f, 70f, 80f), 3, 20f)));
                Assert.True(manager.IsOpen);
                Assert.Equal(PopupMode.Lightweight, manager.Mode);
                Assert.Equal(1, host.Popups.ShowCount);
            }
        }

        [Fact]
        public void Show_ReplacesAnAlreadyOpenPopup()
        {
            using (LegEHost host = new LegEHost())
            using (UiRoot root = new UiRoot(host))
            {
                PopupLayerManager manager = new PopupLayerManager(root);

                manager.Show(new ListPopupContent(new SKRect(0f, 0f, 40f, 40f), 2, 20f));
                Assert.True(manager.Show(new ListPopupContent(new SKRect(0f, 50f, 40f, 90f), 2, 20f)));

                Assert.Equal(2, host.Popups.ShowCount);
                Assert.Equal(1, host.Popups.HideCount);
                Assert.Equal(50f, host.Popups.LastRequest!.Value.LogicalRect.Top, 3);
            }
        }

        [Fact]
        public void Close_IsHarmlessWhenNothingIsOpen_AndTellsTheHostOtherwise()
        {
            using (LegEHost host = new LegEHost())
            using (UiRoot root = new UiRoot(host))
            {
                PopupLayerManager manager = new PopupLayerManager(root);

                manager.Close();
                Assert.Equal(0, host.Popups.HideCount);
                Assert.False(manager.IsOpen);

                manager.Show(new ListPopupContent(new SKRect(0f, 0f, 40f, 40f), 2, 20f));
                manager.Close();
                Assert.Equal(1, host.Popups.HideCount);
                Assert.False(manager.IsOpen);
                Assert.Equal(PopupMode.None, manager.Mode);
            }
        }

        /// <summary>
        /// 开层事务只留一次失焦豁免：同步到达（Popup.IsOpen 的 setter 里）或异步排进
        /// Dispatcher 队列，都只能消费这一次。多了会让"用户真的切走窗口"也收不掉弹层。
        /// </summary>
        [Fact]
        public void Show_LeavesExactlyOneOpeningFocusLossGrace()
        {
            using (LegEHost host = new LegEHost())
            using (UiRoot root = new UiRoot(host))
            {
                PopupLayerManager manager = new PopupLayerManager(root);
                Assert.True(manager.Show(new ListPopupContent(new SKRect(0f, 0f, 40f, 40f), 2, 20f)));

                Assert.True(manager.TryConsumeOpeningFocusLoss(), "开层应留一次豁免");
                Assert.False(manager.TryConsumeOpeningFocusLoss(), "豁免只能消费一次");
                Assert.True(manager.IsOpen, "消费豁免不该把层本身收掉");
            }
        }

        /// <summary>
        /// 卸载终态走 Close()：必须无条件收层（不受开层豁免影响），并把没消费的豁免
        /// 一并清掉，否则它会误免掉下一次与本次弹层无关的失焦。宿主窗口也要一起关。
        /// </summary>
        [Fact]
        public void Close_OverridesTheOpeningGrace_AndClearsIt()
        {
            using (LegEHost host = new LegEHost())
            using (UiRoot root = new UiRoot(host))
            {
                PopupLayerManager manager = new PopupLayerManager(root);
                Assert.True(manager.Show(new ListPopupContent(new SKRect(0f, 0f, 40f, 40f), 2, 20f)));
                Assert.True(manager.IsOpen);

                manager.Close();

                Assert.False(manager.IsOpen);
                Assert.Equal(PopupMode.None, manager.Mode);
                Assert.True(host.Popups.HideCount == 1,
                    "宿主弹层窗口要一起关掉，实际=" + host.Popups.HideCount);
                Assert.False(manager.TryConsumeOpeningFocusLoss(), "层都收了，豁免不能留到下一次失焦");
            }
        }

        [Fact]
        public void TheDeviceRect_IsTheLogicalRectTimesTheScaleFactor_AndOnlyOnce()
        {
            using (LegEHost host = new LegEHost(400, 400, 2f))
            using (UiRoot root = new UiRoot(host))
            {
                PopupLayerManager manager = new PopupLayerManager(root);
                SKRect logical = new SKRect(10f, 20f, 70f, 80f);

                manager.Show(new ListPopupContent(logical, 3, 20f));

                Assert.Equal(host.ScaleFactor, manager.ScaleFactor, 3);
                PopupRequest request = host.Popups.LastRequest!.Value;
                Assert.Equal(logical.Left * host.ScaleFactor, request.DeviceRect.Left, 3);
                Assert.Equal(logical.Top * host.ScaleFactor, request.DeviceRect.Top, 3);
                Assert.Equal(logical.Right * host.ScaleFactor, request.DeviceRect.Right, 3);
                Assert.Equal(logical.Bottom * host.ScaleFactor, request.DeviceRect.Bottom, 3);

                // 反证：换算两次就错了（探针阶段量过这件事）。
                SKRect twice = PopupLayerManager.ScaleToDevice(request.DeviceRect, host.ScaleFactor);
                Assert.NotEqual(request.DeviceRect.Right, twice.Right, 3);
            }
        }

        [Fact]
        public void HitTest_UsesTheSurfaceBounds()
        {
            using (LegEHost host = new LegEHost())
            using (UiRoot root = new UiRoot(host))
            {
                PopupLayerManager manager = new PopupLayerManager(root);
                SKRect surface = new SKRect(20f, 30f, 80f, 90f);
                manager.Show(new ListPopupContent(surface, 3, 20f));

                Assert.True(manager.HitTest(new SKPoint(50f, 50f)));
                Assert.False(manager.HitTest(new SKPoint(10f, 10f)));
                Assert.False(manager.HitTest(new SKPoint(100f, 100f)));
            }
        }

        [Fact]
        public void SelectAt_ComputesTheIndexFromTheYOffset_AndClosesThePopup()
        {
            using (LegEHost host = new LegEHost())
            using (UiRoot root = new UiRoot(host))
            {
                PopupLayerManager manager = new PopupLayerManager(root);
                ListPopupContent content = new ListPopupContent(new SKRect(0f, 100f, 60f, 160f), 3, 20f);
                manager.Show(content);

                // 第二项：y 偏移落在 20..40 之间。
                Assert.True(manager.SelectAt(new SKPoint(10f, 125f)));
                Assert.Equal(1, content.SelectedIndex);
                Assert.False(manager.IsOpen);

                // 弹层已经关了，再选就没有意义了。
                Assert.False(manager.SelectAt(new SKPoint(10f, 125f)));
            }
        }

        [Fact]
        public void SelectAt_OutsideThePopup_ChangesNothing()
        {
            using (LegEHost host = new LegEHost())
            using (UiRoot root = new UiRoot(host))
            {
                PopupLayerManager manager = new PopupLayerManager(root);
                ListPopupContent content = new ListPopupContent(new SKRect(0f, 0f, 60f, 60f), 3, 20f);
                manager.Show(content);

                Assert.False(manager.SelectAt(new SKPoint(200f, 200f)));
                Assert.Equal(-1, content.SelectedIndex);
                Assert.True(manager.IsOpen);
            }
        }

        [Fact]
        public void ThePopupRect_ReachesTheHostInSurfaceCoordinates_UsingTheSameScrollOffset()
        {
            using (LegEHost host = new LegEHost())
            using (UiRoot root = new UiRoot(host))
            {
                PopupLayerManager manager = new PopupLayerManager(root);

                // 弹层挂在视口里：树坐标与表面坐标只差一个滚动偏移。
                UiViewport viewport = new UiViewport { ContentHeight = 500f, RowHeight = 20f };
                root.Root.Add(viewport);
                root.Root.Arrange(new SKRect(0f, 0f, 200f, 200f));
                viewport.Arrange(new SKRect(0f, 0f, 100f, 100f));

                LegEWidget content = new LegEWidget();
                viewport.Add(content);

                SKRect treeRect = new SKRect(0f, 150f, 60f, 210f);
                SKRect surfaceRect = UiSurfaceMapping.ToSurface(treeRect, content);
                viewport.ScrollOffset = 40f;
                SKRect surfaceAfterScroll = UiSurfaceMapping.ToSurface(treeRect, content);

                // 表面坐标 = 树坐标 − 滚动偏移，两边用同一个偏移。
                Assert.Equal(treeRect.Top - viewport.ScrollOffset, surfaceAfterScroll.Top, 3);
                Assert.NotEqual(surfaceRect.Top, surfaceAfterScroll.Top, 3);

                manager.Show(new ListPopupContent(surfaceAfterScroll, 3, 20f));
                PopupRequest request = host.Popups.LastRequest!.Value;
                Assert.Equal(surfaceAfterScroll.Top, request.LogicalRect.Top, 3);
            }
        }

        [Fact]
        public void Show_ReturnsFalse_WhenTheContentIsNull()
        {
            using (LegEHost host = new LegEHost())
            using (UiRoot root = new UiRoot(host))
            {
                PopupLayerManager manager = new PopupLayerManager(root);
                Assert.False(manager.Show(null!));
                Assert.False(manager.IsOpen);
            }
        }

        /// <summary>
        /// 重量层高亮必须跟随键盘内容，而不是开层时那份请求里的已提交值快照。
        /// 这是六条腿"重画了但高亮不动"的根因所在：内容侧 Changed 已经转发成
        /// ContentChanged，缺的只是宿主能问的"现在该画哪行"。
        /// </summary>
        [Fact]
        public void DisplayedIndex_FollowsKeyboardHighlight_WithoutTouchingSubmittedValue()
        {
            using (LegEHost host = new LegEHost())
            using (UiRoot root = new UiRoot(host))
            {
                PopupLayerManager manager = new PopupLayerManager(root);
                KeyboardListPopupContent content = new KeyboardListPopupContent(new SKRect(0f, 0f, 60f, 60f), 4);
                content.SelectedIndex = 0;
                int changes = 0;
                manager.ContentChanged += () => changes++;

                Assert.True(manager.Show(content));
                Assert.Equal(0, manager.DisplayedIndex);

                Assert.True(content.Move(2));
                Assert.True(changes == 1, "键盘挪高亮必须通知宿主重画");
                Assert.True(manager.DisplayedIndex == 2, "显示高亮应跟着键盘走");
                Assert.True(content.SelectedIndex == 0, "已提交值不能因为挪高亮而改变");
                Assert.True(manager.LastRequest!.Value.SelectedIndex == 0, "开层请求快照不该被就地改写");

                Assert.True(content.Confirm());
                Assert.True(content.SelectedIndex == 2, "回车才把高亮写成值");
                Assert.Equal(2, manager.DisplayedIndex);
            }
        }

        /// <summary>不认键盘契约的内容（flags / 日历 / 拾色器）走老口径，显示高亮就是已提交值。</summary>
        [Fact]
        public void DisplayedIndex_FallsBackToSelectedIndex_ForNonKeyboardContent()
        {
            using (LegEHost host = new LegEHost())
            using (UiRoot root = new UiRoot(host))
            {
                PopupLayerManager manager = new PopupLayerManager(root);
                ListPopupContent content = new ListPopupContent(new SKRect(0f, 0f, 60f, 60f), 3, 20f);
                content.SelectedIndex = 2;

                Assert.True(manager.Show(content));
                Assert.Equal(2, manager.DisplayedIndex);
                manager.Close();
                Assert.True(manager.DisplayedIndex == -1, "收层后没有可显示的高亮");
            }
        }

        /// <summary>
        /// 窗口化弹层的三项显示参数由内核统一给出，六条腿不再各自拿"总高 ÷ 全量项数"反推行高。
        /// 滚动后首项与剩余行数都要跟着变，否则"画的是第 N 行、命中的是另一行"。
        /// </summary>
        [Fact]
        public void DisplayWindow_ForWindowedContent_FollowsFirstVisibleAndShrinksAtEnd()
        {
            using (LegEHost host = new LegEHost())
            using (UiRoot root = new UiRoot(host))
            {
                PopupLayerManager manager = new PopupLayerManager(root);
                WindowedListPopupContent content = new WindowedListPopupContent(100, 12, 20f, 3);

                Assert.True(manager.Show(content));
                Assert.Equal(3, manager.DisplayFirstIndex);
                Assert.Equal(12, manager.DisplayItemCount);
                Assert.Equal(20f, manager.DisplayItemHeight, 1);
                Assert.Equal(12, manager.DisplayItems.Count);
                Assert.True(manager.DisplayItems[0] == "item3", "显示切片必须从窗口首项开始");

                Assert.True(manager.WheelScroll(-120f));   // 向下滚一格：首项 +1
                Assert.Equal(4, manager.DisplayFirstIndex);
                Assert.Equal(12, manager.DisplayItemCount);
                Assert.True(manager.DisplayItems[0] == "item4", "滚动后显示切片要跟着走");

                for (int i = 0; i < 100; i++) manager.WheelScroll(-120f);
                Assert.True(manager.DisplayFirstIndex == 88, "首项钳到 maxFirst = 100-12");
                Assert.Equal(12, manager.DisplayItemCount);

                content.TruncateTo(90);
                Assert.True(manager.DisplayItemCount == 2, "剩余不足一窗时行数要收缩，不能多画空行");
            }
        }

        /// <summary>不认窗口契约的内容保持老口径：从头画、全量行、内容自己的行高。</summary>
        [Fact]
        public void DisplayWindow_ForPlainContent_UsesAllItems()
        {
            using (LegEHost host = new LegEHost())
            using (UiRoot root = new UiRoot(host))
            {
                PopupLayerManager manager = new PopupLayerManager(root);
                ListPopupContent content = new ListPopupContent(new SKRect(0f, 0f, 60f, 60f), 3, 24f);

                Assert.True(manager.Show(content));
                Assert.Equal(0, manager.DisplayFirstIndex);
                Assert.Equal(3, manager.DisplayItemCount);
                Assert.Equal(24f, manager.DisplayItemHeight, 1);
                Assert.False(manager.WheelScroll(-120f), "老内容不消费滚轮，弹层照旧关");
            }
        }

        /// <summary>候选项可数的弹层内容。</summary>
        private sealed class ListPopupContent : IPopupContent
        {
            private readonly List<string> _items = new List<string>();

            /// <summary>构造内容。</summary>
            /// <param name="surfaceBounds">表面坐标下的矩形。</param>
            /// <param name="itemCount">候选项数量。</param>
            /// <param name="itemHeight">单项高度。</param>
            public ListPopupContent(SKRect surfaceBounds, int itemCount, float itemHeight)
            {
                SurfaceBounds = surfaceBounds;
                ContentBounds = surfaceBounds;
                ItemHeight = itemHeight;
                for (int i = 0; i < itemCount; i++) _items.Add("item" + i);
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
                canvas.DrawRect(SurfaceBounds, paints.PopupBg);
            }

            /// <inheritdoc />
            public bool SelectItem(int index)
            {
                if (index < 0 || index >= _items.Count) return false;
                SelectedIndex = index;
                return true;
            }
        }

        /// <summary>认键盘的弹层内容假件：高亮与已提交值分开记，便于验证两者不串。</summary>
        private sealed class KeyboardListPopupContent : IPopupContent, IPopupMutableContent, IPopupKeyboardContent
        {
            private readonly List<string> _items = new List<string>();
            private int _highlight;

            public KeyboardListPopupContent(SKRect bounds, int itemCount)
            {
                SurfaceBounds = bounds;
                ContentBounds = bounds;
                ItemHeight = 20f;
                for (int i = 0; i < itemCount; i++) _items.Add("item" + i);
            }

            public event Action? Changed;

            public IReadOnlyList<string> Items { get { return _items; } }
            public int SelectedIndex { get; set; } = -1;
            public int OwnerCellIndex { get; set; } = -1;
            public object? Payload { get { return null; } }
            public float ItemHeight { get; }
            public SKRect ContentBounds { get; }
            public SKRect SurfaceBounds { get; }

            public int HighlightedIndex { get { return _highlight; } }

            public bool Move(int delta)
            {
                int next = _highlight + delta;
                if (next < 0) next = 0;
                if (next >= _items.Count) next = _items.Count - 1;
                if (next != _highlight)
                {
                    _highlight = next;
                    Changed?.Invoke();
                }
                return true;
            }

            public bool Confirm()
            {
                if (_highlight < 0 || _highlight >= _items.Count) return false;
                SelectedIndex = _highlight;
                return true;
            }

            public void PaintContent(SKCanvas canvas, UiTheme theme, UiPaints paints)
            {
                canvas.DrawRect(SurfaceBounds, paints.PopupBg);
            }

            public bool SelectItem(int index)
            {
                if (index < 0 || index >= _items.Count) return false;
                SelectedIndex = index;
                _highlight = index;
                return true;
            }
        }

        /// <summary>窗口化内容假件：首项可滚、项数可截，用来钉住显示窗口参数。</summary>
        private sealed class WindowedListPopupContent : IPopupWindowedListContent
        {
            private readonly List<string> _items = new List<string>();
            private int _first;

            public WindowedListPopupContent(int itemCount, int visibleCount, float itemHeight, int first)
            {
                for (int i = 0; i < itemCount; i++) _items.Add("item" + i);
                VisibleItemCount = visibleCount;
                ItemHeight = itemHeight;
                _first = first;
                SelectedIndex = first;
            }

            public IReadOnlyList<string> Items { get { return _items; } }
            public int SelectedIndex { get; set; }
            public int OwnerCellIndex { get { return -1; } }
            public object? Payload { get { return null; } }
            public float ItemHeight { get; }
            public SKRect ContentBounds { get { return new SKRect(0f, 0f, 100f, 100f); } }
            public SKRect SurfaceBounds { get { return ContentBounds; } }
            public int VisibleItemCount { get; }
            public int FirstVisibleIndex { get { return _first; } }

            public void TruncateTo(int count)
            {
                while (_items.Count > count) _items.RemoveAt(_items.Count - 1);
            }

            public bool WheelScroll(float delta)
            {
                int maxFirst = _items.Count - VisibleItemCount;
                if (maxFirst < 0) maxFirst = 0;
                int next = _first - (int)Math.Round(delta / 120f);
                if (next < 0) next = 0;
                if (next > maxFirst) next = maxFirst;
                _first = next;
                return true;
            }

            public bool SelectVisibleAt(SKPoint point)
            {
                int row = (int)(point.Y / ItemHeight);
                if (row < 0 || row >= VisibleItemCount) return false;
                if (_first + row >= _items.Count) return false;
                return SelectItem(_first + row);
            }

            public void PaintContent(SKCanvas canvas, UiTheme theme, UiPaints paints)
            {
                canvas.DrawRect(SurfaceBounds, paints.PopupBg);
            }

            public bool SelectItem(int index)
            {
                if (index < 0 || index >= _items.Count) return false;
                SelectedIndex = index;
                return true;
            }
        }
    }
}
