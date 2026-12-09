// 字体族下拉的端到端验收：网格 → 会话 → 根对象。
//
// 内核腿（FontFamilyPopupTests）量过编辑器+管理器自己的机制，那一腿的 PopupService 是手挂的。
// 这一腿量的是**网格自己接线**那条路：
//   · 点族名下拉按钮 → 网格把 PopupService 挂上（每帧透传）→ 弹层真的开；
//   · 弹层里挑一个族 → 写回的是根对象上的 FontSpec，字号与样式两段原样保留；
//   · 滚轮经网格输入路径滚窗口 → 弹层不收层；
//   · 只读格 → 点按钮不开层。
//
// 坐标口径与日历腿同一套：本腿模型只有一行，ScrollOffset 恒 0，
// 按钮中心与窗口行矩形都从编辑器/弹层内容上现场量。

using System;
using System.ComponentModel;
using SkiaSharp;
using OODD.PropertyModel;
using OODD.Ui;
using OODD.Ui.Editors;
using OODD.Ui.Layer;
using Xunit;

namespace OODD.PropertyGrid.Tests
{
    /// <summary>字体族下拉的端到端验收用例。</summary>
    public sealed class FontFamilyPopupIntegrationTests
    {
        private static PropertyPath PathOf(string name)
        {
            return PropertyPath.Root.AppendName(name);
        }

        private static FontEditor EditorOf(GridHarness harness, string name)
        {
            var editor = harness.Grid.GetEditor(PathOf(name)) as FontEditor;
            Assert.NotNull(editor);
            return editor!;
        }

        private static void ClickButton(GridHarness harness, FontEditor editor)
        {
            SKRect button = editor.FamilyButtonBounds;
            Assert.True(button.Width > 0f, "取证前提：下拉按钮几何可得，Width=" + button.Width);
            harness.Click(button.MidX, button.MidY - harness.Grid.ScrollOffset);
            harness.Render();
        }

        private static SKPoint RowCenter(IPopupWindowedListContent content, int rowIndex)
        {
            SKRect sb = content.SurfaceBounds;
            return new SKPoint(sb.Left + 60f, sb.Top + (rowIndex + 0.5f) * content.ItemHeight);
        }

        [Fact]
        public void 点族名按钮经网格接线打开弹层()
        {
            var model = new FontModel();
            using var harness = new GridHarness(model, height: 900);
            harness.Render();

            FontEditor editor = EditorOf(harness, "Caption");

            // 取证前提：注册表建 FontEditor 不挂弹层服务，挂上是网格自己的事。
            Assert.NotNull(editor.PopupService);

            ClickButton(harness, editor);

            Assert.True(harness.Events.Popups.IsOpen, "点族名按钮该经网格自动接线打开下拉");
            Assert.True(editor.IsPopupOpen);
            IPopupContent? content = harness.Events.Popups.Content;
            Assert.NotNull(content);
            Assert.IsAssignableFrom<IPopupWindowedListContent>(content);
            Assert.True(content!.Items.Count > 0, "取证前提：本机枚举到了字体族");

            var windowed = (IPopupWindowedListContent)content;
            Assert.Equal(FontEditor.VisibleItemCount * editor.ItemHeight, content.ContentBounds.Height, 3f);
            Assert.Equal(PopupMode.Lightweight, harness.Events.Popups.Mode);
        }

        [Fact]
        public void 弹层里挑族名写回根对象_字号样式保留()
        {
            var model = new FontModel();
            using var harness = new GridHarness(model, height: 900);
            harness.Render();

            FontEditor editor = EditorOf(harness, "Caption");
            Assert.Equal("Arial", model.Caption.Family);

            ClickButton(harness, editor);
            var windowed = (IPopupWindowedListContent)harness.Events.Popups.Content!;

            // 现场挑一个窗口内可见、又不等于当前族的目标：选中行的下一行。
            int rowIndex = windowed.SelectedIndex - windowed.FirstVisibleIndex;
            Assert.True(rowIndex >= 0, "取证前提：当前族名在清单里（Arial 是 Windows 常驻族）");
            int targetIndex = windowed.FirstVisibleIndex + rowIndex + 1;
            Assert.True(rowIndex + 1 < windowed.VisibleItemCount, "取证前提：选中行的下一行也在窗口内");
            string expected = windowed.Items[targetIndex];
            Assert.NotEqual("Arial", expected);

            Assert.True(harness.Events.Popups.SelectAt(RowCenter(windowed, rowIndex + 1)));

            // 断言根对象上的 FontSpec：只换族名，字号 14 与样式原样保留。
            Assert.Equal(expected, model.Caption.Family);
            Assert.Equal(14.0, model.Caption.Size);
            Assert.False(model.Caption.Bold);
            Assert.False(model.Caption.Italic);
            Assert.False(harness.Grid.HasError);
            Assert.False(harness.Events.Popups.IsOpen, "挑完一个族该收层（单选语义）");
            Assert.False(editor.IsEditing, "挑族不把编辑器留在编辑态");
        }

        [Fact]
        public void 滚轮经网格输入路径滚窗口不收层()
        {
            var model = new FontModel();
            using var harness = new GridHarness(model, height: 900);
            harness.Render();

            FontEditor editor = EditorOf(harness, "Caption");
            ClickButton(harness, editor);
            var windowed = (IPopupWindowedListContent)harness.Events.Popups.Content!;

            int before = windowed.FirstVisibleIndex;
            harness.Events.OnPointerWheel(new PointerPoint(10f, 10f, 96d), -120f);

            Assert.True(harness.Events.LastWheelConsumed);
            Assert.True(harness.Events.Popups.IsOpen, "窗口化内容的滚轮是滚窗口，不是关层");
            Assert.Equal(before + 1, windowed.FirstVisibleIndex);
        }

        [Fact]
        public void 重量层降级SelectItem挑同一份族名()
        {
            var model = new FontModel();
            using var harness = new GridHarness(model, height: 900);
            harness.Render();

            FontEditor editor = EditorOf(harness, "Caption");
            ClickButton(harness, editor);
            IPopupContent content = harness.Events.Popups.Content!;

            // 重量层宿主（未认窗口化契约的腿）按 Items 全量列表画，点选回报下标走 SelectItem。
            int index = FontFamilyCatalog.IndexOf("Segoe UI");
            Assert.Equal("Segoe UI", content.Items[index]);
            Assert.True(content.SelectItem(index));
            Assert.Equal("Segoe UI", model.Caption.Family);
            Assert.Equal(14.0, model.Caption.Size);
        }

        [Fact]
        public void 只读字体格点按钮不开层()
        {
            var model = new ReadOnlyFontModel();
            using var harness = new GridHarness(model, height: 900);
            harness.Render();

            FontEditor editor = EditorOf(harness, "Fixed");
            Assert.True(editor.IsReadOnly, "取证前提：只读描述符把编辑器摆成只读");

            ClickButton(harness, editor);

            // 正对照见第一条：可写格点按钮开得起来——这里的沉默不是弹层机制坏了。
            Assert.False(harness.Events.Popups.IsOpen, "只读字体格不该开下拉");
            Assert.False(editor.IsPopupOpen);
        }

        /// <summary>字体模型：一个 FontSpec 属性。</summary>
        public sealed class FontModel
        {
            /// <summary>标题字体（族名带下拉候选，字号与样式不在下拉里）。</summary>
            [DisplayName("标题字体")]
            [Description("族名字段右缘有下拉按钮，候选是系统字体族。")]
            public FontSpec Caption { get; set; } = new FontSpec("Arial", 14, false, false);
        }

        /// <summary>只读字体模型：get-only 属性。</summary>
        public sealed class ReadOnlyFontModel
        {
            /// <summary>不可写的字体属性。</summary>
            [DisplayName("固定字体")]
            [Description("只读的字体。")]
            public FontSpec Fixed { get; } = new FontSpec("Arial", 14, false, false);
        }
    }
}
