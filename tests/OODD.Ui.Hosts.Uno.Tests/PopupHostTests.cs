// 弹层：宿主真的能接住一块重量层。
//
// Uno 这一腿有独立的 Popup 视觉层，所以 A 层声明 SupportsHeavyPopup = true，
// 基座把它当重量层宿主（PopupHost 非空），下拉/枚举候选走独立表面而不是被裁切的轻量层。
//
// 触发方式刻意是**点击**而不是直接调 DropdownEditor.OpenPopup()：
// 直接调那条路走不到"给下拉接上弹层服务"那一步，测出来的"能弹"绕过了内核的接线。
//
// 反证：点文本属性的值格 → 一次弹层请求都不该有（挡住"任何点击都弹个东西"）。
// 锚点这一条是这条腿自己补的：内核建下拉编辑器时没写 OwnerCellIndex，
// A 层在派发指针事件之前用**内核自己的命中测试**补上（不另算一套几何），
// 所以断言是"锚点必须正好等于我点的那一行"，而不是只要求"非负"。

using System;
using System.Collections.Generic;
using SkiaSharp;
using OODD.PropertyGrid.Samples;
using OODD.Ui;
using OODD.Ui.Core;
using Xunit;

namespace OODD.Ui.Hosts.Uno.Tests
{
    public sealed class PopupHostTests
    {
        /// <summary>正对照：点枚举的值格 → 宿主收到一份能直接画出来的弹层请求。</summary>
        [Fact]
        public void 点枚举的值格会向宿主要弹层()
        {
            using UnoHarness harness = new UnoHarness(new DeviceModel());
            harness.Render();

            int enumRow = harness.RowIndexOfValueType(typeof(RunMode));
            Assert.True(enumRow >= 0, "样例模型里没有 RunMode 类型的属性");

            harness.ClickValueCell(enumRow);

            PopupRequest request = Assert.Single(harness.PopupRequests);
            Assert.Equal(enumRow, request.OwnerCellIndex);
            Assert.NotNull(request.Items);
            Assert.True(request.Items!.Count > 0, "弹层请求没有候选项");
            Assert.True(UiRects.HasArea(request.DeviceRect), "弹层的设备矩形没有面积");
            Assert.True(UiRects.HasArea(request.LogicalRect), "弹层的逻辑矩形没有面积");
        }

        /// <summary>
        /// 反证：点文本属性的值格 → 不该有弹层请求。
        /// 正对照在同一个测试台上：换成枚举那一格就必须弹。
        /// </summary>
        [Fact]
        public void 反证_点文本的值格不会要弹层()
        {
            var model = new DeviceModel();
            using UnoHarness harness = new UnoHarness(model);
            harness.Render();

            int textRow = harness.RowIndexOfEditableValue(model.Name);
            Assert.True(textRow >= 0, "行投影里找不到可编辑的名称那一格");
            harness.ClickValueCell(textRow);
            Assert.Empty(harness.PopupRequests);

            int enumRow = harness.RowIndexOfValueType(typeof(RunMode));
            Assert.True(enumRow >= 0, "样例模型里没有 RunMode 类型的属性");
            harness.ClickValueCell(enumRow);
            Assert.NotEmpty(harness.PopupRequests);
        }

        /// <summary>
        /// 锚点必须是**点的那一行**：这条钉住 A 层那份补锚点的手续
        /// （内核给的请求里 OwnerCellIndex 恒为 -1，宿主不知道该把选择写回哪一格）。
        /// 反证的另一半在同一个台子上：换一个格子点，锚点跟着换。
        /// </summary>
        [Fact]
        public void 弹层锚点跟着点的行走()
        {
            using UnoHarness harness = new UnoHarness(new DeviceModel());
            harness.Render();

            int enumRow = harness.RowIndexOfValueType(typeof(RunMode));
            Assert.True(enumRow >= 0, "样例模型里没有 RunMode 类型的属性");
            harness.ClickValueCell(enumRow);

            PopupRequest first = harness.PopupRequests[harness.PopupRequests.Count - 1];
            Assert.Equal(enumRow, first.OwnerCellIndex);

            // 收掉再点同一格以外的另一格（找另一格也用现场判据，不写行号）。
            harness.Host.ClosePopup();
            int otherRow = -1;
            for (int i = 0; i < harness.Grid.Rows.Count; i++)
            {
                if (i == enumRow) continue;
                if (harness.Grid.RowWidgetAt(i) == null) continue;
                if (harness.Grid.Rows[i].Value is Enum)
                {
                    otherRow = i;
                    break;
                }
            }

            if (otherRow < 0) return;   // 只有一格枚举时这条路没有第二个样本，直接放过
            harness.ClickValueCell(otherRow);

            PopupRequest second = harness.PopupRequests[harness.PopupRequests.Count - 1];
            Assert.NotEqual(first.OwnerCellIndex, second.OwnerCellIndex);
            Assert.Equal(otherRow, second.OwnerCellIndex);
        }

        /// <summary>收弹层也要通知宿主（壳层那块独立表面得跟着关）。</summary>
        [Fact]
        public void 关闭弹层会通知宿主()
        {
            using UnoHarness harness = new UnoHarness(new DeviceModel());
            harness.Render();

            int enumRow = harness.RowIndexOfValueType(typeof(RunMode));
            harness.ClickValueCell(enumRow);
            Assert.NotEmpty(harness.PopupRequests);

            int before = harness.PopupClosedCount;
            harness.Host.ClosePopup();
            Assert.True(harness.PopupClosedCount > before, "宿主没收到收弹层的通知");
        }

        /// <summary>
        /// 弹层请求的两个矩形：scale=1 时设备矩形必须与逻辑矩形逐点相等
        /// （多乘一次就不等了）；scale=2 时设备矩形必须是逻辑矩形的两倍大。
        /// 宿主摆放时只在这一处用它，别的路径不许再乘。
        /// </summary>
        [Fact]
        public void 弹层矩形的缩放只做一次()
        {
            using UnoHarness atOne = new UnoHarness(new DeviceModel());
            atOne.Render(1f);
            int enumRowOne = atOne.RowIndexOfValueType(typeof(RunMode));
            atOne.ClickValueCell(enumRowOne);
            PopupRequest one = Assert.Single(atOne.PopupRequests);
            Assert.True(UiRects.HasArea(one.LogicalRect));

            // 1 倍：设备 == 逻辑。
            Assert.Equal(one.LogicalRect.Left, one.DeviceRect.Left, 3);
            Assert.Equal(one.LogicalRect.Top, one.DeviceRect.Top, 3);
            Assert.Equal(one.LogicalRect.Width, one.DeviceRect.Width, 3);

            // 2 倍：面积方向必须是两倍线性尺寸，不是四倍（那才是乘了两次）。
            using UnoHarness atTwo = new UnoHarness(
                new DeviceModel(), UnoHarness.SurfaceWidth * 2, UnoHarness.SurfaceHeight * 2);
            atTwo.Render(2f);
            int enumRowTwo = atTwo.RowIndexOfValueType(typeof(RunMode));
            atTwo.ClickValueCell(enumRowTwo);
            PopupRequest two = Assert.Single(atTwo.PopupRequests);

            Assert.True(two.DeviceRect.Height > 0f);
            Assert.Equal(2f * two.LogicalRect.Height, two.DeviceRect.Height, 2);
        }

        /// <summary>
        /// 重量层能力本身（TFM/运行时的口径翻译成内核看得见的事实）：
        /// A 层声明支持重量层，基座的 PopupHost 因此非空，
        /// 而 TryShowPopup 会把请求真的派发到宿主出口并返回"接下了"。
        /// 反证：一个从不请求弹层的格子（文本格）不会让这条路被走到。
        /// </summary>
        [Fact]
        public void 这一腿对内核宣告支持重量层()
        {
            var model = new DeviceModel();
            using UnoHarness harness = new UnoHarness(model);
            harness.Render();

            Assert.NotNull(harness.Host.PopupHost);
            Assert.True(harness.Host.PopupHost is UnoPropertyGridHost,
                "重量层宿主不是这个 A 层自己——内核会把弹层交给别人");

            var manual = new List<PopupRequest>();
            using UnoHarness probe = new UnoHarness(new DeviceModel());
            probe.Render();
            probe.Host.PopupRequested += request => manual.Add(request);

            int enumRow = probe.RowIndexOfValueType(typeof(RunMode));
            probe.ClickValueCell(enumRow);
            Assert.NotEmpty(manual);

            // 直接走内核那一条公开入口也必须派发（TryShowPopup = SupportsHeavyPopup && OnShowPopup）。
            // manual 订阅的是 probe 的 PopupRequested，所以这里必须调 probe 才能验证"派发到了宿主出口"。
            int before = manual.Count;
            Assert.True(probe.Host.TryShowPopup(manual[0]), "宣告支持重量层却没接下请求");
            Assert.True(manual.Count > before, "TryShowPopup 没有走到宿主出口");
        }
    }
}
