// E 腿：归一化输入里的"编辑键"契约。
//
// 这份用例守的是 src/OODD.Ui/Input/UiEditKey.cs 顶上那段注释里的口径：
//   1. 契约的 KeyAction 枚举里没有 F2（也没有 Space）——它只列了方向、编辑、导航那几类；
//   2. None 在归一化输入里不承担别的语义（它只是"没有动作"），所以内核用它承载"编辑键"；
//   3. 宿主若能直接识别 F2，更稳的做法是绕过归一化输入，直接调编辑器的 BeginEdit()；
//   4. OnKey 只放功能键与修饰键（docs/03-宿主探针契约.md 第 40 行）。
//
// 期望值全部现场量取：枚举成员从 Enum.GetNames 里读，修饰键状态从 KeyInfo 上读，
// 不写死记忆里的数字；枚举名（"F2"、"Space"）是契约本身的字面量，不是量出来的数。

using System;
using System.Collections.Generic;
using OODD.Ui;
using OODD.Ui.Editors;
using OODD.Ui.Input;
using OODD.Ui.Layer;
using Xunit;

namespace OODD.Ui.Tests.Input
{
    public sealed class UiEditKeyTests
    {
        [Fact]
        public void KeyAction_HasNeitherF2_NorSpace()
        {
            List<string> names = new List<string>(Enum.GetNames(typeof(KeyAction)));

            Assert.DoesNotContain("F2", names);
            Assert.DoesNotContain("Space", names);
        }

        [Fact]
        public void EveryKeyActionName_IsUsedByExactlyOneValue()
        {
            List<string> names = new List<string>(Enum.GetNames(typeof(KeyAction)));
            List<int> values = new List<int>();
            foreach (KeyAction action in Enum.GetValues(typeof(KeyAction)))
            {
                values.Add((int)action);
            }

            // 名字不重名、值不重复：两个动作不能共用一个 KeyAction，
            // 否则"按了哪个键"这件事在宿主页面上就说不清了。
            Assert.Equal(names.Count, new HashSet<string>(names).Count);
            Assert.Equal(values.Count, new HashSet<int>(values).Count);
        }

        [Fact]
        public void EditKey_IsTheNoneAction_AndSharesItsValueWithNobodyElse()
        {
            // 口径 2：None 只表示"没有动作"，内核用它承载"编辑键"。
            Assert.Equal(KeyAction.None, UiEditKey.Action);
            Assert.Equal("None", UiEditKey.Action.ToString());

            // 编辑键不能与任何一个别的动作同值——否则"编辑键"会与方向键/导航键混在一起。
            int editValue = (int)UiEditKey.Action;
            int sharing = 0;
            foreach (KeyAction action in Enum.GetValues(typeof(KeyAction)))
            {
                if ((int)action == editValue && action != UiEditKey.Action) sharing++;
            }
            Assert.Equal(0, sharing);
        }

        [Fact]
        public void KeyInfo_CarriesTheActionAndTheThreeModifiers()
        {
            KeyInfo plain = new KeyInfo(KeyAction.Tab);
            Assert.Equal(KeyAction.Tab, plain.Action);
            Assert.False(plain.Shift);
            Assert.False(plain.Control);
            Assert.False(plain.Alt);

            KeyInfo shifted = new KeyInfo(KeyAction.Tab, shift: true, control: true, alt: true);
            Assert.Equal(KeyAction.Tab, shifted.Action);
            Assert.True(shifted.Shift);
            Assert.True(shifted.Control);
            Assert.True(shifted.Alt);
        }

        [Fact]
        public void UiModifiers_FromKey_IsAFaithfulCopyOfTheKeyFlags()
        {
            KeyInfo key = new KeyInfo(KeyAction.Left, shift: true);
            UiModifiers mods = UiModifiers.FromKey(key);

            Assert.True(mods.Shift);
            Assert.False(mods.Control);
            Assert.False(mods.Alt);
            Assert.False(mods.None);

            UiModifiers none = UiModifiers.FromKey(new KeyInfo(KeyAction.Left));
            Assert.True(none.None);
        }

        [Fact]
        public void TextEditor_AcceptsTheEditKey_AndAlsoAcceptsBeginEdit()
        {
            using (TextEditor editor = new TextEditor("Label", ""))
            {
                // 口径 3 的两条路都必须通向同一个状态：走归一化输入的编辑键，
                // 或者宿主直接调 BeginEdit()。
                bool consumed = editor.OnKey(new KeyInfo(UiEditKey.Action));
                Assert.True(consumed);
                Assert.True(editor.IsEditing);

                TextEditor other = new TextEditor("Label", "");
                other.BeginEdit();
                Assert.True(other.IsEditing);
                other.Dispose();
            }
        }

        [Fact]
        public void DropdownEditor_TreatsTheEditKeyAsOpenPopup()
        {
            RecordingPopupService service = new RecordingPopupService();
            using (DropdownEditor editor = new DropdownEditor(new[] { "a", "b" }))
            {
                editor.PopupService = service;

                // 下拉把编辑键当成"打开下拉"：消费了它，并把弹层请求发了出去。
                bool consumed = editor.OnKey(new KeyInfo(UiEditKey.Action));
                Assert.True(consumed);
                Assert.True(editor.IsPopupOpen);
                Assert.NotNull(service.LastContent);
            }
        }

        /// <summary>记录一次弹层请求的替身。</summary>
        private sealed class RecordingPopupService : IPopupService
        {
            /// <summary>最近一次交给本服务的弹层内容。</summary>
            public IPopupContent? LastContent { get; private set; }

            /// <inheritdoc />
            public bool IsOpen { get; private set; }

            /// <inheritdoc />
            public bool Show(IPopupContent content)
            {
                LastContent = content;
                IsOpen = true;
                return true;
            }

            /// <inheritdoc />
            public void Close()
            {
                IsOpen = false;
            }
        }

        [Fact]
        public void CheckBoxEditor_IgnoresEveryKeyAction_AndTakesTheSpaceAsText()
        {
            using (CheckBoxEditor editor = new CheckBoxEditor(false, false))
            {
                foreach (KeyAction action in Enum.GetValues(typeof(KeyAction)))
                {
                    if (action == UiEditKey.Action) continue;
                    Assert.False(editor.OnKey(new KeyInfo(action)));
                }
                Assert.Equal(false, editor.Value);

                // 归一化输入里没有 Space 动作：空格是可打印字符，走文本输入那条路。
                Assert.True(editor.OnTextInput(" "));
                Assert.Equal(true, editor.Value);
            }
        }
    }
}
