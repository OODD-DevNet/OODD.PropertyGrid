// 字体族下拉在 WinForms 重量层上的命中验收（第三十三批）。
//
// WinFormsPopupForm 用同一条 PaintContent 画弹层，字体族内容是窗口化列表：
// 画的是 FirstVisibleIndex 起的 12 行加滚动条，不是全量几百族——
// 命中决策在 A 层 SelectPopupAt，窗口化内容交 SelectVisibleAt 做"可见行 → 全量下标"的映射。
// 负对照：摘掉 A 层的窗口化分支（退回"按 y 算行号 → Items[行号]"），
// 滚过窗口之后点首行会挑到 Items[0] 而不是 Items[FirstVisibleIndex]，必 FAIL。
// 滚轮在重量层走 WinFormsPopupForm.OnMouseWheel → SelectPopupWheel：
// 窗口化内容消费滚轮（滚窗口、到头也消费、不收层），老内容维持"滚轮关层"契约。

using System;
using SkiaSharp;
using OODD.PropertyGrid.Samples;
using OODD.PropertyModel;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Editors;
using OODD.Ui.Layer;
using Xunit;

namespace OODD.Ui.Hosts.WinForms.Tests
{
    /// <summary>字体族下拉重量层窗口化命中的宿主腿验收。</summary>
    public sealed class FontFamilyPopupHostTests
    {
        /// <summary>取标题字体行的编辑器（顺手证明行已物化、按钮几何可得）。</summary>
        private static FontEditor EditorOf(WinFormsHarness harness)
        {
            var editor = harness.Grid.GetEditor(PropertyPath.Root.AppendName("CaptionFont")) as FontEditor;
            Assert.NotNull(editor);
            SKRect button = editor!.FamilyButtonBounds;
            Assert.True(button.Width > 0f, "取证前提：族名按钮几何可得（行已排布），Width=" + button.Width);
            return editor;
        }

        /// <summary>开层：点族名按钮（HeavyPopupProvider 已让重量层接住请求）。</summary>
        private static IPopupWindowedListContent OpenFontPopup(WinFormsHarness harness, FontEditor editor)
        {
            SKRect button = harness.Grid.Viewport.MapToSurface(editor.FamilyButtonBounds);
            harness.Host.PointerDown(button.MidX, button.MidY, PointerButton.Primary);
            Assert.True(harness.Host.Events.Popups.IsOpen, "点族名按钮没开出弹层");
            var windowed = harness.Host.Events.Popups.Content as IPopupWindowedListContent;
            Assert.NotNull(windowed);
            return windowed!;
        }

        [Fact]
        public void 重量层弹层是窗口化列表_高度不随族数膨胀()
        {
            DeviceModel model = new DeviceModel();
            using WinFormsHarness harness = new WinFormsHarness(model, height: 900);
            harness.Host.HeavyPopupProvider = _ => true;
            harness.Render();

            FontEditor editor = EditorOf(harness);
            IPopupWindowedListContent windowed = OpenFontPopup(harness, editor);

            // 取证前提：系统字体族足够多，窗口化才有意义。
            Assert.True(FontFamilyCatalog.Families.Count > windowed.VisibleItemCount,
                "取证前提：字体族 " + FontFamilyCatalog.Families.Count + " 个，得多于窗口 " + windowed.VisibleItemCount + " 行");

            Assert.Equal(PopupMode.Heavy, harness.Host.Events.Popups.Mode);

            // 高度 = 窗口行数 × 行高，跟几百族的总量无关（现场量取，两个数都从内容上读）。
            SKRect box = windowed.ContentBounds;
            Assert.True(Math.Abs(box.Height - windowed.VisibleItemCount * windowed.ItemHeight) < 0.5f,
                "窗口高度 " + box.Height + " 应等于 " + windowed.VisibleItemCount + "×" + windowed.ItemHeight);

            // 开层选中态对准当前族名，且选中行在窗口里。
            int selected = windowed.SelectedIndex;
            Assert.Equal(FontFamilyCatalog.IndexOf("Segoe UI"), selected);
            Assert.True(windowed.FirstVisibleIndex <= selected,
                "首项 " + windowed.FirstVisibleIndex + " 不该越过选中行 " + selected);
            Assert.True(selected < windowed.FirstVisibleIndex + windowed.VisibleItemCount,
                "选中行 " + selected + " 不该落在窗口 " + windowed.FirstVisibleIndex + ".." + (windowed.FirstVisibleIndex + windowed.VisibleItemCount) + " 之外");
        }

        [Fact]
        public void 重量层滚轮滚窗口不收层_到头仍消费()
        {
            DeviceModel model = new DeviceModel();
            using WinFormsHarness harness = new WinFormsHarness(model, height: 900);
            harness.Host.HeavyPopupProvider = _ => true;
            harness.Render();

            FontEditor editor = EditorOf(harness);
            IPopupWindowedListContent windowed = OpenFontPopup(harness, editor);

            int first = windowed.FirstVisibleIndex;
            Assert.True(harness.Host.SelectPopupWheel(-120), "窗口化内容要消费滚轮");
            Assert.Equal(first + 1, windowed.FirstVisibleIndex);
            Assert.True(harness.Host.Events.Popups.IsOpen, "滚窗口不收层");

            // 滚到尽头再滚：仍消费（到头也消费），首项不动、弹层不关。
            int maxFirst = Math.Max(0, FontFamilyCatalog.Families.Count - windowed.VisibleItemCount);
            while (windowed.FirstVisibleIndex < maxFirst)
            {
                Assert.True(harness.Host.SelectPopupWheel(-120));
            }

            Assert.Equal(maxFirst, windowed.FirstVisibleIndex);
            Assert.True(harness.Host.SelectPopupWheel(-120), "滚到尽头滚轮也要消费，不能转成关层");
            Assert.Equal(maxFirst, windowed.FirstVisibleIndex);
            Assert.True(harness.Host.Events.Popups.IsOpen);
        }

        [Fact]
        public void 重量层点可见行挑族写回_字号样式保留()
        {
            DeviceModel model = new DeviceModel();
            using WinFormsHarness harness = new WinFormsHarness(model, height: 900);
            harness.Host.HeavyPopupProvider = _ => true;
            harness.Render();

            FontEditor editor = EditorOf(harness);
            IPopupWindowedListContent windowed = OpenFontPopup(harness, editor);

            // 挑选中行旁边的一行：必在窗口内，且必不是当前族（发了值才算挑成功）。
            int selected = windowed.SelectedIndex;
            int target = selected + 1;
            if (target >= windowed.FirstVisibleIndex + windowed.VisibleItemCount) target = selected - 1;
            Assert.True(target >= windowed.FirstVisibleIndex && target < windowed.FirstVisibleIndex + windowed.VisibleItemCount,
                "取证前提：目标行 " + target + " 在窗口内");
            string expected = windowed.Items[target];

            float ly = (target - windowed.FirstVisibleIndex + 0.5f) * windowed.ItemHeight;
            Assert.True(harness.Host.SelectPopupAt(60f, ly));

            // 字号与样式原样保留——族名下拉不该动另外两个字段。
            Assert.Equal(expected, model.CaptionFont.Family);
            Assert.Equal(14.0, model.CaptionFont.Size);
            Assert.True(model.CaptionFont.Bold);
            Assert.False(model.CaptionFont.Italic);
            Assert.False(harness.Host.Events.Popups.IsOpen);
        }

        [Fact]
        public void 滚动后点首行选中的是Items首项而非Items零()
        {
            DeviceModel model = new DeviceModel();
            using WinFormsHarness harness = new WinFormsHarness(model, height: 900);
            harness.Host.HeavyPopupProvider = _ => true;
            harness.Render();

            FontEditor editor = EditorOf(harness);
            IPopupWindowedListContent windowed = OpenFontPopup(harness, editor);

            Assert.True(harness.Host.SelectPopupWheel(-120), "取证前提：先滚一格，让首项挪到 Items[1]");
            int first = windowed.FirstVisibleIndex;
            Assert.True(first > 0, "取证前提：滚动后首项下标 " + first + " 必须大于 0");
            string expected = windowed.Items[first];

            // 点窗口首行。负对照：A 层退回「按 y 算行号 → Items[行号]」会挑到 Items[0]，必 FAIL。
            float ly = 0.5f * windowed.ItemHeight;
            Assert.True(harness.Host.SelectPopupAt(60f, ly));
            Assert.Equal(expected, model.CaptionFont.Family);
            Assert.NotEqual(windowed.Items[0], model.CaptionFont.Family);
            Assert.False(harness.Host.Events.Popups.IsOpen);
        }
    }
}
