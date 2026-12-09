// (b) 点击 → 当前行变化（带负对照）。
//
// 判据的形状：
//   · 初始没有任何选中行（ActiveRowIndex == -1）；
//   · 点某一行的**标签列**（坐标取自那一行自己的 Bounds），那一行成为当前行；
//   · 负对照：点在空白处（视口里、但不在任何一行的 Bounds 里），当前行**不变**。
//
// 坐标口径：行的 Bounds 是内容坐标，表面坐标 = 内容坐标 − 滚动偏移。
// 本用例不滚动（ScrollOffset == 0），但换算照样走同一条路，不写死。

using System;
using System.Collections.Generic;
using OODD.PropertyGrid;
using OODD.PropertyGrid.Samples;
using OODD.PropertyModel;
using OODD.Ui;
using SkiaSharp;
using Xunit;

namespace OODD.Ui.Hosts.Maui.Tests
{
    public sealed class MauiHostPointerTests
    {
        [Fact]
        public void 点标签列_那一行成为当前行()
        {
            using var fixture = new MauiHostFixture(new DeviceModel());
            fixture.Render();

            Assert.Equal(-1, fixture.Grid.ActiveRowIndex);

            int index = MauiGridLocator.RowIndexOf(fixture.Grid, nameof(DeviceModel.Name));
            Assert.True(index >= 0, "投影里找不到 Name 行。");

            SKRect label = MauiGridLocator.LabelColumn(fixture.Grid, nameof(DeviceModel.Name));
            float x = label.Left + label.Width * 0.5f;
            float y = label.Top + label.Height * 0.5f;

            fixture.Host.PointerDown(x, y, PointerButton.Primary);
            fixture.Host.PointerUp(x, y);

            Assert.Equal(index, fixture.Grid.ActiveRowIndex);
        }

        [Fact]
        public void 负对照_点空白处_当前行不变()
        {
            // 视口高度给到 1000：样例模型加了「路径与字体」分类后行数变多，
            // 默认 640 会被行铺满，末行之下不再有空白带，这条负对照就没有落点。
            // 与 Avalonia 的 SurfaceHeight 同理，是**测试侧的几何假设**，
            // 不是产品回归。以后再加样例属性要回来复核这条。
            using var fixture = new MauiHostFixture(new DeviceModel(), 480, 1000, 1f);
            fixture.Render();

            Assert.Equal(-1, fixture.Grid.ActiveRowIndex);

            SKPoint empty = EmptyPoint(fixture);
            fixture.Host.PointerDown(empty.X, empty.Y, PointerButton.Primary);
            fixture.Host.PointerUp(empty.X, empty.Y);

            Assert.Equal(-1, fixture.Grid.ActiveRowIndex);
        }

        /// <summary>
        /// 找一个"在视口里、但不在任何一行 Bounds 里"的点。
        /// 位置是从布局算出来的：最后一行下沿与视口下沿之间的空带，取其中点。
        /// </summary>
        private static SKPoint EmptyPoint(MauiHostFixture fixture)
        {
            PropertyGridWidget grid = fixture.Grid;
            float scroll = grid.ScrollOffset;

            float lastRowBottom = float.MinValue;
            IReadOnlyList<PropertyRow> rows = grid.Rows;
            for (int i = 0; i < rows.Count; i++)
            {
                PropertyGridRowWidget? row = grid.RowWidgetAt(i);
                if (row == null) continue;
                if (row.Bounds.Bottom > lastRowBottom) lastRowBottom = row.Bounds.Bottom;
            }

            Assert.True(lastRowBottom > float.MinValue, "一行都没物化出来，空白处无从谈起。");

            float viewportBottom = grid.Viewport.Bounds.Bottom;
            float emptyTop = lastRowBottom - scroll;
            float emptyBottom = viewportBottom - scroll;
            Assert.True(emptyBottom > emptyTop + 1f, "行铺满了视口，找不到空白处。");

            float y = (emptyTop + emptyBottom) * 0.5f;

            // 这一点必须真的不在任何一行的 Bounds 里（否则这条负对照就是假的）。
            for (int i = 0; i < rows.Count; i++)
            {
                PropertyGridRowWidget? row = grid.RowWidgetAt(i);
                if (row == null) continue;
                Assert.False(row.Bounds.Contains(new SKPoint(4f, y)), "空白点落在了行 " + i + " 里。");
            }

            return new SKPoint(4f, y);
        }
    }
}
