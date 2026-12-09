// 字体族下拉的验收（内核层）。
//
// 钉的是「弹层真的开得起来、窗口化不撑爆、点得中、滚得动、挑得准、收得掉」：
//   · 窗口化 → 弹层高度 = 可见窗口条数 × 行高，几百个族名不把弹层撑成通天瀑；
//   · 命中映射 → 窗口第 row 行对应 Items[FirstVisible + row]，滚动后选的仍是点中的那个族；
//   · 滚轮 → 窗口化内容消费滚轮（不收层），老弹层（普通下拉）滚轮关层契约原样保留；
//   · 挑族 → 只换第 0 段，字号与样式原样保留，走 MultiFieldEditor 既有校验闸门；
//   · 只读 / 无弹层服务 → 不开层。
//
// 候选来自 FontFamilyCatalog（本机真实字体族，Windows 上至少有 Arial / Segoe UI）：
// 判据全部用现场量取的下标与相对关系，不写死族数。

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
    /// <summary>字体族下拉的验收用例。</summary>
    public class FontFamilyPopupTests
    {
        private static TestScene NewScene(out FontEditor editor, string initial = "Arial, 12, Regular")
        {
            TestScene scene = new TestScene(new LegTestHost());
            editor = new FontEditor("字体", initial);
            scene.Stack.AddAt(editor, new SKRect(0f, 0f, 220f, 20f));
            scene.Layout();
            editor.PopupService = scene.Handler.Popups;
            return scene;
        }

        [Fact]
        public void 点族名按钮打开弹层_内容是窗口化列表_高度不随族数膨胀()
        {
            using TestScene scene = NewScene(out FontEditor editor);

            SKRect button = editor.FamilyButtonBounds;
            Assert.True(button.Width > 0f, "取证前提：下拉按钮几何可得");

            Assert.True(editor.OnPointerDown(new PointerPoint(button.MidX, button.MidY, 96d)));
            Assert.True(editor.IsPopupOpen);
            Assert.True(scene.Handler.Popups.IsOpen);

            IPopupContent? content = scene.Handler.Popups.Content;
            Assert.NotNull(content);
            // 负对照：内容不是窗口化列表契约，管理器就退回全量竖直数学，滚动后必然选错行。
            Assert.IsAssignableFrom<IPopupWindowedListContent>(content);
            Assert.IsAssignableFrom<IPopupMutableContent>(content);

            int count = content!.Items.Count;
            Assert.True(count > FontEditor.VisibleItemCount,
                "取证前提：本机字体族数（" + count + "）必须超过窗口条数，窗口化才有可证明的意义");
            // 窗口化的核心证据：弹层高度按窗口条数算，不按全量族数算。
            Assert.Equal(FontEditor.VisibleItemCount * editor.ItemHeight, content.ContentBounds.Height, 3f);
            var windowed = (IPopupWindowedListContent)content;
            Assert.Equal(FontEditor.VisibleItemCount, windowed.VisibleItemCount);
        }

        [Fact]
        public void 开层选中态对准当前族名_首项让选中行可见()
        {
            using TestScene scene = NewScene(out FontEditor editor);
            Assert.True(editor.OpenPopup());

            var windowed = (IPopupWindowedListContent)scene.Handler.Popups.Content!;
            int selected = windowed.SelectedIndex;
            Assert.Equal(FontFamilyCatalog.IndexOf("Arial"), selected);
            Assert.True(selected >= 0, "取证前提：本机必须有 Arial（Windows 常驻族）");

            Assert.True(windowed.FirstVisibleIndex <= selected,
                "开层时选中行必须落在窗口内，否则用户看不见自己停在哪个族上");
            Assert.True(selected < windowed.FirstVisibleIndex + windowed.VisibleItemCount);
        }

        [Fact]
        public void 窗口命中点中可见行_族名写回段零_字号样式保留并收层()
        {
            using TestScene scene = NewScene(out FontEditor editor);
            List<string> events = new List<string>();
            editor.ValueChanged += text => events.Add(text);

            Assert.True(editor.OpenPopup());
            var windowed = (IPopupWindowedListContent)scene.Handler.Popups.Content!;
            int rowIndex = windowed.SelectedIndex - windowed.FirstVisibleIndex;
            int targetIndex = windowed.FirstVisibleIndex + rowIndex + 1;
            Assert.True(targetIndex < windowed.FirstVisibleIndex + windowed.VisibleItemCount,
                "取证前提：选中行的下一行也在窗口内");
            string expected = windowed.Items[targetIndex];
            Assert.NotEqual("Arial", expected);

            SKRect sb = windowed.SurfaceBounds;
            SKPoint hit = new SKPoint(sb.Left + 60f, sb.Top + (rowIndex + 1) * editor.ItemHeight + editor.ItemHeight * 0.5f);
            Assert.True(scene.Handler.Popups.SelectAt(hit));
            Assert.False(scene.Handler.Popups.IsOpen);
            Assert.False(editor.IsPopupOpen);

            Assert.Equal(expected, editor.GetFieldText(0));
            Assert.Equal("12", editor.GetFieldText(1));
            Assert.Equal("Regular", editor.GetFieldText(2));
            Assert.Single(events);
            Assert.Equal(expected + ", 12, Regular", events[0]);
        }

        [Fact]
        public void 滚动后经管理器点可见行_挑中窗口映射的全量下标()
        {
            using TestScene scene = NewScene(out FontEditor editor);
            Assert.True(editor.OpenPopup());

            var windowed = (IPopupWindowedListContent)scene.Handler.Popups.Content!;
            // 先滚一格：首项挪到 Items[1]，此后"窗口第 row 行"与"Items[row]"不再重合。
            Assert.True(windowed.WheelScroll(-120f));
            int first = windowed.FirstVisibleIndex;
            Assert.True(first > 0, "取证前提：滚动后首项下标 " + first + " 必须大于 0");

            // 点窗口首行：走 manager.SelectAt → 窗口化分支 → SelectVisibleAt。
            // 负对照：摘掉管理器的窗口化分支，竖直数学按 y 算出下标 0，挑到 Items[0]，必 FAIL。
            SKRect sb = windowed.SurfaceBounds;
            Assert.True(scene.Handler.Popups.SelectAt(new SKPoint(sb.Left + 60f, sb.Top + editor.ItemHeight * 0.5f)));
            Assert.False(scene.Handler.Popups.IsOpen);
            Assert.Equal(windowed.Items[first], editor.GetFieldText(0));
            Assert.NotEqual(windowed.Items[0], editor.GetFieldText(0));
        }

        [Fact]
        public void 窗口外命中不选中_弹层留着()
        {
            using TestScene scene = NewScene(out FontEditor editor);
            Assert.True(editor.OpenPopup());

            var windowed = (IPopupWindowedListContent)scene.Handler.Popups.Content!;
            SKRect sb = windowed.SurfaceBounds;
            Assert.False(windowed.SelectVisibleAt(new SKPoint(sb.MidX, sb.Bottom + 5f)));
            Assert.False(windowed.SelectVisibleAt(new SKPoint(sb.MidX, sb.Top - 5f)));
            Assert.True(scene.Handler.Popups.IsOpen);

            // 点中的行必须真的对上条目：窗口首行就是 Items[FirstVisibleIndex]。
            Assert.True(windowed.SelectVisibleAt(new SKPoint(sb.Left + 60f, sb.Top + editor.ItemHeight * 0.5f)));
            Assert.Equal(windowed.Items[windowed.FirstVisibleIndex], editor.GetFieldText(0));
        }

        [Fact]
        public void 滚轮滚窗口_首项移动_不收层_通知宿主()
        {
            using TestScene scene = NewScene(out FontEditor editor);
            Assert.True(editor.OpenPopup());

            var windowed = (IPopupWindowedListContent)scene.Handler.Popups.Content!;
            int changed = 0;
            scene.Handler.Popups.ContentChanged += () => changed++;

            int before = windowed.FirstVisibleIndex;
            // 内核输入路径（轻量层宿主走这条）：滚轮向下滚一档。
            scene.Handler.OnPointerWheel(new PointerPoint(10f, 10f, 96d), -120f);
            Assert.True(scene.Handler.LastWheelConsumed);
            Assert.True(scene.Handler.Popups.IsOpen, "窗口化内容的滚轮是滚窗口，不是关层");
            Assert.Equal(before + 1, windowed.FirstVisibleIndex);
            Assert.True(changed >= 1, "首项变了要通知宿主重画（WinForms 独立弹窗靠它 Invalidate）");
        }

        [Fact]
        public void 滚到尽头滚轮仍消费_弹层不关()
        {
            using TestScene scene = NewScene(out FontEditor editor);
            Assert.True(editor.OpenPopup());

            var windowed = (IPopupWindowedListContent)scene.Handler.Popups.Content!;
            int maxFirst = windowed.Items.Count - windowed.VisibleItemCount;
            Assert.True(maxFirst > 0, "取证前提：族数超过窗口条数，「到头」才有意义");

            while (windowed.FirstVisibleIndex < maxFirst) Assert.True(windowed.WheelScroll(-120f));
            Assert.Equal(maxFirst, windowed.FirstVisibleIndex);

            // 到头继续滚：消费（不把弹层交给关层路径），首项不动，弹层留着。
            Assert.True(windowed.WheelScroll(-120f));
            Assert.Equal(maxFirst, windowed.FirstVisibleIndex);
            Assert.True(scene.Handler.Popups.IsOpen);
        }

        [Fact]
        public void 老弹层滚轮契约不变_普通下拉仍被滚轮关掉()
        {
            using TestScene scene = new TestScene(new LegTestHost());
            var dropdown = new DropdownEditor(new[] { "甲", "乙", "丙" });
            scene.Stack.AddAt(dropdown, new SKRect(0f, 40f, 220f, 60f));
            scene.Layout();
            dropdown.PopupService = scene.Handler.Popups;
            Assert.True(dropdown.OpenPopup());

            scene.Handler.OnPointerWheel(new PointerPoint(10f, 10f, 96d), -120f);
            Assert.False(scene.Handler.Popups.IsOpen, "不认滚轮的内容按老契约收层——窗口化不能把这条吃掉");
        }

        [Fact]
        public void 只读格不开层也挑不动()
        {
            using TestScene scene = NewScene(out FontEditor editor);
            editor.IsReadOnly = true;
            editor.PopupService = scene.Handler.Popups;

            SKRect button = editor.FamilyButtonBounds;
            Assert.True(button.Width > 0f);
            editor.OnPointerDown(new PointerPoint(button.MidX, button.MidY, 96d));
            Assert.False(editor.IsPopupOpen);
            Assert.False(scene.Handler.Popups.IsOpen);

            Assert.True(editor.OpenPopup() == false);
            Assert.Null(scene.Handler.Popups.Content);
        }

        [Fact]
        public void 没有弹层服务时点按钮不开层()
        {
            using TestScene scene = NewScene(out FontEditor editor);
            editor.PopupService = null;

            SKRect button = editor.FamilyButtonBounds;
            editor.OnPointerDown(new PointerPoint(button.MidX, button.MidY, 96d));
            Assert.False(editor.IsPopupOpen);
            Assert.False(editor.OpenPopup());
        }

        [Fact]
        public void 点按钮不进文本编辑态_点正文才进()
        {
            using TestScene scene = NewScene(out FontEditor editor);

            SKRect button = editor.FamilyButtonBounds;
            editor.OnPointerDown(new PointerPoint(button.MidX, button.MidY, 96d));
            Assert.False(editor.IsEditing);

            using TestScene scene2 = NewScene(out FontEditor editor2);
            editor2.OnPointerDown(new PointerPoint(120f, 10f, 96d));
            Assert.True(editor2.IsEditing);
        }

        [Fact]
        public void 重量层降级SelectItem挑同一份族名_挑当前族不发事件()
        {
            using TestScene scene = NewScene(out FontEditor editor);
            Assert.True(editor.OpenPopup());

            IPopupContent content = scene.Handler.Popups.Content!;
            int segoe = FontFamilyCatalog.IndexOf("Segoe UI");
            Assert.True(segoe >= 0, "取证前提：本机必须有 Segoe UI");

            List<string> events = new List<string>();
            editor.ValueChanged += text => events.Add(text);

            Assert.True(content.SelectItem(segoe));
            Assert.Equal("Segoe UI", editor.GetFieldText(0));
            Assert.Equal("Segoe UI, 12, Regular", events[0]);

            // 挑当前族：脏值闸门拦住，不发事件——与日历"挑当前日子不发事件"同一口径。
            events.Clear();
            Assert.True(content.SelectItem(FontFamilyCatalog.IndexOf("Segoe UI")));
            Assert.Empty(events);
        }

        [Fact]
        public void 校验闸门兜住_挑带逗号的族名不会把字段拆错位()
        {
            // 族名清单里理论上可能出现带逗号的名字：三段校验必须拒掉它，
            // 而不是让 SplitComma 把 "Foo, Bar, 12, Regular" 拆成四段。
            using TestScene scene = NewScene(out FontEditor editor);
            Assert.True(editor.OpenPopup());

            IPopupContent content = scene.Handler.Popups.Content!;
            string? failure = null;
            editor.ValidationFailed += message => failure = message;

            // 直塞一个带逗号的"族名"（绕过清单，模拟手打提交路径）。
            editor.BeginEdit();
            editor.SetFieldText(0, "Foo, Bar");
            editor.CommitEdit();

            Assert.NotNull(failure);
            Assert.Equal("Arial", editor.GetFieldText(0));
        }
    }
}
