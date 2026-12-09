// L6 弹层的验收：双路径择路、设备矩形只乘一次、三条关闭路径、裁切行为。
//
// 每条断言都配反证：
//   · 重量层与轻量层各画一次同一块弹层，同一位置取墨——
//     重量层有墨、轻量层无墨，这条差别就是"裁切"本身；
//   · 设备矩形与"再乘一次"的矩形必然不等，否则"换算两次打不中位置"没人守；
//   · 三条关闭路径各配一条"不该关"的动作：点在里面是选中，不是关闭。

using System;
using System.Collections.Generic;
using SkiaSharp;
using Xunit;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Input;
using OODD.Ui.Layer;
using OODD.Ui.Editors;
using OODD.Ui.Controls;
using OODD.Ui.Tests.Input;

namespace OODD.Ui.Tests.Layer
{
    /// <summary>弹层腿的验收用例。</summary>
    public class PopupLayerTests
    {
        /// <summary>弹层矩形（树坐标）：挂在格子下方，三项共 60 高。</summary>
        private static readonly SKRect PopupRect = new SKRect(10f, 30f, 70f, 90f);

        /// <summary>视口下沿之外的取样区：弹层越过了裁切边。</summary>
        private static readonly SKRect BelowClip = new SKRect(10f, 61f, 70f, 89f);

        /// <summary>视口之内的取样区：弹层画到了这里。</summary>
        private static readonly SKRect InsideClip = new SKRect(10f, 31f, 70f, 59f);

        private static TestScene NewScene(float scale, bool acceptHeavy, out DropdownEditor dropdown, out UiViewport viewport)
        {
            TestScene scene = new TestScene(new LegTestHost(200, 200, scale));
            scene.Host.Popups.AcceptHeavy = acceptHeavy;

            viewport = new UiViewport { ContentHeight = 400f };
            TestStack content = new TestStack();
            dropdown = new DropdownEditor(new[] { "Alpha", "Beta", "Gamma" })
            {
                ItemHeight = 20f,
                OwnerCellIndex = 3,
            };
            content.AddAt(dropdown, new SKRect(10f, 10f, 70f, 30f));

            UiLayerHost layer = new UiLayerHost(scene.Handler.Popups);
            scene.Track(layer);
            viewport.Add(content);
            viewport.Add(layer);
            scene.Stack.AddAt(viewport, new SKRect(0f, 0f, 100f, 60f));
            scene.Layout();
            dropdown.PopupService = scene.Handler.Popups;
            return scene;
        }

        [Fact]
        public void HostRefusal_DowngradesToLightweight_ButTheRequestWasStillOffered()
        {
            using TestScene heavy = NewScene(1f, true, out DropdownEditor heavyDrop, out UiViewport _);
            Assert.True(heavyDrop.OpenPopup());
            Assert.Equal(PopupMode.Heavy, heavy.Handler.Popups.Mode);
            Assert.Equal(1, heavy.Host.Popups.ShowCount);

            using TestScene light = NewScene(1f, false, out DropdownEditor lightDrop, out UiViewport _);
            Assert.True(lightDrop.OpenPopup());

            // 宿主拒绝 → 必须降级
            Assert.Equal(PopupMode.Lightweight, light.Handler.Popups.Mode);

            // 但请求确实发出去了：降级的原因是宿主拒绝，不是内核压根没问
            Assert.Equal(1, light.Host.Popups.ShowCount);
            Assert.NotNull(light.Host.Popups.LastRequest);
        }

        [Fact]
        public void DeviceRect_IsLogicalTimesScale_AndConvertingTwiceMisses()
        {
            using TestScene scene = NewScene(2f, true, out DropdownEditor dropdown, out UiViewport _);
            Assert.True(dropdown.OpenPopup());

            Assert.NotNull(scene.Host.Popups.LastRequest);
            PopupRequest request = scene.Host.Popups.LastRequest.Value;
            float scale = scene.Host.ScaleFactor;

            // 期望值现场量取：逻辑矩形是内核报上来的，×缩放系数是定义
            Assert.Equal(request.LogicalRect.Left * scale, request.DeviceRect.Left);
            Assert.Equal(request.LogicalRect.Top * scale, request.DeviceRect.Top);
            Assert.Equal(request.LogicalRect.Right * scale, request.DeviceRect.Right);
            Assert.Equal(request.LogicalRect.Bottom * scale, request.DeviceRect.Bottom);

            // 与内核唯一的换算函数逐分量相等
            SKRect single = PopupLayerManager.ScaleToDevice(request.LogicalRect, scale);
            Assert.Equal(single.Left, request.DeviceRect.Left);
            Assert.Equal(single.Top, request.DeviceRect.Top);
            Assert.Equal(single.Right, request.DeviceRect.Right);
            Assert.Equal(single.Bottom, request.DeviceRect.Bottom);

            // 反证：已经是设备矩形了还再乘一次，必然对不上——"换算两次打不中位置"就是这么来的
            SKRect twice = PopupLayerManager.ScaleToDevice(request.DeviceRect, scale);
            Assert.NotEqual(request.DeviceRect.Left, twice.Left);
            Assert.NotEqual(request.DeviceRect.Top, twice.Top);
            Assert.NotEqual(request.DeviceRect.Right, twice.Right);
            Assert.NotEqual(request.DeviceRect.Bottom, twice.Bottom);
        }

        [Fact]
        public void OwnerCellIndex_ReachesTheHost_AndIsMinusOneWithoutAnchor()
        {
            using TestScene scene = NewScene(1f, true, out DropdownEditor dropdown, out UiViewport _);

            dropdown.OwnerCellIndex = 3;
            Assert.True(dropdown.OpenPopup());
            Assert.NotNull(scene.Host.Popups.LastRequest);
            Assert.Equal(3, scene.Host.Popups.LastRequest.Value.OwnerCellIndex);

            // 反证：锚点撤掉后字段必须跟着回到 -1，不能留着上一次的值
            scene.Handler.Popups.Close();
            dropdown.OwnerCellIndex = -1;
            Assert.True(dropdown.OpenPopup());
            Assert.NotNull(scene.Host.Popups.LastRequest);
            Assert.Equal(-1, scene.Host.Popups.LastRequest.Value.OwnerCellIndex);
        }

        [Fact]
        public void Lightweight_IsClippedByViewport_HeavyweightIsNot()
        {
            // 甲：重量层——宿主在自己的表面上画，越过视口下沿的部分照样有墨
            using TestScene heavy = NewScene(1f, true, out DropdownEditor heavyDrop, out UiViewport _);
            Assert.True(heavyDrop.OpenPopup());
            Assert.Equal(PopupMode.Heavy, heavy.Handler.Popups.Mode);
            heavy.Layout();                       // 重画一帧：弹层状态得进到像素里
            heavy.Host.Popups.PaintOverlay(heavy.Host.Canvas);
            heavy.Host.Flush();

            int heavyBelow = InkProbe.Count(heavy.Host, BelowClip);
            int heavyArea = (int)((BelowClip.Right - BelowClip.Left) * (BelowClip.Bottom - BelowClip.Top));
            Assert.True(heavyBelow > 0, "重量层画在裁切之外，取样区应当整块有墨，实际 " + heavyBelow);
            Assert.Equal(heavyArea, heavyBelow);

            // 乙：轻量层——宿主拒绝，内核降级自己画，于是被视口裁掉
            using TestScene light = NewScene(1f, false, out DropdownEditor lightDrop, out UiViewport _);
            Assert.True(lightDrop.OpenPopup());
            Assert.Equal(PopupMode.Lightweight, light.Handler.Popups.Mode);
            light.Layout();

            int lightBelow = InkProbe.Count(light.Host, BelowClip);
            int lightInside = InkProbe.Count(light.Host, InsideClip);

            Assert.Equal(0, lightBelow);
            // 正对照：同一个弹层在裁切之内确实画出来了，
            // 所以上面那条"零墨"说的是被裁，不是压根没画。
            Assert.True(lightInside > 0, "轻量层在裁切之内应当有墨，实际 " + lightInside);
        }

        [Fact]
        public void Popup_ClosesOnEscape_OnOutsideClick_OnScroll()
        {
            using TestScene scene = NewScene(1f, true, out DropdownEditor dropdown, out UiViewport viewport);
            dropdown.Value = "Alpha";
            List<string> events = new List<string>();
            dropdown.ValueChanged += v => events.Add(v);
            int hides = scene.Host.Popups.HideCount;

            // 甲：ESC
            Assert.True(dropdown.OpenPopup());
            Assert.True(scene.Handler.Popups.IsOpen);
            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Escape));
            Assert.False(scene.Handler.Popups.IsOpen);
            Assert.Equal(hides + 1, scene.Host.Popups.HideCount);

            // 乙：点外面
            Assert.True(dropdown.OpenPopup());
            Assert.True(scene.Handler.Popups.IsOpen);
            scene.Handler.OnPointerDown(new PointerPoint(180f, 180f, 96f));
            Assert.False(scene.Handler.Popups.IsOpen);
            Assert.Equal(hides + 2, scene.Host.Popups.HideCount);
            Assert.Equal("Alpha", dropdown.Value);
            Assert.Empty(events);

            // 丙：滚动
            Assert.True(dropdown.OpenPopup());
            Assert.True(scene.Handler.Popups.IsOpen);
            scene.Handler.OnPointerWheel(new PointerPoint(20f, 20f, 96f), -120f);
            Assert.False(scene.Handler.Popups.IsOpen);
            Assert.Equal(hides + 3, scene.Host.Popups.HideCount);
            Assert.Equal(0f, viewport.ScrollOffset);   // 滚动被弹层吃掉，视图没滚
            Assert.Empty(events);
        }

        [Fact]
        public void ClickInsidePopup_SelectsItem_InsteadOfJustClosing()
        {
            using TestScene scene = NewScene(1f, true, out DropdownEditor dropdown, out UiViewport _);
            dropdown.Value = "Alpha";
            List<string> events = new List<string>();
            dropdown.ValueChanged += v => events.Add(v);

            Assert.True(dropdown.OpenPopup());
            Assert.True(scene.Handler.Popups.IsOpen);

            // 弹层矩形 (10,30,70,90)，项高 20：y=50 落在第 1 项
            scene.Handler.OnPointerDown(new PointerPoint(20f, 50f, 96f));

            Assert.Equal("Beta", dropdown.Value);
            Assert.Equal(1, dropdown.SelectedIndex);
            Assert.Single(events);
            Assert.Equal("Beta", events[0]);
            Assert.False(scene.Handler.Popups.IsOpen);
        }

        [Fact]
        public void PopupRect_FollowsTheAnchorCell_AndTheScrollOffset()
        {
            using TestScene scene = NewScene(1f, true, out DropdownEditor dropdown, out UiViewport viewport);

            Assert.True(dropdown.OpenPopup());
            Assert.NotNull(scene.Host.Popups.LastRequest);
            PopupRequest request = scene.Host.Popups.LastRequest.Value;

            // 期望值现场量取：弹层挂在格子下沿，宽度与格子一致
            Assert.Equal(dropdown.Bounds.Bottom, request.LogicalRect.Top);
            Assert.Equal(dropdown.Bounds.Left, request.LogicalRect.Left);
            Assert.Equal(dropdown.Bounds.Right, request.LogicalRect.Right);
            Assert.Equal(dropdown.Items.Count * dropdown.ItemHeight,
                request.LogicalRect.Bottom - request.LogicalRect.Top);

            // 滚下去之后，弹层必须跟着内容一起挪：表面坐标 = 内容坐标 − 滚动偏移
            scene.Handler.Popups.Close();
            viewport.ScrollOffset = 12f;
            Assert.True(dropdown.OpenPopup());
            Assert.NotNull(scene.Host.Popups.LastRequest);
            PopupRequest scrolled = scene.Host.Popups.LastRequest.Value;
            Assert.Equal(request.LogicalRect.Top - viewport.ScrollOffset, scrolled.LogicalRect.Top);
        }
    }
}
