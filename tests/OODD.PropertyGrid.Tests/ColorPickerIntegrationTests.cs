// 拾色器弹层的端到端验收：网格 → 会话 → 根对象。
//
// 内核腿（ColorPickerPopupTests）已经量过编辑器+管理器自己的机制，
// 那一腿的 PopupService 是手挂上去的。这一腿要量的是**网格自己接线**那条路：
//   · 点色块 → 网格把 PopupService 挂上（PropagateEngine 每帧补发 + 按下时兜底）→ 弹层真的开；
//     接线断了的话 PopupService 恒 null，OpenPopup 直接返回 false，这一条必 FAIL。
//   · 弹层里挑一格 → 写回的是**根对象上的属性值**，不是编辑器的显示。
//     显示对了但没写回，是这一类缺陷最常见的藏身处。
//   · 只读格 → 网格按描述符把 IsReadOnly/IsEnabled 摆上，点色块不开层。
//
// 每条都带负对照或正对照：
//   · 点色块开层 → 对照点正文进编辑态（不是"随便点哪都开层"）；
//   · 挑色写回 → 对照 Alpha 通道原样保留（挑色不该顺手抹掉透明度）；
//   · 点格缝 → 对照点格中（缝里不写回、弹层留着）；
//   · 只读不开层 → 对照可写格开得起来（见第一条）。
//
// 坐标口径：内容坐标 − ScrollOffset ＝ 表面坐标。本腿用 height:900 的高网格，
// SampleModel 那几行全装得下、ScrollOffset 恒 0，于是表面坐标与内容坐标重合，
// 色块中心与格调矩形都直接从编辑器/弹层内容上量，不写死记忆里的数字。

using System.ComponentModel;
using System.Drawing;
using SkiaSharp;
using OODD.PropertyModel;
using OODD.Ui;
using OODD.Ui.Editors;
using OODD.Ui.Layer;
using Xunit;

namespace OODD.PropertyGrid.Tests
{
    /// <summary>拾色器弹层的端到端验收用例。</summary>
    public sealed class ColorPickerIntegrationTests
    {
        // 调色板第 5 号是纯红 (255,0,0)，与内核腿同一口径。
        private const int RedIndex = 5;

        private static PropertyPath PathOf(string name)
        {
            return PropertyPath.Root.AppendName(name);
        }

        private static ColorEditor ColorOf(GridHarness harness)
        {
            var editor = harness.Grid.GetEditor(PathOf("Tint")) as ColorEditor;
            Assert.NotNull(editor);
            return editor!;
        }

        /// <summary>点色块：色块中心换算到表面坐标（高网格 ScrollOffset=0）。</summary>
        private static void ClickSwatch(GridHarness harness, ColorEditor editor)
        {
            SKRect swatch = editor.SwatchBounds;
            Assert.True(swatch.Width > 0f, "取证前提：色块几何可得，Width=" + swatch.Width);
            harness.Click(swatch.MidX, swatch.MidY - harness.Grid.ScrollOffset);
            harness.Render();
        }

        /// <summary>弹层里第 index 格中心的表面坐标（命中与绘制同源 GetPaletteCellRect）。</summary>
        private static SKPoint CellCenter(ColorEditor editor, IPopupContent content, int index)
        {
            SKRect cell = editor.GetPaletteCellRect(index, content.SurfaceBounds);
            return new SKPoint(cell.MidX, cell.MidY);
        }

        [Fact]
        public void 点色块经网格接线打开弹层_点正文才进编辑态()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model, height: 900);
            harness.Render();

            ColorEditor editor = ColorOf(harness);

            // 取证前提：注册表 CreateColor 不挂弹层服务，挂上是网格自己的事
            // （PropagateEngine 每帧补发 + HandleRowPointerDown 按下时兜底）。
            // 渲染一帧之后服务已经在编辑器上了——网格接线断了的话这里恒 null，
            // 下面点色块也开不了层，这一条必 FAIL。
            Assert.NotNull(editor.PopupService);

            ClickSwatch(harness, editor);

            // 正对照：点色块 → 弹层真的开了，内容是二维网格。
            Assert.True(harness.Events.Popups.IsOpen, "点色块该经网格自动接线打开拾色器弹层");
            Assert.True(editor.IsPopupOpen);
            IPopupContent? content = harness.Events.Popups.Content;
            Assert.NotNull(content);
            Assert.IsAssignableFrom<IPopupGridContent>(content);
            Assert.Equal(24, content!.Items.Count);
            // 无头宿主没有重量层能力，走的是降级后的轻量层（非伪造）。
            Assert.Equal(PopupMode.Lightweight, harness.Events.Popups.Mode);

            // 负对照：点正文（色块与 Alpha 条之间的文本区）不该开层，而是进编辑态。
            // "随便点哪都开层"的写法在这里必 FAIL。
            harness.Events.Popups.Close();
            harness.Click(editor.Bounds.Left + editor.Bounds.Width * 0.5f,
                editor.Bounds.MidY - harness.Grid.ScrollOffset);
            harness.Render();
            Assert.False(harness.Events.Popups.IsOpen, "点正文不该开拾色器弹层");
            Assert.True(editor.IsEditing, "点正文该进文本编辑态");
        }

        [Fact]
        public void 弹层里挑一格色写回根对象()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model, height: 900);
            harness.Render();

            ColorEditor editor = ColorOf(harness);
            Assert.Equal(Color.FromArgb(255, 32, 64, 128), model.Tint);

            ClickSwatch(harness, editor);
            IPopupContent? content = harness.Events.Popups.Content;
            Assert.NotNull(content);

            // 点第 5 格（纯红）：二维命中 → 挑色 → 收层。
            Assert.True(harness.Events.Popups.SelectAt(CellCenter(editor, content!, RedIndex)));

            // 断言的是根对象上的属性值，不是编辑器的显示。
            Assert.Equal(Color.FromArgb(255, 255, 0, 0), model.Tint);
            Assert.False(harness.Grid.HasError);
            Assert.False(harness.Events.Popups.IsOpen, "挑完一格该收层（单选语义）");
            Assert.False(editor.IsPopupOpen);
        }

        [Fact]
        public void 挑色保留根对象的Alpha通道()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model, height: 900);
            harness.Render();

            ColorEditor editor = ColorOf(harness);

            // 先把透明度调成半透明并写回。
            Assert.True(editor.SetAlpha(0x80));
            Assert.Equal(0x80, model.Tint.A);

            ClickSwatch(harness, editor);
            IPopupContent? content = harness.Events.Popups.Content;
            Assert.NotNull(content);
            Assert.True(harness.Events.Popups.SelectAt(CellCenter(editor, content!, RedIndex)));

            // 正对照：RGB 换成红。
            Assert.Equal(255, model.Tint.R);
            Assert.Equal(0, model.Tint.G);
            Assert.Equal(0, model.Tint.B);

            // 负对照：Alpha 原样保留。"挑色顺手把 alpha 重置成 255"这一行必 FAIL。
            Assert.Equal(0x80, model.Tint.A);
        }

        [Fact]
        public void 点格缝不写回_弹层留着()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model, height: 900);
            harness.Render();

            ColorEditor editor = ColorOf(harness);
            Color before = model.Tint;

            ClickSwatch(harness, editor);
            IPopupContent? content = harness.Events.Popups.Content;
            Assert.NotNull(content);

            // 第 0 格右边缘再往右 1px：落在两列之间的 2px 缝里，不属于任何一格。
            SKRect cell0 = editor.GetPaletteCellRect(0, content!.SurfaceBounds);
            var gap = new SKPoint(cell0.Right + 1f, cell0.MidY);
            Assert.True(content.SurfaceBounds.Contains(gap), "取证前提：缝点在弹层矩形内");

            Assert.False(harness.Events.Popups.SelectAt(gap), "点格缝不该选中任何一格");

            // 负对照：值没动、弹层还开着（点缝不是"放弃弹层"）。
            Assert.Equal(before, model.Tint);
            Assert.True(harness.Events.Popups.IsOpen);
        }

        [Fact]
        public void 重量层降级Items路径挑同一份色()
        {
            var model = new SampleModel();
            using var harness = new GridHarness(model, height: 900);
            harness.Render();

            ColorEditor editor = ColorOf(harness);
            ClickSwatch(harness, editor);
            IPopupContent? content = harness.Events.Popups.Content;
            Assert.NotNull(content);

            // 重量层宿主按 Items（Hex 文本）画竖直列表，点选回报下标走 SelectItem。
            // 这条路必须与轻量层二维命中挑到同一份色——否则七腿降级后挑出来的颜色对不上。
            Assert.Equal("#ffff0000", content!.Items[RedIndex]);
            Assert.True(content.SelectItem(RedIndex));

            Assert.Equal(Color.FromArgb(255, 255, 0, 0), model.Tint);
        }

        [Fact]
        public void 只读颜色格点色块不开层()
        {
            var model = new ReadOnlyColorModel();
            using var harness = new GridHarness(model, height: 900);
            harness.Render();

            var editor = harness.Grid.GetEditor(PathOf("Fixed")) as ColorEditor;
            Assert.NotNull(editor);
            Assert.True(editor!.IsReadOnly, "取证前提：只读描述符把编辑器摆成只读");

            ClickSwatch(harness, editor);

            // 只读格：色块点下去不开层（OpenPopup 自己守 IsReadOnly/IsEnabled）。
            // 正对照见第一条：可写格点色块开得起来——这里的沉默不是弹层机制坏了。
            Assert.False(harness.Events.Popups.IsOpen, "只读颜色格不该开拾色器弹层");
            Assert.False(editor.IsPopupOpen);
        }

        /// <summary>只读颜色模型：get-only 属性，描述符 IsReadOnly=true。</summary>
        public sealed class ReadOnlyColorModel
        {
            /// <summary>不可写的颜色属性。</summary>
            [DisplayName("固定色")]
            [Description("只读的颜色。")]
            public Color Fixed { get; } = Color.FromArgb(255, 10, 20, 30);
        }
    }
}