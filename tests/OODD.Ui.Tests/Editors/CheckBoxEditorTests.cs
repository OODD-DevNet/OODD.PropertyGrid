// 复选编辑器的验收：两态循环、三态循环、空格切换。
//
// 三态那条的负对照是"两态编辑器没有第三档"：
// 三态能走到 null，两态走不到，差别才显形。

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
    /// <summary>复选编辑器的验收用例。</summary>
    public class CheckBoxEditorTests
    {
        private static TestScene NewScene(CheckBoxEditor box)
        {
            TestScene scene = new TestScene(new LegTestHost());
            scene.Stack.AddAt(box, new SKRect(0f, 0f, 24f, 16f));
            scene.Layout();
            scene.Root.SetFocus(box);
            return scene;
        }

        [Fact]
        public void TwoState_CyclesFalseTrueFalse()
        {
            CheckBoxEditor box = new CheckBoxEditor(false, false);
            using TestScene scene = NewScene(box);
            List<bool?> events = new List<bool?>();
            box.ValueChanged += v => events.Add(v);

            scene.Handler.OnPointerDown(new PointerPoint(8f, 8f, 96f));
            Assert.Equal<bool?>(true, box.Value);
            Assert.Single(events);
            Assert.Equal<bool?>(true, events[0]);

            scene.Handler.OnPointerDown(new PointerPoint(8f, 8f, 96f));
            Assert.Equal<bool?>(false, box.Value);
            Assert.Equal(2, events.Count);
            Assert.Equal<bool?>(false, events[1]);
        }

        [Fact]
        public void TriState_CyclesFalseTrueNullFalse_AndTwoStateHasNoThirdStep()
        {
            CheckBoxEditor tri = new CheckBoxEditor(false, true);
            using TestScene scene = NewScene(tri);
            List<bool?> events = new List<bool?>();
            tri.ValueChanged += v => events.Add(v);

            scene.Handler.OnPointerDown(new PointerPoint(8f, 8f, 96f));
            Assert.Equal<bool?>(true, tri.Value);

            scene.Handler.OnPointerDown(new PointerPoint(8f, 8f, 96f));
            Assert.Null(tri.Value);                 // 第三档：不确定

            scene.Handler.OnPointerDown(new PointerPoint(8f, 8f, 96f));
            Assert.Equal<bool?>(false, tri.Value);
            Assert.Equal(3, events.Count);
            Assert.Null(events[1]);

            // 反证：两态编辑器走不到第三档
            CheckBoxEditor two = new CheckBoxEditor(false, false);
            using TestScene scene2 = NewScene(two);
            scene2.Handler.OnPointerDown(new PointerPoint(8f, 8f, 96f));
            scene2.Handler.OnPointerDown(new PointerPoint(8f, 8f, 96f));
            Assert.Equal<bool?>(false, two.Value);
            Assert.True(two.Value.HasValue, "两态编辑器走不到第三档");
        }

        [Fact]
        public void Space_Toggles_WhileOtherCharactersDoNothing()
        {
            CheckBoxEditor box = new CheckBoxEditor(false, false);
            using TestScene scene = NewScene(box);
            List<bool?> events = new List<bool?>();
            box.ValueChanged += v => events.Add(v);

            scene.Handler.OnTextInput(new TextInputEvent("a"));
            Assert.Equal<bool?>(false, box.Value);
            Assert.Empty(events);

            scene.Handler.OnTextInput(new TextInputEvent(" "));
            Assert.Equal<bool?>(true, box.Value);
            Assert.Single(events);
        }
    }
}
