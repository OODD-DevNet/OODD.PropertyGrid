// 重量层弹层的落位与"绝不抢焦点"。
//
// 这一条守的是探针阶段真栽过的两个坑：
//   1. 弹层位置乘了两次缩放——内核交出来的 DeviceRect 已经是设备像素，
//      再乘一次就打到隔壁格子，100% 下看不太出来，200% 下明显错位；
//   2. 弹层一激活就把键盘通道打断（症状：下拉一开，主表面再也收不到字符与 IME 消息）。
//      所以 Activate 留在契约里只是为了**可被记账**，适配层一次都不许调。
//
// 取证靠一个记账的假窗口：开窗次数、最近一次的屏幕矩形、Hide 次数、Activate 次数。
// 反证口径：每一条"没有发生"（没开、没激活）都配一条"确实发生"（开出去了、Hide 真到了），
// 否则把整个弹层短路成空实现也能全过。

using System;
using System.Collections.Generic;
using SkiaSharp;
using OODD.Ui.Core;
using Xunit;

namespace OODD.Ui.Hosts.WinForms.Tests
{
    public sealed class PopupLayerTests
    {
        /// <summary>
        /// 屏幕矩形 = 表面原点 + 内核给的设备矩形，只做一次平移。
        /// 故意让设备矩形是逻辑矩形的两倍：如果本层按逻辑矩形（或又乘了一次）来摆，
        /// 落点就会是 40x20 而不是 80x40。
        /// </summary>
        [Fact]
        public void 弹层按内核给的设备矩形落位且只平移一次()
        {
            FakePopupWindow window = new FakePopupWindow();
            FakeSurfaceOrigin origin = new FakeSurfaceOrigin(37, 51);
            WinFormsPopupLayer layer = new WinFormsPopupLayer(window, origin);

            PopupRequest request = new PopupRequest
            {
                LogicalRect = new SKRect(20f, 10f, 60f, 30f),
                DeviceRect = new SKRect(40f, 20f, 120f, 60f),
                Items = new List<string> { "甲", "乙" },
                SelectedIndex = 1,
                OwnerCellIndex = 3
            };

            Assert.True(layer.TryShowPopup(request));
            Assert.Equal(1, layer.ShowCount);
            Assert.Equal(new SKRectI(77, 71, 157, 111), layer.LastScreenRect);

            // 宽高取的是设备矩形的宽高（80x40），不是逻辑矩形的（40x20）。
            Assert.Equal(80, window.LastWidth);
            Assert.Equal(40, window.LastHeight);
        }

        /// <summary>候选项与选中下标原样交给窗口——本层不重排也不解释。</summary>
        [Fact]
        public void 候选项与选中下标原样转发()
        {
            FakePopupWindow window = new FakePopupWindow();
            WinFormsPopupLayer layer = new WinFormsPopupLayer(window, new FakeSurfaceOrigin(0, 0));

            PopupRequest request = new PopupRequest
            {
                DeviceRect = new SKRect(0f, 0f, 100f, 48f),
                Items = new List<string> { "A", "B", "C" },
                SelectedIndex = -1
            };

            Assert.True(layer.TryShowPopup(request));
            Assert.Equal(new[] { "A", "B", "C" }, window.LastItems);
            Assert.Equal(-1, window.LastSelectedIndex);
        }

        /// <summary>
        /// 非整数坐标按四舍五入（远离零）落到整数像素，x 与 y 口径一致。
        /// 截断会让候选窗在 150% 这类缩放下系统性偏左上半个像素。
        /// </summary>
        [Fact]
        public void 落位按整数像素四舍五入()
        {
            FakePopupWindow window = new FakePopupWindow();
            WinFormsPopupLayer layer = new WinFormsPopupLayer(window, new FakeSurfaceOrigin(10, 10));

            PopupRequest request = new PopupRequest
            {
                DeviceRect = new SKRect(0.5f, 1.5f, 20.5f, 15.5f),
                Items = new List<string> { "A" }
            };

            Assert.True(layer.TryShowPopup(request));
            Assert.Equal(11, window.LastX);
            Assert.Equal(12, window.LastY);
            Assert.Equal(20, window.LastWidth);
            Assert.Equal(14, window.LastHeight);
        }

        /// <summary>
        /// 反证：零面积的设备矩形不开窗。
        /// 这一条挡住"内核还没算好就先开一块 0x0"——WinForms 上那会变成一个
        /// 看不见却抢走一次布局的顶层窗，而且 ShowCount 会白记一笔。
        /// </summary>
        [Fact]
        public void 反证_零面积不开窗()
        {
            FakePopupWindow window = new FakePopupWindow();
            WinFormsPopupLayer layer = new WinFormsPopupLayer(window, new FakeSurfaceOrigin(5, 5));

            PopupRequest empty = new PopupRequest
            {
                DeviceRect = new SKRect(20f, 20f, 20f, 60f),
                Items = new List<string> { "A" }
            };

            Assert.False(layer.TryShowPopup(empty));
            Assert.Equal(0, layer.ShowCount);
            Assert.False(window.WasShown);

            // 正对照：同一块 layer，给它有面积的矩形就真开出去——
            // 证明上面那个 false 来自判据，不是来自"这个 layer 根本不开窗"。
            PopupRequest sized = new PopupRequest
            {
                DeviceRect = new SKRect(20f, 20f, 80f, 60f),
                Items = new List<string> { "A" }
            };
            Assert.True(layer.TryShowPopup(sized));
            Assert.Equal(1, layer.ShowCount);
        }

        /// <summary>
        /// 反证：窄到不足半个像素的矩形不开窗（四舍五入之后宽为 0）。
        /// 配一条 0.6 → 1 的正对照，免得判据被写成"一律不开"。
        /// </summary>
        [Fact]
        public void 反证_宽度舍到零不开窗()
        {
            FakePopupWindow window = new FakePopupWindow();
            WinFormsPopupLayer layer = new WinFormsPopupLayer(window, new FakeSurfaceOrigin(0, 0));

            Assert.False(layer.TryShowPopup(new PopupRequest
            {
                DeviceRect = new SKRect(0f, 0f, 0.4f, 20f),
                Items = new List<string> { "A" }
            }));

            Assert.True(layer.TryShowPopup(new PopupRequest
            {
                DeviceRect = new SKRect(0f, 0f, 0.6f, 20f),
                Items = new List<string> { "A" }
            }));
            Assert.Equal(1, window.LastWidth);
        }

        /// <summary>
        /// 反证：本层一次都不许激活弹层。
        /// 正对照在下面那条里（Hide 真到了窗口），所以"计数全零"不是假窗口本身失灵。
        /// </summary>
        [Fact]
        public void 反证_不开也不抢焦点()
        {
            FakePopupWindow window = new FakePopupWindow();
            WinFormsPopupLayer layer = new WinFormsPopupLayer(window, new FakeSurfaceOrigin(0, 0));

            Assert.True(layer.TryShowPopup(new PopupRequest
            {
                DeviceRect = new SKRect(0f, 0f, 100f, 50f),
                Items = new List<string> { "A", "B" }
            }));
            layer.HidePopup();

            Assert.Equal(0, window.ActivateCount);
            Assert.True(window.WasShown, "开窗这一步没真的发生，那 Activate 计数为 0 就没有意义");
            Assert.Equal(1, window.HideCount);
        }

        /// <summary>
        /// 正对照：假窗口自己确实记得到 Activate。
        /// 上面那条"等于 0"必须有这条撑着，否则可能只是记账器是个空壳。
        /// </summary>
        [Fact]
        public void 假窗口确实记得到激活()
        {
            FakePopupWindow window = new FakePopupWindow();
            window.Activate();
            Assert.Equal(1, window.ActivateCount);
        }

        /// <summary>原点每帧现取，不许缓存。</summary>
        [Fact]
        public void 每次开窗都重新取原点()
        {
            FakeSurfaceOrigin origin = new FakeSurfaceOrigin(100, 100);
            FakePopupWindow window = new FakePopupWindow();
            WinFormsPopupLayer layer = new WinFormsPopupLayer(window, origin);

            PopupRequest request = new PopupRequest
            {
                DeviceRect = new SKRect(0f, 0f, 40f, 20f),
                Items = new List<string> { "A" }
            };

            Assert.True(layer.TryShowPopup(request));
            Assert.Equal(100, window.LastX);

            origin.Move(-60, -40);
            Assert.True(layer.TryShowPopup(request));
            Assert.Equal(-60, window.LastX);
            Assert.Equal(2, origin.QueryCount);
        }

        /// <summary>
        /// 反证：窗口/原点缺失时构造期就拒，不留一个"永远不开窗"的对象。
        /// </summary>
        [Fact]
        public void 反证_依赖缺失就拒构造()
        {
            Assert.Throws<ArgumentNullException>(() => new WinFormsPopupLayer(null!, new FakeSurfaceOrigin(0, 0)));
            Assert.Throws<ArgumentNullException>(() => new WinFormsPopupLayer(new FakePopupWindow(), null!));
        }

        // ---------- 记账替身 ----------

        /// <summary>记账的假弹层窗口。</summary>
        private sealed class FakePopupWindow : IWinFormsPopupWindow
        {
            public bool WasShown { get; private set; }
            public int LastX { get; private set; }
            public int LastY { get; private set; }
            public int LastWidth { get; private set; }
            public int LastHeight { get; private set; }
            public IReadOnlyList<string> LastItems { get; private set; } = new List<string>();
            public int LastSelectedIndex { get; private set; } = -2;
            public int ActivateCount { get; private set; }
            public int HideCount { get; private set; }

            public void ShowAt(int screenX, int screenY, int width, int height,
                               IReadOnlyList<string> items, int selectedIndex)
            {
                WasShown = true;
                LastX = screenX;
                LastY = screenY;
                LastWidth = width;
                LastHeight = height;
                LastItems = items;
                LastSelectedIndex = selectedIndex;
            }

            public void Hide()
            {
                HideCount++;
            }

            public void Activate()
            {
                ActivateCount++;
            }
        }

        /// <summary>记账的假表面原点。</summary>
        private sealed class FakeSurfaceOrigin : IWinFormsSurfaceOrigin
        {
            private int _x;
            private int _y;

            public FakeSurfaceOrigin(int x, int y)
            {
                _x = x;
                _y = y;
            }

            public int QueryCount { get; private set; }

            public void Move(int x, int y)
            {
                _x = x;
                _y = y;
            }

            public void GetSurfaceOrigin(out int screenX, out int screenY)
            {
                QueryCount++;
                screenX = _x;
                screenY = _y;
            }
        }
    }
}
