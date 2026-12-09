// E 腿：三个编辑器的写回口径。
//
// 这份用例守的是三个编辑器源文件顶上那段注释里的口径：
//   TextEditor（src/OODD.Ui/Editors/TextEditor.cs）
//     1. 按键只改缓冲区，属性写回发生在 Enter 或失焦时；
//     2. 写回要过脏值闸门：缓冲区与上次提交值相同就不发事件；
//     3. 只读格位拒绝输入，缓冲区一个字符都不能变。
//   UiValueEditor（src/OODD.Ui/Editors/UiValueEditor.cs）
//     4. 失焦即提交：焦点离开时把未决编辑结掉。
//   CheckBoxEditor（src/OODD.Ui/Editors/CheckBoxEditor.cs）
//     5. 三态 false→true→null→false；两态 false→true→false。
//   DropdownEditor（src/OODD.Ui/Editors/DropdownEditor.cs）
//     6. 选中即整值替换，不是插入；
//     7. 取消不写：ESC 关闭时缓冲区一个字符都不动。
//
// 期望值全部现场量取：事件次数与缓冲区内容都在断言当下从编辑器上读。

using System.Collections.Generic;
using SkiaSharp;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Editors;
using OODD.Ui.Input;
using OODD.Ui.Layer;
using OODD.Ui.Tests.LegE;
using Xunit;

namespace OODD.Ui.Tests.Editors
{
    public sealed class UiEditorContractTests
    {
        private const float Dpi = 96f;

        // ---------- TextEditor ----------

        [Fact]
        public void TheTextEditor_OnlyWritesBackOnEnterOrFocusLoss()
        {
            using (TextEditor editor = new TextEditor("Label", "init"))
            {
                List<string> written = new List<string>();
                editor.ValueChanged += value => written.Add(value);

                // 按键只改缓冲区：写回一件都没发生。
                Assert.True(editor.OnTextInput("x"));
                Assert.Equal("initx", editor.Text);
                Assert.Empty(written);

                // 失焦即提交。
                editor.FocusOut();
                Assert.Equal(new[] { "initx" }, written);
            }
        }

        [Fact]
        public void TheTextEditor_HonoursTheDirtyValueGate()
        {
            using (TextEditor editor = new TextEditor("Label", "init"))
            {
                List<string> written = new List<string>();
                editor.ValueChanged += value => written.Add(value);

                // 改一次：真变化，发一条。
                editor.OnTextInput("x");
                editor.FocusOut();
                Assert.Single(written);

                // 改完再改回上次提交的值：一条都不许发——
                // 否则上层撤销栈会记一笔没发生过的改动。
                editor.OnTextInput("x");
                Assert.True(editor.OnKey(new KeyInfo(KeyAction.Backspace)));
                Assert.Equal("initx", editor.Text);
                editor.FocusOut();
                Assert.Single(written);

                // 再改成一个新值：这时才发第二条。
                editor.OnTextInput("y");
                string expected = editor.Text;
                editor.FocusOut();
                Assert.Equal(2, written.Count);
                Assert.Equal(expected, written[1]);
            }
        }

        [Fact]
        public void TheTextEditor_RejectsEveryEdit_WhenItIsReadOnly()
        {
            using (TextEditor editor = new TextEditor("Label", "init"))
            {
                List<string> written = new List<string>();
                editor.ValueChanged += value => written.Add(value);
                editor.IsReadOnly = true;

                Assert.False(editor.OnTextInput("x"));
                Assert.False(editor.OnKey(new KeyInfo(KeyAction.Backspace)));
                Assert.False(editor.OnKey(new KeyInfo(KeyAction.Delete)));
                Assert.False(editor.OnKey(new KeyInfo(UiEditKey.Action)));
                Assert.False(editor.OnComposition("ni", 0, 2));

                editor.BeginEdit();
                Assert.False(editor.IsEditing);

                // 缓冲区一个字符都没变。
                Assert.Equal("init", editor.Text);
                editor.FocusOut();
                Assert.Empty(written);
            }
        }

        [Fact]
        public void TheTextEditor_CommitsOnEnter_AndCancelsOnEscape()
        {
            using (TextEditor editor = new TextEditor("Label", "init"))
            {
                List<string> written = new List<string>();
                editor.ValueChanged += value => written.Add(value);

                editor.OnTextInput("x");
                Assert.True(editor.OnKey(new KeyInfo(KeyAction.Enter)));
                Assert.Equal(new[] { "initx" }, written);
                Assert.False(editor.IsEditing);

                // ESC：缓冲区回到上次提交值，不发写回。
                editor.OnTextInput("y");
                Assert.Equal("initxy", editor.Text);
                Assert.True(editor.OnKey(new KeyInfo(KeyAction.Escape)));
                Assert.Equal("initx", editor.Text);
                Assert.Single(written);
            }
        }

        [Fact]
        public void TheTextEditor_CommitsThePendingEdit_WhenTheFocusMovesAway()
        {
            using (LegEHost host = new LegEHost())
            using (UiRoot root = new UiRoot(host))
            using (TextEditor editor = new TextEditor("Label", "init"))
            {
                List<string> written = new List<string>();
                editor.ValueChanged += value => written.Add(value);

                root.SetFocus(editor);
                editor.OnTextInput("x");
                Assert.Empty(written);

                // 焦点挪走：未决编辑当场结掉。
                root.SetFocus(null);
                Assert.Equal(new[] { "initx" }, written);
            }
        }

        // ---------- CheckBoxEditor ----------

        [Fact]
        public void TheTriStateCheckbox_CyclesFalseTrueNull()
        {
            using (CheckBoxEditor editor = new CheckBoxEditor(false, true))
            {
                List<bool?> written = new List<bool?>();
                editor.ValueChanged += value => written.Add(value);

                Assert.True(editor.OnPointerDown(new PointerPoint(5f, 5f, Dpi)));
                Assert.Equal(true, editor.Value);

                Assert.True(editor.OnPointerDown(new PointerPoint(5f, 5f, Dpi)));
                Assert.False(editor.Value.HasValue, "三态的第三档必须是 null：实测 " + editor.Value);

                Assert.True(editor.OnPointerDown(new PointerPoint(5f, 5f, Dpi)));
                Assert.Equal(false, editor.Value);

                Assert.Equal(3, written.Count);
                Assert.Equal(true, written[0]);
                Assert.False(written[1].HasValue, "写回给宿主的第三档必须是 null");
                Assert.Equal(false, written[2]);
            }
        }

        [Fact]
        public void TheTwoStateCheckbox_CyclesFalseTrue()
        {
            using (CheckBoxEditor editor = new CheckBoxEditor(false, false))
            {
                List<bool?> written = new List<bool?>();
                editor.ValueChanged += value => written.Add(value);

                editor.OnPointerDown(new PointerPoint(5f, 5f, Dpi));
                Assert.Equal(true, editor.Value);

                editor.OnPointerDown(new PointerPoint(5f, 5f, Dpi));
                Assert.Equal(false, editor.Value);

                Assert.Equal(2, written.Count);
            }
        }

        [Fact]
        public void ADisabledCheckbox_DoesNotToggle()
        {
            using (CheckBoxEditor editor = new CheckBoxEditor(false, false))
            {
                List<bool?> written = new List<bool?>();
                editor.ValueChanged += value => written.Add(value);
                editor.IsEnabled = false;

                Assert.False(editor.OnPointerDown(new PointerPoint(5f, 5f, Dpi)));
                Assert.Equal(false, editor.Value);
                Assert.Empty(written);
            }
        }

        [Fact]
        public void TheSpaceCharacter_TogglesTheCheckbox()
        {
            using (CheckBoxEditor editor = new CheckBoxEditor(false, false))
            {
                // 归一化输入里没有独立的 Space 动作：空格是可打印字符，走文本输入那条路。
                Assert.False(editor.OnKey(new KeyInfo(KeyAction.None)));
                Assert.Equal(false, editor.Value);

                Assert.True(editor.OnTextInput(" "));
                Assert.Equal(true, editor.Value);

                // 不是空格就不动。
                Assert.False(editor.OnTextInput("a"));
                Assert.Equal(true, editor.Value);
            }
        }

        // ---------- DropdownEditor ----------

        [Fact]
        public void TheDropdown_KeepsItemsSelectedIndexAndValueConsistent()
        {
            using (DropdownEditor editor = new DropdownEditor(new[] { "a", "b", "c" }))
            {
                Assert.Equal(3, editor.Items.Count);
                Assert.Equal(-1, editor.SelectedIndex);

                // 外部写值：选中下标跟着值走。
                editor.Value = "b";
                Assert.Equal(1, editor.SelectedIndex);

                // 换候选项：选中下标重新按值算。
                editor.SetItems(new[] { "x", "b", "y" });
                Assert.Equal(1, editor.SelectedIndex);

                // 值不在候选里：没有选中。
                editor.Value = "zzz";
                Assert.Equal(-1, editor.SelectedIndex);
            }
        }

        [Fact]
        public void SelectingAnItem_ReplacesTheWholeValue()
        {
            using (LegEHost host = new LegEHost())
            using (UiRoot root = new UiRoot(host))
            using (DropdownEditor editor = new DropdownEditor(new[] { "alpha", "beta" }))
            {
                PopupLayerManager manager = new PopupLayerManager(root);
                editor.PopupService = manager;
                editor.OwnerCellIndex = 7;

                // 弹层矩形挂在本格下方（树坐标）。
                editor.Arrange(new SKRect(0f, 0f, 100f, 20f));
                editor.Value = "旧值";

                Assert.True(editor.OpenPopup());
                Assert.True(editor.IsPopupOpen);
                Assert.Equal(PopupMode.Heavy, manager.Mode);

                // 锚点与候选项随请求发给宿主。
                PopupRequest request = host.Popups.LastRequest!.Value;
                Assert.Equal(7, request.OwnerCellIndex);
                Assert.Equal(2, request.Items.Count);
                Assert.Equal(editor.Bounds.Bottom, request.LogicalRect.Top, 3);

                List<string> written = new List<string>();
                editor.ValueChanged += value => written.Add(value);

                // 点第一项：整值替换，不是追加。
                Assert.True(manager.SelectAt(new SKPoint(10f, editor.Bounds.Bottom + 5f)));
                Assert.Equal("alpha", editor.Value);
                Assert.Equal(0, editor.SelectedIndex);
                Assert.Equal(new[] { "alpha" }, written);
                Assert.False(manager.IsOpen);
            }
        }

        [Fact]
        public void SelectingTheValueThatIsAlreadyThere_RaisesNothing()
        {
            using (LegEHost host = new LegEHost())
            using (UiRoot root = new UiRoot(host))
            using (DropdownEditor editor = new DropdownEditor(new[] { "alpha", "beta" }))
            {
                PopupLayerManager manager = new PopupLayerManager(root);
                editor.PopupService = manager;
                editor.Arrange(new SKRect(0f, 0f, 100f, 20f));
                editor.Value = "alpha";

                List<string> written = new List<string>();
                editor.ValueChanged += value => written.Add(value);

                Assert.True(editor.OpenPopup());
                Assert.True(manager.SelectAt(new SKPoint(10f, editor.Bounds.Bottom + 5f)));
                Assert.Equal("alpha", editor.Value);
                Assert.Empty(written);
            }
        }

        [Fact]
        public void ClosingThePopup_ResetsTheEditorsOpenFlag()
        {
            // IsPopupOpen 曾经是个单向闩：开层时置位，四条关闭路径（点外面 / ESC / 滚轮 /
            // 选完收层）一条都不回头，于是它从"现在开着吗"退化成"曾经开过吗"。
            // 复位通道（IPopupDismissAware）由管理器在 Close 的最后一步发出，这里钉它真的到。
            using (LegEHost host = new LegEHost())
            using (UiRoot root = new UiRoot(host))
            using (DropdownEditor editor = new DropdownEditor(new[] { "alpha", "beta" }))
            {
                PopupLayerManager manager = new PopupLayerManager(root);
                editor.PopupService = manager;
                editor.Arrange(new SKRect(0f, 0f, 100f, 20f));

                Assert.True(editor.OpenPopup());
                Assert.True(editor.IsPopupOpen);

                manager.Close();
                Assert.False(manager.IsOpen);
                Assert.False(editor.IsPopupOpen);

                // 再开一次，状态必须能走回来（复位不是一次性的）。
                Assert.True(editor.OpenPopup());
                Assert.True(editor.IsPopupOpen);
            }
        }

        [Fact]
        public void SelectingAnItem_ClosesThePopupAndResetsTheFlag()
        {
            // 第二条关闭路径：选完收层。走的是 CloseAfterSelect，最终也汇进同一条通知。
            using (LegEHost host = new LegEHost())
            using (UiRoot root = new UiRoot(host))
            using (DropdownEditor editor = new DropdownEditor(new[] { "alpha", "beta" }))
            {
                PopupLayerManager manager = new PopupLayerManager(root);
                editor.PopupService = manager;
                editor.Arrange(new SKRect(0f, 0f, 100f, 20f));

                Assert.True(editor.OpenPopup());
                Assert.True(manager.SelectAt(new SKPoint(10f, editor.Bounds.Bottom + 5f)));
                Assert.False(editor.IsPopupOpen);
            }
        }

        [Fact]
        public void TheDropdown_RefusesToOpen_WithoutAServiceOrWithoutItems()
        {
            using (DropdownEditor editor = new DropdownEditor(new[] { "a" }))
            {
                // 没有弹层服务：打不开。
                Assert.False(editor.OpenPopup());
                Assert.False(editor.IsPopupOpen);
            }

            using (LegEHost host = new LegEHost())
            using (UiRoot root = new UiRoot(host))
            using (DropdownEditor editor = new DropdownEditor())
            {
                editor.PopupService = new PopupLayerManager(root);
                // 没有候选项：也打不开。
                Assert.False(editor.OpenPopup());
                Assert.False(editor.IsPopupOpen);
            }
        }
    }
}
