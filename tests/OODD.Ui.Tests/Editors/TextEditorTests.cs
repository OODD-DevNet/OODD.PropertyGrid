// 文本编辑器的验收：脏值闸门、提交时机、只读拒绝。
//
// 闸门那条必须正反对照成对：改了再改回原值，一条事件都不许发——
// 只测"改了会发"看不出闸门在不在。

using System;
using System.Collections.Generic;
using SkiaSharp;
using Xunit;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Input;
using OODD.Ui.Editors;
using OODD.Ui.Tests.Input;

namespace OODD.Ui.Tests.Editors
{
    /// <summary>文本编辑器的验收用例。</summary>
    public class TextEditorTests
    {
        private static TestScene NewScene(out TextEditor editor)
        {
            TestScene scene = new TestScene(new LegTestHost());
            editor = new TextEditor("Name", "abc");
            scene.Stack.AddAt(editor, new SKRect(0f, 0f, 120f, 20f));
            scene.Layout();
            scene.Root.SetFocus(editor);
            return scene;
        }

        [Fact]
        public void DirtyGate_FiresOnRealChange_StaysSilentWhenValueReturnsToCommitted()
        {
            using TestScene scene = NewScene(out TextEditor editor);
            List<string> events = new List<string>();
            editor.ValueChanged += v => events.Add(v);

            scene.Handler.OnTextInput(new TextInputEvent("d"));
            Assert.Equal("abcd", editor.Text);
            Assert.Empty(events);        // 还没提交：一个写回都不该有

            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Enter));
            Assert.Single(events);
            Assert.Equal("abcd", events[0]);

            // 改回上次提交过的值 → 闸门必须沉默
            scene.Handler.OnTextInput(new TextInputEvent("e"));
            Assert.Equal("abcde", editor.Text);
            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Backspace));
            Assert.Equal("abcd", editor.Text);
            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Enter));
            Assert.Single(events);
            Assert.Equal("abcd", editor.Text);
        }

        [Fact]
        public void FocusLoss_CommitsThePendingValue()
        {
            using TestScene scene = NewScene(out TextEditor editor);
            List<string> events = new List<string>();
            editor.ValueChanged += v => events.Add(v);

            scene.Handler.OnTextInput(new TextInputEvent("d"));
            Assert.Empty(events);        // 正对照：没失焦之前不写回

            scene.Root.SetFocus(null);
            Assert.Single(events);
            Assert.Equal("abcd", events[0]);
        }

        [Fact]
        public void Enter_Commits_WhileEscape_Cancels()
        {
            using TestScene scene = NewScene(out TextEditor editor);
            List<string> events = new List<string>();
            editor.ValueChanged += v => events.Add(v);

            scene.Handler.OnTextInput(new TextInputEvent("d"));
            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Escape));
            Assert.Equal("abc", editor.Text);     // 取消：缓冲区回到上次提交值
            Assert.Empty(events);

            // 正对照：同样的输入走 Enter 就真的写回了
            scene.Handler.OnTextInput(new TextInputEvent("d"));
            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Enter));
            Assert.Equal("abcd", editor.Text);
            Assert.Single(events);
            Assert.Equal("abcd", events[0]);
        }

        [Fact]
        public void ReadOnly_RejectsInput_AndUnlockingRestoresIt()
        {
            using TestScene scene = NewScene(out TextEditor editor);
            List<string> events = new List<string>();
            editor.ValueChanged += v => events.Add(v);

            editor.IsReadOnly = true;
            scene.Handler.OnTextInput(new TextInputEvent("d"));
            Assert.Equal("abc", editor.Text);
            Assert.False(editor.IsEditing);

            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Enter));
            Assert.Empty(events);

            // 反证：同一个编辑器解除只读后，同样的输入进得去
            editor.IsReadOnly = false;
            scene.Handler.OnTextInput(new TextInputEvent("d"));
            Assert.Equal("abcd", editor.Text);
        }

        [Fact]
        public void Composition_IsPreviewedFirst_AndLandsInTheBufferOnCompletion()
        {
            using TestScene scene = NewScene(out TextEditor editor);
            List<string> events = new List<string>();
            editor.ValueChanged += v => events.Add(v);

            scene.Handler.OnComposition(new TextCompositionEvent("ni", 0, 2));
            Assert.Equal("ni", editor.Cell.Composing);      // 组合区只在显示层
            Assert.Equal("abc", editor.Text);                // 还没进缓冲区
            Assert.Empty(events);

            scene.Handler.OnCompositionCompleted("你");
            Assert.Equal("abc你", editor.Text);
            Assert.Equal(string.Empty, editor.Cell.Composing);
            Assert.Empty(events);                            // 仍未写回，得等提交
        }

        [Fact]
        public void Keys_ChangeOnlyTheBuffer_NoWriteBackUntilCommit()
        {
            using TestScene scene = NewScene(out TextEditor editor);
            List<string> events = new List<string>();
            editor.ValueChanged += v => events.Add(v);

            scene.Handler.OnTextInput(new TextInputEvent("de"));
            Assert.Equal("abcde", editor.Text);
            Assert.Equal(5, editor.Cell.CaretIndex);

            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Left));
            Assert.Equal(4, editor.Cell.CaretIndex);

            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Home));
            Assert.Equal(0, editor.Cell.CaretIndex);

            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.End));
            Assert.Equal(5, editor.Cell.CaretIndex);

            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Backspace));
            Assert.Equal("abcd", editor.Text);

            Assert.Empty(events);        // 一路按键，一个写回都没有
        }
    }
}
