// 弹层键盘导航的验收（内核层）。
//
// 钉的是 0.36 诚实边界里挂账的三件事：方向键挪高亮、回车挑中、键盘开层：
//   · 高亮 ≠ 已提交值——方向键只挪高亮（Enter 才写值，Esc 收层不写），已提交行不动；
//   · 到头没动也算消费——弹层开着时方向键不该漏给焦点导航；
//   · 旧内容（没认 IPopupKeyboardContent 的弹层）按键原样落回焦点控件，老契约一字不改；
//   · 窗口化列表（字体族）挪高亮时窗口跟着滚，回车经 PickFamily 落值、字号样式保留；
//   · Ctrl+Down 开字体族下拉（键盘开层路径），只读不开。
//
// 像素判据：键盘挪过高亮后，轻量层画的是高亮行、已提交行不再有选中底——
// 同一张表面先后两次测量，正对照（挪前）与负对照（挪后）都在。

using System;
using System.Collections.Generic;
using SkiaSharp;
using Xunit;
using OODD.Ui.Core;
using OODD.Ui.Editors;
using OODD.Ui.Input;
using OODD.Ui.Layer;
using OODD.Ui.Tests.Input;

namespace OODD.Ui.Tests.Editors
{
    /// <summary>弹层键盘导航的验收用例。</summary>
    public class PopupKeyboardTests
    {
        private static TestScene NewDropdownScene(out DropdownEditor dropdown, out List<string> events)
        {
            TestScene scene = new TestScene(new LegTestHost());
            dropdown = new DropdownEditor(new[] { "Alpha", "Beta", "Gamma" });
            scene.Stack.AddAt(dropdown, new SKRect(0f, 0f, 120f, 20f));
            scene.Layout();
            dropdown.PopupService = scene.Handler.Popups;
            List<string> recorded = new List<string>();
            dropdown.ValueChanged += value => recorded.Add(value);
            events = recorded;
            return scene;
        }

        private static TestScene NewFontScene(out FontEditor editor)
        {
            TestScene scene = new TestScene(new LegTestHost());
            editor = new FontEditor("字体", "Arial, 12, Regular");
            scene.Stack.AddAt(editor, new SKRect(0f, 0f, 220f, 20f));
            scene.Layout();
            editor.PopupService = scene.Handler.Popups;
            return scene;
        }

        [Fact]
        public void 方向键挪键盘高亮_已提交值不动弹层不关()
        {
            TestScene scene = NewDropdownScene(out DropdownEditor dropdown, out List<string> events);
            dropdown.Value = "Alpha";

            Assert.True(dropdown.OpenPopup());
            var kb = (IPopupKeyboardContent)scene.Handler.Popups.Content!;
            Assert.Equal(0, kb.HighlightedIndex);
            Assert.Equal(0, scene.Handler.Popups.Content!.SelectedIndex);

            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Down));

            Assert.Equal(1, kb.HighlightedIndex);
            Assert.Equal(0, scene.Handler.Popups.Content!.SelectedIndex);
            Assert.Equal("Alpha", dropdown.Value);
            Assert.Empty(events);
            Assert.True(scene.Handler.Popups.IsOpen, "挪高亮不收层");
        }

        [Fact]
        public void 回车确认挑中高亮行_写值收层发事件()
        {
            TestScene scene = NewDropdownScene(out DropdownEditor dropdown, out List<string> events);
            dropdown.Value = "Alpha";

            Assert.True(dropdown.OpenPopup());
            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Down));
            var kb = (IPopupKeyboardContent)scene.Handler.Popups.Content!;
            Assert.Equal(1, kb.HighlightedIndex);

            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Enter));

            Assert.Equal("Beta", dropdown.Value);
            Assert.Equal(4, dropdown.Value.Length);      // 追加写会得到 9 个字符
            Assert.Single(events);
            Assert.Equal("Beta", events[0]);
            Assert.False(scene.Handler.Popups.IsOpen, "确认即收层");
        }

        [Fact]
        public void Esc取消不写值_高亮挪过也不写()
        {
            TestScene scene = NewDropdownScene(out DropdownEditor dropdown, out List<string> events);
            dropdown.Value = "Alpha";

            Assert.True(dropdown.OpenPopup());
            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Down));
            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Down));
            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Escape));

            Assert.False(scene.Handler.Popups.IsOpen);
            Assert.Equal("Alpha", dropdown.Value);
            Assert.Empty(events);
        }

        [Fact]
        public void 方向键到头钳位_管理器仍消费()
        {
            TestScene scene = NewDropdownScene(out DropdownEditor dropdown, out List<string> events);
            dropdown.Value = "Alpha";

            Assert.True(dropdown.OpenPopup());
            var kb = (IPopupKeyboardContent)scene.Handler.Popups.Content!;

            for (int i = 0; i < 10; i++) scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Down));
            Assert.Equal(2, kb.HighlightedIndex);
            Assert.True(scene.Handler.Popups.HandleKey(new KeyInfo(KeyAction.Down)),
                "到头没动也算消费：弹层开着时方向键不该漏给焦点导航");
            Assert.Equal(2, kb.HighlightedIndex);

            for (int i = 0; i < 10; i++) scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Up));
            Assert.Equal(0, kb.HighlightedIndex);
            Assert.True(scene.Handler.Popups.HandleKey(new KeyInfo(KeyAction.Up)), "顶到第 0 行再按 Up 仍消费");
            Assert.Equal(0, kb.HighlightedIndex);
        }

        [Fact]
        public void Home跳首行_End跳末行()
        {
            TestScene scene = NewDropdownScene(out DropdownEditor dropdown, out List<string> events);
            dropdown.Value = "Alpha";

            Assert.True(dropdown.OpenPopup());
            var kb = (IPopupKeyboardContent)scene.Handler.Popups.Content!;

            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Down));
            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Down));
            Assert.Equal(2, kb.HighlightedIndex);

            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Home));
            Assert.Equal(0, kb.HighlightedIndex);

            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.End));
            Assert.Equal(2, kb.HighlightedIndex);
            Assert.True(scene.Handler.Popups.IsOpen, "Home/End 只挪高亮，不收层");
        }

        [Fact]
        public void PageDown翻到末行_PageUp翻回首行_普通下拉一页即全量()
        {
            TestScene scene = NewDropdownScene(out DropdownEditor dropdown, out List<string> events);
            dropdown.Value = "Alpha";

            Assert.True(dropdown.OpenPopup());
            var kb = (IPopupKeyboardContent)scene.Handler.Popups.Content!;

            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.PageDown));
            Assert.True(kb.HighlightedIndex == 2, "三个候选项一页翻到底");
            Assert.True(scene.Handler.Popups.Content!.SelectedIndex == 0, "翻页不写值");
            Assert.Empty(events);

            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.PageUp));
            Assert.Equal(0, kb.HighlightedIndex);
            Assert.True(scene.Handler.Popups.IsOpen, "翻页不收层");
        }

        [Fact]
        public void 字体族PageDown翻一页_可见窗口跟随高亮()
        {
            TestScene scene = NewFontScene(out FontEditor editor);

            Assert.True(editor.OpenPopup());
            var content = (IPopupWindowedListContent)scene.Handler.Popups.Content!;
            var kb = (IPopupKeyboardContent)content;
            int firstBefore = scene.Handler.Popups.DisplayFirstIndex;
            int highlightBefore = kb.HighlightedIndex;

            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.PageDown));
            Assert.True(kb.HighlightedIndex == highlightBefore + 12, "字体族一页 = VisibleItemCount");
            Assert.True(scene.Handler.Popups.DisplayFirstIndex > firstBefore,
                "翻页后可见窗口必须跟着高亮走，不能画着旧 12 行、高亮在窗外");
            int firstAfterDown = scene.Handler.Popups.DisplayFirstIndex;

            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.PageUp));
            Assert.Equal(highlightBefore, kb.HighlightedIndex);
            Assert.True(scene.Handler.Popups.DisplayFirstIndex < firstAfterDown, "翻回去窗口也往回走");
        }

        [Fact]
        public void 旧内容不认键盘_按键落回焦点控件()
        {
            using TestScene scene = new TestScene(new LegTestHost());
            FocusProbe first = new FocusProbe();
            FocusProbe second = new FocusProbe();
            scene.Stack.AddAt(first, new SKRect(0f, 0f, 50f, 20f));
            scene.Stack.AddAt(second, new SKRect(60f, 0f, 110f, 20f));
            scene.Layout();

            // 点中第一个探针拿焦点，再开一个"老内容"（只认 IPopupContent，不认键盘契约）。
            scene.Handler.OnPointerDown(new PointerPoint(10f, 10f, 96d));
            Assert.Same(first, scene.Root.FocusedWidget);
            Assert.True(scene.Handler.Popups.Show(new LegacyPopupContent(new SKRect(120f, 10f, 190f, 90f), 3, 20f)));

            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Tab));

            Assert.True(ReferenceEquals(second, scene.Root.FocusedWidget),
                "老内容不认键盘契约：Tab 原样落回焦点导航，弹层不许劫持按键");
            Assert.True(scene.Handler.Popups.IsOpen, "老内容也不该被 Tab 收层（收层只归 ESC/点外/滚轮/选完）");
        }

        [Fact]
        public void 没开层时管理器不认按键()
        {
            using TestScene scene = new TestScene(new LegTestHost());

            Assert.False(scene.Handler.Popups.IsOpen);
            Assert.False(scene.Handler.Popups.HandleKey(new KeyInfo(KeyAction.Down)));
            Assert.False(scene.Handler.Popups.HandleKey(new KeyInfo(KeyAction.Enter)));
        }

        [Fact]
        public void 键盘挪高亮_轻量层画高亮行_已提交行不再有选中底()
        {
            TestScene scene = NewDropdownScene(out DropdownEditor dropdown, out List<string> events);
            scene.Host.Popups.AcceptHeavy = false; // 降级轻量层：PaintLightweight 才画
            dropdown.Value = "Alpha";

            Assert.True(dropdown.OpenPopup());
            IPopupContent content = scene.Handler.Popups.Content!;
            SKRect box = content.ContentBounds;
            SKRect RowBand(int i) => new SKRect(box.Left + 4f, box.Top + i * 20f + 2f, box.Right - 4f, box.Top + (i + 1) * 20f - 2f);
            SKColor selection = scene.Root.Theme.SelectionColor;

            // 正对照（挪前）：高亮与已提交行重合，第 0 行有选中底。
            int before = PaintAndCount(scene, RowBand(0), selection);
            Assert.True(before > 0, "取证前提：挪前第 0 行有选中底，实测 " + before);

            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Down));
            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Down));

            int row2 = PaintAndCount(scene, RowBand(2), selection);
            int row0 = PaintAndCount(scene, RowBand(0), selection);
            Assert.True(row2 > 0, "挪后高亮停在第 2 行：选中底跟着挪，实测 " + row2);
            Assert.Equal(0, row0);
            Assert.True(before > 0, "负对照的正对照：同一测量挪前实测 " + before + "，row0==0 不是探针空转");
        }

        [Fact]
        public void 字体族方向键跨窗口_窗口跟着滚()
        {
            TestScene scene = NewFontScene(out FontEditor editor);
            Assert.True(editor.OpenPopup());

            var windowed = (IPopupWindowedListContent)scene.Handler.Popups.Content!;
            var kb = (IPopupKeyboardContent)windowed;
            int first0 = windowed.FirstVisibleIndex;
            int highlight0 = kb.HighlightedIndex;
            Assert.True(highlight0 >= first0, "取证前提：开层时高亮在窗口内（FirstVisible = clamp(selected-3)）");
            Assert.True(highlight0 + FontEditor.VisibleItemCount <= windowed.Items.Count - 1,
                "取证前提：高亮下方还有一整窗的族名，方向键才跨得出窗口下缘（highlight=" + highlight0 + " count=" + windowed.Items.Count + "）");

            for (int i = 0; i < FontEditor.VisibleItemCount; i++) scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Down));

            Assert.Equal(highlight0 + FontEditor.VisibleItemCount, kb.HighlightedIndex);
            Assert.Equal(highlight0 + 1, windowed.FirstVisibleIndex);
            Assert.True(kb.HighlightedIndex >= windowed.FirstVisibleIndex);
            Assert.True(kb.HighlightedIndex < windowed.FirstVisibleIndex + windowed.VisibleItemCount,
                "挪完高亮必须仍落在窗口内，画了看不见就是假滚动");
        }

        [Fact]
        public void 字体族回车挑高亮行_字号样式保留()
        {
            TestScene scene = NewFontScene(out FontEditor editor);
            Assert.True(editor.OpenPopup());

            var windowed = (IPopupWindowedListContent)scene.Handler.Popups.Content!;
            var kb = (IPopupKeyboardContent)windowed;
            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Down));
            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Down));
            string expected = windowed.Items[kb.HighlightedIndex];
            Assert.NotEqual("Arial", expected);

            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Enter));

            Assert.False(scene.Handler.Popups.IsOpen);
            Assert.False(editor.IsPopupOpen);
            Assert.Equal(expected, editor.GetFieldText(0));
            Assert.Equal("12", editor.GetFieldText(1));
            Assert.Equal("Regular", editor.GetFieldText(2));
        }

        [Fact]
        public void 字体族Ctrl加Down开层_只读不开()
        {
            TestScene scene = NewFontScene(out FontEditor editor);

            Assert.False(editor.IsPopupOpen);
            Assert.True(editor.OnKey(new KeyInfo(KeyAction.Down, control: true)), "Ctrl+Down 开族名下拉并消费");
            Assert.True(editor.IsPopupOpen);
            Assert.True(scene.Handler.Popups.IsOpen);
            Assert.IsAssignableFrom<IPopupWindowedListContent>(scene.Handler.Popups.Content);

            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Escape));
            Assert.False(scene.Handler.Popups.IsOpen);

            editor.IsReadOnly = true;
            Assert.False(editor.OnKey(new KeyInfo(KeyAction.Down, control: true)), "只读格不开层");
            Assert.False(scene.Handler.Popups.IsOpen);
        }

        [Fact]
        public void 字体族滚轮只滚窗口_键盘高亮不动()
        {
            TestScene scene = NewFontScene(out FontEditor editor);
            Assert.True(editor.OpenPopup());

            var windowed = (IPopupWindowedListContent)scene.Handler.Popups.Content!;
            var kb = (IPopupKeyboardContent)windowed;
            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Down));
            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Down));
            int highlight = kb.HighlightedIndex;

            Assert.True(windowed.WheelScroll(-120f));

            Assert.Equal(highlight, kb.HighlightedIndex);
            Assert.True(windowed.FirstVisibleIndex > 0, "滚轮把窗口滚了一格");
            Assert.True(scene.Handler.Popups.IsOpen);
        }

        [Fact]
        public void 键盘挪过高亮后_鼠标点行仍按命中映射挑()
        {
            TestScene scene = NewDropdownScene(out DropdownEditor dropdown, out List<string> events);
            dropdown.Value = "Alpha";

            Assert.True(dropdown.OpenPopup());
            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Down));
            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Down));
            Assert.Equal(2, ((IPopupKeyboardContent)scene.Handler.Popups.Content!).HighlightedIndex);

            // 鼠标点第 0 行：鼠标命中按行几何算，不该被键盘高亮带偏。
            scene.Handler.OnPointerDown(new PointerPoint(20f, 30f, 96d));

            Assert.Equal("Alpha", dropdown.Value);
            Assert.False(scene.Handler.Popups.IsOpen);
        }

        /// <summary>
        /// 清底 → 按内核轻量层入口画一帧 → 数一块区域里接近目标色的像素。
        /// 与 UiLayerHost.Paint 内部同一条路（manager.PaintLightweight），不另立第二套绘制。
        /// </summary>
        private static int PaintAndCount(TestScene scene, SKRect logical, SKColor target)
        {
            LegTestHost host = scene.Host;
            SKCanvas canvas = host.Canvas;
            canvas.Clear(SKColors.White);
            canvas.Save();
            float scale = host.ScaleFactor > 0f ? host.ScaleFactor : 1f;
            canvas.Scale(scale);
            scene.Handler.Popups.PaintLightweight(canvas, scene.Root.Theme, scene.Root.Paints);
            canvas.Restore();
            host.Flush();

            SKPixmap? pm = host.PeekPixels();
            Assert.NotNull(pm);
            int count = 0;
            SKRectI rect = InkProbe.ToDevice(logical, host.ScaleFactor);
            int left = Math.Max(0, rect.Left);
            int top = Math.Max(0, rect.Top);
            int right = Math.Min(pm!.Width, rect.Right);
            int bottom = Math.Min(pm.Height, rect.Bottom);
            for (int y = top; y < bottom; y++)
            {
                for (int x = left; x < right; x++)
                {
                    SKColor c = pm.GetPixelColor(x, y);
                    if (Math.Abs(c.Red - target.Red) <= 24
                        && Math.Abs(c.Green - target.Green) <= 24
                        && Math.Abs(c.Blue - target.Blue) <= 24)
                    {
                        count++;
                    }
                }
            }
            return count;
        }

        /// <summary>老弹层假件：只认 IPopupContent，不认键盘契约——管理器必须原样放行按键。</summary>
        private sealed class LegacyPopupContent : IPopupContent
        {
            private readonly List<string> _items = new List<string>();

            public LegacyPopupContent(SKRect surfaceBounds, int itemCount, float itemHeight)
            {
                SurfaceBounds = surfaceBounds;
                ContentBounds = surfaceBounds;
                ItemHeight = itemHeight;
                for (int i = 0; i < itemCount; i++) _items.Add("item" + i);
            }

            public IReadOnlyList<string> Items { get { return _items; } }

            public int SelectedIndex { get; set; } = -1;

            public int OwnerCellIndex { get { return -1; } }

            public object? Payload { get { return null; } }

            public float ItemHeight { get; }

            public SKRect ContentBounds { get; }

            public SKRect SurfaceBounds { get; }

            public void PaintContent(SKCanvas canvas, UiTheme theme, UiPaints paints)
            {
            }

            public bool SelectItem(int index)
            {
                SelectedIndex = index;
                return true;
            }
        }
    }
}
