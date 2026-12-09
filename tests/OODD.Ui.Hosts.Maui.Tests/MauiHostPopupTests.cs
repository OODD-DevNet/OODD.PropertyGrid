// (d) 重量层弹层的宿主行为（带负对照）。
//
// 触发路径必须是**点击**：直接调 DropdownEditor.OpenPopup() 走不到弹层服务注入那条路
// （PopupService 为空时 OpenPopup 直接返回 false），那样测的就不是宿主行为，是幻觉。
// 所以这里从"点枚举属性（DeviceModel.Mode，RunMode）的值格"进去，
// 让内核自己走：命中 → 行 → 编辑器 → 弹层服务 → 宿主出口。
//
// 负对照：点**文本**属性（DeviceModel.Name）的值格 → 宿主**不**该收到弹层请求。

using OODD.PropertyGrid.Samples;
using OODD.Ui;
using OODD.Ui.Core;
using SkiaSharp;
using Xunit;

namespace OODD.Ui.Hosts.Maui.Tests
{
    public sealed class MauiHostPopupTests
    {
        [Fact]
        public void 点枚举值格_宿主收到弹层请求_请求内容完整()
        {
            using var fixture = new MauiHostFixture(new DeviceModel());
            fixture.Render();

            PopupRequest? captured = null;
            fixture.Host.PopupRequested += request => captured = request;

            SKRect value = MauiGridLocator.ValueCell(fixture.Grid, nameof(DeviceModel.Mode));
            fixture.Host.PointerDown(
                value.Left + value.Width * 0.5f,
                value.Top + value.Height * 0.5f,
                PointerButton.Primary);

            Assert.True(captured.HasValue, "点枚举值格，宿主必须收到弹层请求。");
            Assert.True(captured.Value.OwnerCellIndex >= 0, "弹层请求必须指明写回哪一格（OwnerCellIndex）。");
            Assert.NotEmpty(captured.Value.Items);
            Assert.True(UiRects.HasArea(captured.Value.DeviceRect), "弹层请求必须带一个有面积的设备矩形。");
            Assert.True(UiRects.HasArea(captured.Value.LogicalRect), "弹层请求必须带一个有面积的逻辑矩形。");
        }

        [Fact]
        public void 负对照_点文本值格_宿主收不到弹层请求()
        {
            using var fixture = new MauiHostFixture(new DeviceModel());
            fixture.Render();

            PopupRequest? captured = null;
            fixture.Host.PopupRequested += request => captured = request;

            SKRect value = MauiGridLocator.ValueCell(fixture.Grid, nameof(DeviceModel.Name));
            fixture.Host.PointerDown(
                value.Left + value.Width * 0.5f,
                value.Top + value.Height * 0.5f,
                PointerButton.Primary);

            Assert.False(captured.HasValue, "点文本值格不该弹出下拉。");
            Assert.False(fixture.Host.Events.Popups.IsOpen, "点文本值格不该打开弹层。");
        }
    }
}
