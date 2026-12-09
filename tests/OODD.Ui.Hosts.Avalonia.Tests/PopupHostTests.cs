// (d) 弹层：宿主行为（重量层）。
//
// 这一条守的是"点击下拉 → 宿主拿到一份能直接画出来的弹层请求"。
//
// 触发方式刻意是**点击**而不是直接调 DropdownEditor.OpenPopup()：
// 直接调那条路走不到"给下拉接上弹层服务"那一步，
// 那样测出来的"能弹"其实绕过了内核的接线，测不到真东西。
//
// 反证：点文本属性的值格 → 不该有弹层请求。
// 这一条挡住的是"任何点击都弹一个东西出来"的实现。

using System;
using System.Collections.Generic;
using SkiaSharp;
using OODD.PropertyGrid.Samples;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Layer;
using Xunit;

namespace OODD.Ui.Hosts.Avalonia.Tests
{
    public sealed class PopupHostTests
    {
        /// <summary>正对照：点枚举的值格 → 宿主收到弹层请求。</summary>
        [Fact]
        public void 点枚举的值格会向宿主要弹层()
        {
            using AvaloniaHarness harness = new AvaloniaHarness(new DeviceModel());
            harness.Render();

            var requests = new List<PopupRequest>();
            harness.Host.PopupRequested = request => requests.Add(request);

            int rowIndex = harness.RowIndexOfValueType(typeof(RunMode));
            Assert.True(rowIndex >= 0, "样例模型里没有 RunMode 类型的属性");

            SKRectI value = harness.ValueRect(rowIndex);
            harness.Host.PointerDown(value.Left + 6f, value.Top + value.Height * 0.5f, PointerButton.Primary);

            Assert.True(requests.Count >= 1, "点了枚举的值格，宿主一次弹层请求都没收到");

            PopupRequest request = requests[requests.Count - 1];
            Assert.True(request.OwnerCellIndex >= 0,
                "弹层请求的 OwnerCellIndex 是 " + request.OwnerCellIndex + "，宿主不知道该把选择写回哪一格");
            Assert.NotNull(request.Items);
            Assert.True(request.Items.Count > 0, "弹层请求没有候选项");
            Assert.True(UiRects.HasArea(request.DeviceRect), "弹层的设备矩形没有面积");
            Assert.True(UiRects.HasArea(request.LogicalRect), "弹层的逻辑矩形没有面积");
        }

        /// <summary>反证：点文本属性的值格 → 不该有弹层请求。</summary>
        [Fact]
        public void 点文本的值格不会向宿主要弹层()
        {
            using AvaloniaHarness harness = new AvaloniaHarness(new DeviceModel());
            harness.Render();

            var requests = new List<PopupRequest>();
            harness.Host.PopupRequested = request => requests.Add(request);

            int rowIndex = harness.RowIndexOfValueType(typeof(string));
            Assert.True(rowIndex >= 0, "样例模型里没有字符串类型的属性");

            SKRectI value = harness.ValueRect(rowIndex);
            harness.Host.PointerDown(value.Left + 6f, value.Top + value.Height * 0.5f, PointerButton.Primary);

            Assert.Empty(requests);
        }

        /// <summary>
        /// 正反对照：同一个测试台上，先点文本（不弹），再点枚举（弹）。
        /// 两次点击的行是现场从网格自己的行投影里找出来的，不写死行号。
        /// </summary>
        [Fact]
        public void 同一个网格上_文本不弹_枚举弹()
        {
            using AvaloniaHarness harness = new AvaloniaHarness(new DeviceModel());
            harness.Render();

            var requests = new List<PopupRequest>();
            harness.Host.PopupRequested = request => requests.Add(request);

            int textRow = harness.RowIndexOfValueType(typeof(string));
            SKRectI textValue = harness.ValueRect(textRow);
            harness.Host.PointerDown(textValue.Left + 6f, textValue.Top + textValue.Height * 0.5f, PointerButton.Primary);
            Assert.Empty(requests);

            // 点外面把上一次的状态清掉，再点枚举那一格。
            harness.Host.ClosePopup();

            int enumRow = harness.RowIndexOfValueType(typeof(RunMode));
            SKRectI enumValue = harness.ValueRect(enumRow);
            harness.Host.PointerDown(enumValue.Left + 6f, enumValue.Top + enumValue.Height * 0.5f, PointerButton.Primary);

            Assert.Single(requests);
        }

        /// <summary>
        /// 弹层请求的设备矩形是内核按缩放系数算出来的，宿主**只在这一处**用它，
        /// 别的路径不许再乘一次。100% 下设备矩形必须与逻辑矩形一致。
        /// </summary>
        [Fact]
        public void 设备矩形是逻辑矩形乘一次缩放()
        {
            using AvaloniaHarness harness = new AvaloniaHarness(new DeviceModel());
            harness.Render();

            var requests = new List<PopupRequest>();
            harness.Host.PopupRequested = request => requests.Add(request);

            int rowIndex = harness.RowIndexOfValueType(typeof(RunMode));
            SKRectI value = harness.ValueRect(rowIndex);
            harness.Host.PointerDown(value.Left + 6f, value.Top + value.Height * 0.5f, PointerButton.Primary);

            Assert.True(requests.Count >= 1);
            PopupRequest request = requests[requests.Count - 1];

            // scale = 1：设备矩形必须与逻辑矩形逐点相等（多乘一次就会不等）。
            Assert.Equal(request.LogicalRect.Left, request.DeviceRect.Left, 3);
            Assert.Equal(request.LogicalRect.Top, request.DeviceRect.Top, 3);
            Assert.Equal(request.LogicalRect.Right, request.DeviceRect.Right, 3);
            Assert.Equal(request.LogicalRect.Bottom, request.DeviceRect.Bottom, 3);
        }

        /// <summary>
        /// 真机缺陷「Avalonia 一点下拉就崩 / 弹层一闪就没」的 A 层红相判据。
        ///
        /// 壳层 OnLostFocus 会把 BlurGrid + CaptureLost 打到内核；而开重量层 Popup
        /// 时焦点本来就进弹层窗口，这次失焦是打开动作的副作用，不是用户离开。
        /// 旧内核在 OnCaptureLost 末尾无条件 Popups.Close()：层刚开就被自己收掉，
        /// 收层还会回灌 Popup.IsOpen=false，正好重入进 IsOpen=true 的 setter。
        ///
        /// 这里用 A 层（无窗口、无 Avalonia 运行时）复刻那条链路，headless 也能钉住。
        /// </summary>
        [Fact]
        public void 开重量层后主控件失焦_弹层不被自己关掉()
        {
            using AvaloniaHarness harness = new AvaloniaHarness(new DeviceModel());
            harness.Render();

            int rowIndex = harness.RowIndexOfValueType(typeof(RunMode));
            Assert.True(rowIndex >= 0, "样例模型里没有 RunMode 类型的属性");

            SKRectI value = harness.ValueRect(rowIndex);
            harness.Host.PointerDown(value.Left + 6f, value.Top + value.Height * 0.5f, PointerButton.Primary);

            Assert.Equal(PopupMode.Heavy, harness.Host.Events.Popups.Mode);
            Assert.True(harness.Host.Events.Popups.IsOpen, "取证前提：下拉确实开了重量层");

            // 复刻 AvaloniaPropertyGridControl.OnLostFocus 的两步。
            harness.Host.BlurGrid();
            harness.Host.CaptureLost();

            Assert.True(harness.Host.Events.Popups.IsOpen,
                "开 Popup 引发的失焦不该把刚打开的重量层收掉（旧实现在这里无条件 Popups.Close()）");
            Assert.Equal(PopupMode.Heavy, harness.Host.Events.Popups.Mode);
        }
    }
}
