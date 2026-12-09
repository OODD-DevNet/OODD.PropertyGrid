// 拾色器弹层的验收（内核层）。
//
// 调色板数据（_swatches / PickSwatch / Swatches）早就内置，但一直没有弹层 UI 把它送到用户手上——
// 按本仓「只有几何没有消费者的 API 算假功能」的口径，PickSwatch 此前只有测试在调。
// 这组用例钉的是「弹层真的开得起来、点得中、挑得动、收得掉」，每条都配负对照：
//   · 二维命中 → 点中格挑色写回；点缝里不选中（对照竖直列表那套按 y 算行号会整行误选）。
//   · 轻量层网格与重量层 Hex 列表 → 两条路挑同一份色，都落到 PickSwatch。
//   · 脏值闸门 → 挑当前色不发事件，但点中了一格仍要收层（命中与值变是两件事）。
//   · 只读格 → 不开层、挑不动。
//
// 命中几何与绘制共用 GetPaletteCellRect：画出来的格与点得中的格必须同源，
// 否则「看得见点不中」——这条由「点格心挑得动」与「点缝里挑不动」一对判据守住。

using System;
using System.Collections.Generic;
using SkiaSharp;
using Xunit;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Editors;
using OODD.Ui.Input;
using OODD.Ui.Layer;
using OODD.Ui.Tests.Input;

namespace OODD.Ui.Tests.Editors
{
    /// <summary>拾色器弹层的验收用例。</summary>
    public class ColorPickerPopupTests
    {
        private static TestScene NewScene(out ColorEditor editor, string initial)
        {
            TestScene scene = new TestScene(new LegTestHost());
            editor = new ColorEditor("色", initial);
            scene.Stack.AddAt(editor, new SKRect(0f, 0f, 160f, 20f));
            scene.Layout();
            editor.PopupService = scene.Handler.Popups;
            return scene;
        }

        /// <summary>弹层里第 index 号色块的中心（表面坐标；无滚动时与树坐标一致）。</summary>
        private static SKPoint CellCenter(ColorEditor editor, IPopupContent content, int index)
        {
            SKRect cell = editor.GetPaletteCellRect(index, content.SurfaceBounds);
            return new SKPoint(cell.MidX, cell.MidY);
        }

        [Fact]
        public void 点色块打开弹层_内容是二维网格()
        {
            using TestScene scene = NewScene(out ColorEditor editor, "#ff204080");

            SKRect swatch = editor.SwatchBounds;
            Assert.True(swatch.Width > 0f, "取证前提：色块几何可得");

            // 点左侧色块＝开弹层，不是开始打字。
            Assert.True(editor.OnPointerDown(new PointerPoint(swatch.MidX, swatch.MidY, 96d)));
            Assert.True(editor.IsPopupOpen);
            Assert.True(scene.Handler.Popups.IsOpen);

            IPopupContent? content = scene.Handler.Popups.Content;
            Assert.NotNull(content);
            // 负对照：若内容不是网格契约，管理器会退回竖直列表命中，二维挑色就废了。
            Assert.IsAssignableFrom<IPopupGridContent>(content);
            Assert.Equal(24, content!.Items.Count);   // 16 基本色 + 8 灰阶
        }

        [Fact]
        public void 点色块不进文本编辑态_点正文才进()
        {
            using TestScene scene = NewScene(out ColorEditor editor, "#ff204080");

            SKRect swatch = editor.SwatchBounds;
            editor.OnPointerDown(new PointerPoint(swatch.MidX, swatch.MidY, 96d));
            // 开弹层不该顺手把格子推进打字态。
            Assert.False(editor.IsEditing);

            // 正对照：点正文区（色块与 Alpha 条之间）确实进编辑态——上面的沉默不是输入坏了。
            using TestScene scene2 = NewScene(out ColorEditor editor2, "#ff204080");
            editor2.OnPointerDown(new PointerPoint(80f, 10f, 96d));
            Assert.True(editor2.IsEditing);
        }

        [Fact]
        public void 弹层Items是Hex文本_当前色下标对得上()
        {
            using TestScene scene = NewScene(out ColorEditor editor, "#ffff0000");
            Assert.True(editor.OpenPopup());

            IPopupContent content = scene.Handler.Popups.Content!;
            // 重量层宿主按这份 Hex 文本画竖直列表：第 5 号是纯红。
            Assert.Equal("#ffff0000", content.Items[5]);
            Assert.Equal(5, content.SelectedIndex);

            // 不在调色板里的颜色：没有选中格。
            using TestScene scene2 = NewScene(out ColorEditor editor2, "#ff204080");
            Assert.True(editor2.OpenPopup());
            Assert.Equal(-1, scene2.Handler.Popups.Content!.SelectedIndex);
        }

        [Fact]
        public void 二维命中点中色块_挑色写回并收层()
        {
            using TestScene scene = NewScene(out ColorEditor editor, "#ff000000");
            List<object?> events = new List<object?>();
            editor.ValueChanged += v => events.Add(v);

            Assert.True(editor.OpenPopup());
            IPopupContent content = scene.Handler.Popups.Content!;

            // 点第 5 号（纯红）格心：管理器委托网格契约二维命中 → PickSwatch。
            // 负对照：摘掉管理器的网格委托，SelectAt 会按 y 算行号，点不中这一格。
            SKPoint center = CellCenter(editor, content, 5);
            Assert.True(scene.Handler.Popups.SelectAt(center));

            Assert.Equal(0xff, editor.Color.Red);
            Assert.Equal(0x00, editor.Color.Green);
            Assert.Equal(0x00, editor.Color.Blue);
            Assert.Single(events);
            // 挑色是单选语义：选完收层。
            Assert.False(scene.Handler.Popups.IsOpen);
            Assert.False(editor.IsPopupOpen);
        }

        [Fact]
        public void 点格缝里不选中_弹层留着()
        {
            using TestScene scene = NewScene(out ColorEditor editor, "#ff000000");
            Assert.True(editor.OpenPopup());
            IPopupContent content = scene.Handler.Popups.Content!;

            // 第 0 格与第 1 格之间的缝：x 落在两格之间，y 在第 0 行中心。
            SKRect c0 = editor.GetPaletteCellRect(0, content.SurfaceBounds);
            SKRect c1 = editor.GetPaletteCellRect(1, content.SurfaceBounds);
            float gapX = (c0.Right + c1.Left) * 0.5f;
            SKPoint gap = new SKPoint(gapX, c0.MidY);

            // 负对照：竖直列表那套只看 y，会把这一击当成第 0 行选中——二维命中必须拒。
            Assert.False(scene.Handler.Popups.SelectAt(gap));
            Assert.True(scene.Handler.Popups.IsOpen);
            Assert.Equal(0x00, editor.Color.Red);
        }

        [Fact]
        public void 重量层路径SelectItem挑同一份色()
        {
            using TestScene scene = NewScene(out ColorEditor editor, "#ff000000");
            Assert.True(editor.OpenPopup());
            IPopupContent content = scene.Handler.Popups.Content!;

            // 宿主重量层点选回报下标走 SelectItem：与轻量层二维命中挑的是同一格色。
            Assert.True(content.SelectItem(5));
            Assert.Equal(0xff, editor.Color.Red);
            Assert.Equal("#ffff0000", editor.HexText);
        }

        [Fact]
        public void 挑当前色不发事件_但点中一格仍收层()
        {
            using TestScene scene = NewScene(out ColorEditor editor, "#ffff0000");
            List<object?> events = new List<object?>();
            editor.ValueChanged += v => events.Add(v);

            Assert.True(editor.OpenPopup());
            IPopupContent content = scene.Handler.Popups.Content!;

            // 点的就是当前色（第 5 号红）：脏值闸门不发事件……
            SKPoint center = CellCenter(editor, content, 5);
            Assert.True(scene.Handler.Popups.SelectAt(center));
            Assert.Empty(events);
            // ……但点中了一格就该收层（命中与值变是两件事）。
            Assert.False(scene.Handler.Popups.IsOpen);
        }

        [Fact]
        public void 收层复位IsPopupOpen()
        {
            using TestScene scene = NewScene(out ColorEditor editor, "#ff204080");
            Assert.True(editor.OpenPopup());
            Assert.True(editor.IsPopupOpen);

            scene.Handler.Popups.Close();
            Assert.False(editor.IsPopupOpen);
        }

        [Fact]
        public void 只读格不开层也挑不动()
        {
            using TestScene scene = NewScene(out ColorEditor editor, "#ff000000");
            editor.IsReadOnly = true;

            Assert.False(editor.OpenPopup());
            Assert.False(editor.IsPopupOpen);
            Assert.False(scene.Handler.Popups.IsOpen);

            // 点色块也不开层。
            SKRect swatch = editor.SwatchBounds;
            editor.OnPointerDown(new PointerPoint(swatch.MidX, swatch.MidY, 96d));
            Assert.False(scene.Handler.Popups.IsOpen);
        }

        [Fact]
        public void 没有弹层服务时点色块不开层()
        {
            using TestScene scene = NewScene(out ColorEditor editor, "#ff204080");
            editor.PopupService = null;

            // 负对照：服务为空时 OpenPopup 返回 false，不抛异常。
            Assert.False(editor.OpenPopup());
            Assert.False(editor.IsPopupOpen);
        }

        [Fact]
        public void 网格几何_高度与格矩形同源()
        {
            using TestScene scene = NewScene(out ColorEditor editor, "#ff204080");
            Assert.True(editor.OpenPopup());
            IPopupContent content = scene.Handler.Popups.Content!;

            // 24 色 8 列 → 3 行。最后一格（23）的底边不该超出弹层内容底边。
            SKRect box = content.ContentBounds;
            SKRect last = editor.GetPaletteCellRect(23, box);
            Assert.True(last.Bottom <= box.Bottom + 0.5f,
                "最后一格底边 " + last.Bottom.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
                + " 超出弹层底边 " + box.Bottom.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
            Assert.True(last.Right <= box.Right + 0.5f);

            // 格宽为正、行列递增：第 1 格在第 0 格右边，第 8 格在第 0 格下一行。
            SKRect c0 = editor.GetPaletteCellRect(0, box);
            SKRect c1 = editor.GetPaletteCellRect(1, box);
            SKRect c8 = editor.GetPaletteCellRect(8, box);
            Assert.True(c0.Width > 0f);
            Assert.True(c1.Left > c0.Right);
            Assert.True(c8.Top > c0.Bottom);
            Assert.True(Math.Abs(c0.Left - c8.Left) < 0.01f);
        }
    }
}