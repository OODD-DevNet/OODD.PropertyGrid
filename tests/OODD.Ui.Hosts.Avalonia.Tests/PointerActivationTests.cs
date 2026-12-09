// (b) 点击 → 活动行变化。
//
// 这一条守的是"指针坐标真的走进了内核"，也是这条腿最容易错的地方：
// 宿主给的必须是**逻辑坐标（DIP）**，一旦多除一次 scale，
// 200% 下点 A 行会选中 B 行——而且在 100% 下完全看不出来。
//
// 坐标全部取自行控件自己的 Bounds，不写死像素值。

using System;
using SkiaSharp;
using OODD.PropertyGrid.Samples;
using OODD.Ui;
using Xunit;

namespace OODD.Ui.Hosts.Avalonia.Tests
{
    public sealed class PointerActivationTests
    {
        /// <summary>正对照：点标签列 → 那一行成为活动行。</summary>
        [Fact]
        public void 点标签列会把那一行选成活动行()
        {
            using AvaloniaHarness harness = new AvaloniaHarness(new DeviceModel());
            harness.Render();

            Assert.Equal(-1, harness.Grid.ActiveRowIndex);

            int rowIndex = harness.FirstPlainRow();
            SKRectI label = harness.LabelRect(rowIndex);
            float x = label.Left + 4f;
            float y = label.Top + label.Height * 0.5f;

            harness.Host.PointerDown(x, y, PointerButton.Primary);

            Assert.Equal(rowIndex, harness.Grid.ActiveRowIndex);
        }

        /// <summary>
        /// 反证：点在空白处（不在任何一行 Bounds 里）→ 活动行不变（仍然是 -1）。
        /// </summary>
        [Fact]
        public void 点空白处不会选中任何行()
        {
            using AvaloniaHarness harness = new AvaloniaHarness(new DeviceModel());
            harness.Render();

            Assert.Equal(-1, harness.Grid.ActiveRowIndex);

            SKPoint blank = harness.BlankPoint();
            harness.Host.PointerDown(blank.X, blank.Y, PointerButton.Primary);

            Assert.Equal(-1, harness.Grid.ActiveRowIndex);
        }

        /// <summary>
        /// 正反对照：同一条空白带上，先点空白（不选中），再点某一行标签（选中）。
        /// 两条必须在同一个测试台上连着做，否则"空白那条"可能只是因为行没物化。
        /// </summary>
        [Fact]
        public void 同一片区域上_空白不选中_行标签选中()
        {
            using AvaloniaHarness harness = new AvaloniaHarness(new DeviceModel());
            harness.Render();

            SKPoint blank = harness.BlankPoint();
            harness.Host.PointerDown(blank.X, blank.Y, PointerButton.Primary);
            Assert.Equal(-1, harness.Grid.ActiveRowIndex);

            int rowIndex = harness.FirstPlainRow();
            SKRectI label = harness.LabelRect(rowIndex);
            harness.Host.PointerDown(label.Left + 4f, label.Top + label.Height * 0.5f, PointerButton.Primary);
            Assert.Equal(rowIndex, harness.Grid.ActiveRowIndex);
        }
    }
}
