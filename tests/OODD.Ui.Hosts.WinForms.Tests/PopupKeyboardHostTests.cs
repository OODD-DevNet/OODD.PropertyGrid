// 弹层键盘导航在 WinForms 重量层上的验收（第三十四批）。
//
// WinFormsPopupForm 永不抢焦点（WS_EX_NOACTIVATE）：弹层开着时键盘仍在主表面，
// 经 A 层 KeyDown → 内核 UiEventHandler.OnKeyDown → 弹层优先路由（HandleKey）。
// 所以重量层不需要自己的键盘接线——这一腿证的正是"键盘通道没被重量层截走"：
// 挪高亮、回车写回、Esc 取消，三条都走主表面那一路。
// 负对照：摘掉内核的弹层路由（UiEventHandler 的 HandleKey 分支），三条必 FAIL。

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
    /// <summary>弹层键盘导航重量层窗口的宿主腿验收。</summary>
    public sealed class PopupKeyboardHostTests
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
        public void 键盘经主表面通道挪高亮_已提交值不动()
        {
            DeviceModel model = new DeviceModel();
            using WinFormsHarness harness = new WinFormsHarness(model, height: 900);
            harness.Host.HeavyPopupProvider = _ => true;
            harness.Render();

            FontEditor editor = EditorOf(harness);
            IPopupWindowedListContent windowed = OpenFontPopup(harness, editor);
            var kb = (IPopupKeyboardContent)windowed;
            int selected = windowed.SelectedIndex;
            Assert.Equal(FontFamilyCatalog.IndexOf("Segoe UI"), selected);
            Assert.True(selected + 2 < windowed.FirstVisibleIndex + windowed.VisibleItemCount,
                "取证前提：高亮下方还有两行在窗口内");

            harness.Host.KeyDown(new KeyInfo(KeyAction.Down));
            harness.Host.KeyDown(new KeyInfo(KeyAction.Down));

            Assert.Equal(selected + 2, kb.HighlightedIndex);
            Assert.Equal(selected, windowed.SelectedIndex);
            Assert.True(model.CaptionFont.Family == "Segoe UI", "方向键只挪高亮，模型不动，实际 " + model.CaptionFont.Family);
            Assert.True(harness.Host.Events.Popups.IsOpen);
            Assert.Equal(PopupMode.Heavy, harness.Host.Events.Popups.Mode);
        }

        [Fact]
        public void 回车写回模型并收层()
        {
            DeviceModel model = new DeviceModel();
            using WinFormsHarness harness = new WinFormsHarness(model, height: 900);
            harness.Host.HeavyPopupProvider = _ => true;
            harness.Render();

            FontEditor editor = EditorOf(harness);
            IPopupWindowedListContent windowed = OpenFontPopup(harness, editor);
            var kb = (IPopupKeyboardContent)windowed;

            harness.Host.KeyDown(new KeyInfo(KeyAction.Down));
            harness.Host.KeyDown(new KeyInfo(KeyAction.Down));
            string expected = windowed.Items[kb.HighlightedIndex];
            Assert.NotEqual("Segoe UI", expected);

            harness.Host.KeyDown(new KeyInfo(KeyAction.Enter));

            Assert.False(harness.Host.Events.Popups.IsOpen, "确认即收层");
            Assert.Equal(expected, model.CaptionFont.Family);
            Assert.Equal(14.0, model.CaptionFont.Size);
            Assert.True(model.CaptionFont.Bold);
            Assert.False(model.CaptionFont.Italic);
        }

        [Fact]
        public void Esc取消不写模型()
        {
            DeviceModel model = new DeviceModel();
            using WinFormsHarness harness = new WinFormsHarness(model, height: 900);
            harness.Host.HeavyPopupProvider = _ => true;
            harness.Render();

            FontEditor editor = EditorOf(harness);
            IPopupWindowedListContent windowed = OpenFontPopup(harness, editor);
            var kb = (IPopupKeyboardContent)windowed;

            harness.Host.KeyDown(new KeyInfo(KeyAction.Down));
            harness.Host.KeyDown(new KeyInfo(KeyAction.Down));
            Assert.True(windowed.SelectedIndex + 2 == kb.HighlightedIndex,
                "取证前提：高亮已挪开（selected=" + windowed.SelectedIndex + " highlight=" + kb.HighlightedIndex + "）");

            harness.Host.KeyDown(new KeyInfo(KeyAction.Escape));

            Assert.False(harness.Host.Events.Popups.IsOpen);
            Assert.True(model.CaptionFont.Family == "Segoe UI", "Esc 不写值，实际 " + model.CaptionFont.Family);
            Assert.Equal(14.0, model.CaptionFont.Size);
        }
    }
}
