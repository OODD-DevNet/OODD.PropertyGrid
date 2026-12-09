// flags（位组合）枚举编辑器的验收。
//
// 这组用例针对的是交接文档 5.1 里标着"❌ 行为错误"的那一条：
// 原先用普通下拉处理所有枚举，而下拉的语义是**整值替换**——
// 在 flags 上等于"勾一个位把别的位全抹掉"。
//
// 每条机制都配了负对照：
//   · 位运算 → 对照"整值替换"的下拉编辑器（同样点一次，行为完全不同）；
//   · 弹层保持打开 → 对照"点外面就收"的关闭路径；
//   · 脏值闸门 → 对照"值没变也发事件"的写法。
//
// 一条容易踩的坑：候选成员的下标按 **Enum.GetNames 的顺序**（按位值升序），
// 不是按声明顺序。组合成员（ReadWrite = 3）排在 Execute（4）**前面**。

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
    /// <summary>flags 编辑器的验收用例。</summary>
    public class FlagsEnumEditorTests
    {
        /// <summary>被测的位组合枚举（带一个组合成员）。</summary>
        [Flags]
        public enum Access
        {
            /// <summary>无。</summary>
            None = 0,

            /// <summary>读。</summary>
            Read = 1,

            /// <summary>写。</summary>
            Write = 2,

            /// <summary>读写（组合成员）。</summary>
            ReadWrite = Read | Write,

            /// <summary>执行。</summary>
            Execute = 4,
        }

        /// <summary>被测的位组合枚举（没有组合成员）。</summary>
        [Flags]
        public enum PlainAccess
        {
            /// <summary>无。</summary>
            None = 0,

            /// <summary>读。</summary>
            Read = 1,

            /// <summary>写。</summary>
            Write = 2,

            /// <summary>执行。</summary>
            Execute = 4,
        }

        // Enum.GetNames 按位值升序：None(0) Read(1) Write(2) ReadWrite(3) Execute(4)。
        private const int NoneIndex = 0;
        private const int ReadIndex = 1;
        private const int WriteIndex = 2;
        private const int ReadWriteIndex = 3;
        private const int ExecuteIndex = 4;

        /// <summary>弹层里第 index 项中心的 y（编辑区高 20，弹层挂在它下面）。</summary>
        private static float ItemY(int index)
        {
            return 20f + index * 20f + 10f;
        }

        private static TestScene NewScene(out FlagsEnumEditor editor, Access initial)
        {
            TestScene scene = new TestScene(new LegTestHost());
            editor = new FlagsEnumEditor(typeof(Access));
            editor.ShowValue(initial, initial.ToString());
            scene.Stack.AddAt(editor, new SKRect(0f, 0f, 160f, 20f));
            scene.Layout();
            editor.PopupService = scene.Handler.Popups;
            return scene;
        }

        [Fact]
        public void ClosingPopup_ResetsTheOpenFlag()
        {
            // 与下拉同一件事的另一半：复位通道通知的是"内容背后的编辑器"，
            // flags 的内容类也认得它，否则这条腿的勾选弹层照样留着一个会撒谎的属性。
            using TestScene scene = NewScene(out FlagsEnumEditor editor, Access.Read);
            Assert.True(editor.OpenPopup());
            Assert.True(editor.IsPopupOpen);

            scene.Handler.Popups.Close();
            Assert.False(editor.IsPopupOpen);
        }

        [Fact]
        public void TogglingOneBit_KeepsTheOtherBits()
        {
            using TestScene scene = NewScene(out FlagsEnumEditor editor, Access.Read | Access.Execute);
            List<object?> events = new List<object?>();
            editor.ValueChanged += v => events.Add(v);

            // 勾上"写"：位 2。
            Assert.True(editor.Toggle(WriteIndex));

            // 正对照：新的一位加上去了。
            Assert.Equal(Access.Read | Access.Write | Access.Execute, editor.EnumValue);

            // 负对照：原来那两位**一个都没少**。
            // 整值替换的写法在这里会把值换成只有 Write，这一行必 FAIL。
            Assert.True(editor.IsChecked(ReadIndex));
            Assert.True(editor.IsChecked(ExecuteIndex));
            Assert.True(editor.IsChecked(WriteIndex));
            Assert.Single(events);
        }

        [Fact]
        public void UncheckingOneBit_RemovesOnlyThatBit()
        {
            using TestScene scene = NewScene(out FlagsEnumEditor editor, Access.Read | Access.Write | Access.Execute);

            Assert.True(editor.Toggle(WriteIndex));   // 取消"写"

            // 负对照：清零的写法会让 Read 与 Execute 一起没掉，这两行必 FAIL。
            Assert.True(editor.IsChecked(ReadIndex));
            Assert.True(editor.IsChecked(ExecuteIndex));
            Assert.False(editor.IsChecked(WriteIndex));
            Assert.Equal(Access.Read | Access.Execute, editor.EnumValue);
        }

        [Fact]
        public void UncheckingEverything_EqualsZero()
        {
            using TestScene scene = NewScene(out FlagsEnumEditor editor, Access.Read | Access.Write);

            Assert.True(editor.Toggle(ReadIndex));
            Assert.True(editor.Toggle(WriteIndex));

            Assert.Equal((long)Access.None, editor.Bits);
            Assert.Equal(0L, editor.Bits);
            Assert.Equal("0", editor.DisplayText);
            Assert.False(editor.IsChecked(ReadIndex));
            Assert.False(editor.IsChecked(WriteIndex));
        }

        [Fact]
        public void CompositeMember_SetsAllItsBits_ThenClearsThemAll()
        {
            using TestScene scene = NewScene(out FlagsEnumEditor editor, Access.None);

            // "ReadWrite" 是组合成员（Read | Write）：勾它要把它的每一位都置上。
            Assert.True(editor.Toggle(ReadWriteIndex));
            Assert.Equal(Access.Read | Access.Write, editor.EnumValue);
            Assert.True(editor.IsChecked(ReadIndex));
            Assert.True(editor.IsChecked(WriteIndex));

            // 已经全齐再勾一次：整体清掉，而不是只清掉一半。
            Assert.True(editor.Toggle(ReadWriteIndex));
            Assert.Equal((long)Access.None, editor.Bits);
        }

        [Fact]
        public void DisplayText_ListsTheCombinedNames_InAscendingOrder()
        {
            using TestScene scene = NewScene(out FlagsEnumEditor editor, Access.None);

            var plain = new FlagsEnumEditor(typeof(PlainAccess));
            plain.ShowValue(PlainAccess.Read | PlainAccess.Write, "Read, Write");

            // 组合值不是任何已定义的成员名：Enum.GetName 对它返回 null，
            // 原来的实现落成空串——那一格看上去什么都没有。
            Assert.Equal("Read, Write", plain.DisplayText);
            Assert.NotEqual(string.Empty, plain.DisplayText);

            // 顺序按位值升序，与 .NET 的 flags 口径一致（不是 "Write, Read"）。
            Assert.Equal("Read, Write", plain.DisplayText);
        }

        [Fact]
        public void DisplayText_MatchesTheDotNetFlagsSpelling()
        {
            using TestScene scene = NewScene(out FlagsEnumEditor editor, Access.None);

            // 枚举里定义了组合成员 ReadWrite = 3 时，.NET 自己也是显示 "ReadWrite"。
            // 内核与模型层（PropertyValueConverter.Format 走 IFormattable）必须同口径，
            // 否则复制出来的文本与格子里的显示对不上。
            var withComposite = new FlagsEnumEditor(typeof(Access));
            withComposite.ShowValue(Access.Read | Access.Write, "ReadWrite");

            Assert.Equal(Access.Read | Access.Write, withComposite.EnumValue);
            Assert.Equal("ReadWrite", withComposite.DisplayText);
            Assert.Equal(((Access)(Access.Read | Access.Write)).ToString(), withComposite.DisplayText);
        }

        [Fact]
        public void TogglingWithoutChangingTheValue_RaisesNothing()
        {
            using TestScene scene = NewScene(out FlagsEnumEditor editor, Access.None);
            List<object?> events = new List<object?>();
            editor.ValueChanged += v => events.Add(v);

            // "None" 的位值是 0：勾它不会改变值。
            Assert.False(editor.Toggle(NoneIndex));
            Assert.Empty(events);

            // 反证：勾一个真成员是会发事件的——上面的沉默不是事件机制坏了。
            Assert.True(editor.Toggle(ReadIndex));
            Assert.Single(events);
        }

        [Fact]
        public void Popup_ShowsCheckMarks_AndUpdatesThemInPlace()
        {
            using TestScene scene = NewScene(out FlagsEnumEditor editor, Access.Read);

            Assert.True(editor.OpenPopup());
            Assert.True(scene.Handler.Popups.IsOpen);

            IPopupContent? content = scene.Handler.Popups.Content;
            Assert.NotNull(content);
            Assert.Equal(5, content!.Items.Count);   // None / Read / Write / ReadWrite / Execute

            // 勾选标记是纯文本前缀：重量层由宿主按 Items 自己画，
            // 前缀在文本里，七条腿一个字都不用改就能画出勾选标记。
            Assert.Contains("[x] Read", editor.Items);
            Assert.Contains("[ ] Write", editor.Items);

            // 候选文本是**活列表**：勾选之后原地更新，不必重新开一次弹层。
            Assert.True(editor.Toggle(WriteIndex));
            Assert.Contains("[x] Write", editor.Items);
            Assert.Contains("[ ] Execute", editor.Items);
        }

        [Fact]
        public void ClickingAnItemInThePopup_TogglesIt_AndKeepsThePopupOpen()
        {
            using TestScene scene = NewScene(out FlagsEnumEditor editor, Access.Read | Access.Execute);

            Assert.True(editor.OpenPopup());

            // 点第 2 项（Write）。
            scene.Handler.OnPointerDown(new PointerPoint(20f, ItemY(WriteIndex), 96f));

            Assert.Equal(Access.Read | Access.Write | Access.Execute, editor.EnumValue);

            // 勾完一位弹层还开着：用户还要接着勾下一位。
            Assert.True(scene.Handler.Popups.IsOpen);

            // 负对照：点外面（关闭路径）必须收掉——否则弹层关不掉，
            // 下一次点击还会被它吃掉。
            scene.Handler.OnPointerDown(new PointerPoint(20f, 400f, 96f));
            Assert.False(scene.Handler.Popups.IsOpen);
        }

        [Fact]
        public void CloseAfterSelect_KeepsCheckListsOpen_ButClosesNormalDropdowns()
        {
            using TestScene scene = NewScene(out FlagsEnumEditor editor, Access.Read);
            Assert.True(editor.OpenPopup());
            Assert.False(scene.Handler.Popups.CloseAfterSelect());
            Assert.True(scene.Handler.Popups.IsOpen);

            // 负对照：普通下拉选完就收。
            var dropdown = new DropdownEditor(new[] { "Alpha", "Beta" });
            scene.Stack.AddAt(dropdown, new SKRect(0f, 200f, 120f, 220f));
            scene.Layout();
            dropdown.PopupService = scene.Handler.Popups;
            Assert.True(dropdown.OpenPopup());
            Assert.True(scene.Handler.Popups.CloseAfterSelect());
            Assert.False(scene.Handler.Popups.IsOpen);
        }

        [Fact]
        public void ContentChanged_FiresOnToggle_SoHostsCanRepaintThePopup()
        {
            using TestScene scene = NewScene(out FlagsEnumEditor editor, Access.None);
            int changes = 0;
            scene.Handler.Popups.ContentChanged += () => changes++;

            Assert.True(editor.OpenPopup());
            Assert.Equal(0, changes);

            Assert.True(editor.Toggle(ReadIndex));
            Assert.Equal(1, changes);

            // 负对照：弹层收掉之后不再报——订阅已经解绑了。
            scene.Handler.Popups.Close();
            Assert.True(editor.Toggle(WriteIndex));
            Assert.Equal(1, changes);
        }

        [Fact]
        public void NormalDropdown_ReplacesTheWholeValue_WhileFlagsTogglesBits()
        {
            using TestScene scene = NewScene(out FlagsEnumEditor editor, Access.Read | Access.Write);
            var dropdown = new DropdownEditor(new[] { "Read", "Write", "Execute" });
            scene.Stack.AddAt(dropdown, new SKRect(0f, 200f, 120f, 220f));
            scene.Layout();
            dropdown.PopupService = scene.Handler.Popups;
            dropdown.Value = "Read";

            Assert.True(dropdown.OpenPopup());
            // 弹层挂在 (0,200) 那一格下面：内容矩形 (0,220,120,280)，项高 20。
            // 点第 2 项（Execute）：下拉是整值替换。
            scene.Handler.OnPointerDown(new PointerPoint(20f, 270f, 96f));
            Assert.Equal("Execute", dropdown.Value);

            // 负对照：同一条路上 flags 走的是位运算——另一项还在。
            Assert.Equal(Access.Read | Access.Write, editor.EnumValue);
        }
    }
}
