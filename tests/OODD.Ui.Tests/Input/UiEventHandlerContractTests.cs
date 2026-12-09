// E 腿：控件树的事件入口。
//
// 这份用例守的是 src/OODD.Ui/Input/UiEventHandler.cs 顶上那段注释里的口径：
//   1. 指针按下：先关弹层（点外面），再命中、给焦点、派发；
//   2. 点在空白处：清焦点，顺带触发上一个编辑器的失焦提交；
//   3. 点外面：关掉弹层并吃掉这一次点击（这一次点击只用于收弹层）；
//   4. 滚轮：从命中的控件向上找能消费的；越界与到头都不消费，交给父级或宿主；
//   5. 按键按下：焦点控件先拿机会，没消费才走焦点管理。
//
// 为什么另起一个文件而不是并进 UiEventHandlerTests：
// 别的腿正在同一批目录里写测试，那个文件是它们的；本腿不碰别人的文件，
// 于是把本腿要守的契约单独放一份，装置也自带（见 LegEFixtures.cs）。

using System.Collections.Generic;
using SkiaSharp;
using OODD.Ui;
using OODD.Ui.Controls;
using OODD.Ui.Core;
using OODD.Ui.Editors;
using OODD.Ui.Input;
using OODD.Ui.Layer;
using OODD.Ui.Tests.LegE;
using Xunit;

namespace OODD.Ui.Tests.Input
{
    public sealed class UiEventHandlerContractTests
    {
        private const float Dpi = 96f;

        /// <summary>造一个根对象，并把一块场景摆进去。场景内的控件由调用方加完后再 Layout。</summary>
        private static UiRoot BuildRoot(LegEHost host, LegEStack scene)
        {
            UiRoot root = new UiRoot(host);
            root.Root.AutoStack = false;
            root.Root.Add(scene);
            return root;
        }

        /// <summary>排一次布局：控件加完之后必须排一次，否则 Bounds 是空的、命中不到。</summary>
        private static void Layout(UiRoot root)
        {
            root.Root.Arrange(new SKRect(0f, 0f, 200f, 200f));
        }

        [Fact]
        public void PointerDownOnEmptySpace_ClearsTheFocus_AndCommitsThePreviousEditor()
        {
            using (LegEHost host = new LegEHost())
            using (TextEditor editor = new TextEditor("Label", ""))
            using (UiRoot root = BuildRoot(host, new LegEStack()))
            {
                LegEStack scene = (LegEStack)root.Root.Items[0];
                scene.AddAt(editor, new SKRect(0f, 0f, 100f, 20f));
                Layout(root);

                UiEventHandler handler = new UiEventHandler(root);
                List<string> committed = new List<string>();
                editor.ValueChanged += value => committed.Add(value);

                // 先点中编辑器：焦点落在它身上，编辑态打开。
                handler.OnPointerDown(new PointerPoint(10f, 10f, Dpi));
                Assert.Same(editor, root.FocusedWidget);
                Assert.True(editor.IsEditing);

                // 输入一个字符，只进缓冲区。
                handler.OnTextInput(new TextInputEvent("x"));
                Assert.Equal("x", editor.Text);
                Assert.Empty(committed);

                // 点空白处：清焦点，并顺带触发上一个编辑器的失焦提交。
                handler.OnPointerDown(new PointerPoint(150f, 150f, Dpi));
                Assert.Null(root.FocusedWidget);
                Assert.Equal(new[] { "x" }, committed);
            }
        }

        [Fact]
        public void PointerDownOutsideAnOpenPopup_ClosesIt_AndEatsTheClick()
        {
            using (LegEHost host = new LegEHost())
            using (UiRoot root = BuildRoot(host, new LegEStack()))
            {
                LegEStack scene = (LegEStack)root.Root.Items[0];
                PointerProbe probe = new PointerProbe();
                scene.AddAt(probe, new SKRect(0f, 0f, 100f, 40f));
                Layout(root);

                UiEventHandler handler = new UiEventHandler(root);
                FakePopupContent content = new FakePopupContent(new SKRect(120f, 10f, 190f, 70f), 3, 20f);
                Assert.True(handler.Popups.Show(content));
                Assert.True(handler.Popups.IsOpen);

                // 点在弹层外面：弹层关掉，这一次点击被吃掉——下面的控件收不到。
                handler.OnPointerDown(new PointerPoint(10f, 10f, Dpi));
                Assert.False(handler.Popups.IsOpen);
                Assert.Equal(0, probe.PointerDownCount);
                Assert.Null(root.FocusedWidget);
            }
        }

        [Fact]
        public void PointerDownInsideAnOpenPopup_SelectsTheItem_AndClosesIt()
        {
            using (LegEHost host = new LegEHost())
            using (UiRoot root = BuildRoot(host, new LegEStack()))
            {
                UiEventHandler handler = new UiEventHandler(root);
                FakePopupContent content = new FakePopupContent(new SKRect(100f, 0f, 160f, 60f), 3, 20f);
                Assert.True(handler.Popups.Show(content));

                // 点第二项：下标按 y 偏移算出来。
                handler.OnPointerDown(new PointerPoint(120f, 35f, Dpi));
                Assert.Equal(1, content.SelectedIndex);
                Assert.False(handler.Popups.IsOpen);
            }
        }

        [Fact]
        public void EscapeClosesThePopup_AndTheWheelClosesItToo()
        {
            using (LegEHost host = new LegEHost())
            using (UiRoot root = BuildRoot(host, new LegEStack()))
            {
                UiEventHandler handler = new UiEventHandler(root);

                // 三条关闭路径之一：Esc。
                Assert.True(handler.Popups.Show(new FakePopupContent(new SKRect(0f, 0f, 60f, 60f), 3, 20f)));
                Assert.True(handler.Popups.IsOpen);
                handler.OnKeyDown(new KeyInfo(KeyAction.Escape));
                Assert.False(handler.Popups.IsOpen);

                // 三条关闭路径之二：滚轮。
                Assert.True(handler.Popups.Show(new FakePopupContent(new SKRect(0f, 0f, 60f, 60f), 3, 20f)));
                Assert.True(handler.Popups.IsOpen);
                handler.OnPointerWheel(new PointerPoint(10f, 10f, Dpi), 120f);
                Assert.False(handler.Popups.IsOpen);
                // 滚轮关弹层时内核自己消化了这一下。
                Assert.True(handler.LastWheelConsumed);
            }
        }

        [Fact]
        public void TheWheelAtTheLimit_IsNotConsumed_SoTheParentCanScroll()
        {
            using (LegEHost host = new LegEHost())
            using (UiRoot root = BuildRoot(host, new LegEStack()))
            {
                LegEStack scene = (LegEStack)root.Root.Items[0];
                UiViewport viewport = new UiViewport { ContentHeight = 200f, RowHeight = 20f, WheelLines = 1f };
                scene.AddAt(viewport, new SKRect(0f, 0f, 100f, 100f));
                Layout(root);

                UiEventHandler handler = new UiEventHandler(root);

                // 到底：滚轮不消费，交给父级或宿主。
                viewport.ScrollOffset = viewport.MaxScroll;
                Assert.True(viewport.MaxScroll > 0f);
                handler.OnPointerWheel(new PointerPoint(50f, 50f, Dpi), -120f);
                Assert.False(handler.LastWheelConsumed);
                Assert.Equal(viewport.MaxScroll, viewport.ScrollOffset, 3);

                // 到顶：同样不消费。
                viewport.ScrollOffset = 0f;
                handler.OnPointerWheel(new PointerPoint(50f, 50f, Dpi), 120f);
                Assert.False(handler.LastWheelConsumed);
                Assert.Equal(0f, viewport.ScrollOffset, 3);

                // 中间：消费，偏移按 行高 × 每格行数 走。
                viewport.ScrollOffset = viewport.MaxScroll / 2f;
                float before = viewport.ScrollOffset;
                handler.OnPointerWheel(new PointerPoint(50f, 50f, Dpi), 120f);
                Assert.True(handler.LastWheelConsumed);
                Assert.Equal(before - viewport.RowHeight * viewport.WheelLines, viewport.ScrollOffset, 3);
            }
        }

        [Fact]
        public void TheFocusedWidgetGetsTheFirstChanceAtKeys_FocusMovesOnlyWhenTheKeyIsNotConsumed()
        {
            using (LegEHost host = new LegEHost())
            using (UiRoot root = BuildRoot(host, new LegEStack()))
            {
                LegEStack scene = (LegEStack)root.Root.Items[0];
                KeyProbe first = new KeyProbe { Id = "first" };
                KeyProbe second = new KeyProbe { Id = "second" };
                scene.AddAt(first, new SKRect(0f, 0f, 50f, 20f));
                scene.AddAt(second, new SKRect(0f, 20f, 50f, 40f));
                Layout(root);

                UiEventHandler handler = new UiEventHandler(root);
                root.SetFocus(first);

                // 焦点控件消费了 Tab：焦点不动。
                first.Consume = true;
                handler.OnKeyDown(new KeyInfo(KeyAction.Tab));
                Assert.Same(first, root.FocusedWidget);
                Assert.Equal(1, first.KeyCount);
                Assert.Equal(0, second.KeyCount);

                // 焦点控件没消费：焦点按焦序往后走。
                first.Consume = false;
                handler.OnKeyDown(new KeyInfo(KeyAction.Tab));
                Assert.Same(second, root.FocusedWidget);
                Assert.Equal(2, first.KeyCount);
            }
        }

        [Fact]
        public void HitTest_FindsTheDeepestWidget_AndSkipsInvisibleOrDisabledOnes()
        {
            using (LegEHost host = new LegEHost())
            using (UiRoot root = BuildRoot(host, new LegEStack()))
            {
                LegEStack scene = (LegEStack)root.Root.Items[0];
                LegEWidget outer = new LegEWidget { Id = "outer" };
                LegEWidget inner = new LegEWidget { Id = "inner" };
                LegEStack group = new LegEStack();
                group.AddAt(inner, new SKRect(10f, 10f, 40f, 40f));
                scene.AddAt(outer, new SKRect(0f, 0f, 100f, 100f));
                scene.AddAt(group, new SKRect(5f, 5f, 60f, 60f));
                Layout(root);

                UiEventHandler handler = new UiEventHandler(root);
                Assert.Same(inner, handler.HitTest(new SKPoint(20f, 20f)));
                Assert.Same(outer, handler.HitTest(new SKPoint(80f, 80f)));

                // 不可见 / 不可用的控件不参与命中。
                inner.IsVisible = false;
                Assert.Same(group, handler.HitTest(new SKPoint(20f, 20f)));
                inner.IsVisible = true;
                inner.IsEnabled = false;
                Assert.Same(group, handler.HitTest(new SKPoint(20f, 20f)));
                inner.IsEnabled = true;
                Assert.Same(inner, handler.HitTest(new SKPoint(20f, 20f)));
            }
        }

        [Fact]
        public void ThePointerIsCapturedOnDown_AndTheCaptureIsReleasedOnUp()
        {
            using (LegEHost host = new LegEHost())
            using (UiRoot root = BuildRoot(host, new LegEStack()))
            {
                LegEStack scene = (LegEStack)root.Root.Items[0];
                PointerProbe probe = new PointerProbe();
                scene.AddAt(probe, new SKRect(0f, 0f, 100f, 40f));
                Layout(root);

                UiEventHandler handler = new UiEventHandler(root);
                handler.OnPointerDown(new PointerPoint(10f, 10f, Dpi));
                Assert.True(handler.IsPointerCaptured);
                Assert.Same(probe, handler.CapturedWidget);

                handler.OnPointerMove(new PointerPoint(20f, 20f, Dpi));
                Assert.Equal(1, probe.PointerMoveCount);

                handler.OnPointerUp(new PointerPoint(20f, 20f, Dpi));
                Assert.False(handler.IsPointerCaptured);
                Assert.Equal(1, probe.PointerUpCount);
            }
        }

        [Fact]
        public void CaptureLost_TellsTheCapturer_AndClosesThePopups()
        {
            using (LegEHost host = new LegEHost())
            using (UiRoot root = BuildRoot(host, new LegEStack()))
            {
                LegEStack scene = (LegEStack)root.Root.Items[0];
                PointerProbe probe = new PointerProbe();
                scene.AddAt(probe, new SKRect(0f, 0f, 100f, 40f));
                Layout(root);

                // 轻量层画在自己表面里，宿主没有独立弹层窗口、也不会因开层抢焦点。
                // 这一条守的还是"宿主不在了就收层"的老契约；重量层另见下面两条。
                host.Popups.AcceptHeavy = false;

                UiEventHandler handler = new UiEventHandler(root);
                handler.OnPointerDown(new PointerPoint(10f, 10f, Dpi));
                Assert.True(handler.Popups.Show(new FakePopupContent(new SKRect(0f, 0f, 60f, 60f), 3, 20f)));
                Assert.Equal(PopupMode.Lightweight, handler.Popups.Mode);

                handler.OnCaptureLost();
                Assert.False(handler.IsPointerCaptured);
                Assert.Equal(1, probe.CaptureLostCount);
                Assert.False(handler.Popups.IsOpen);
            }
        }

        /// <summary>
        /// 真机缺陷「重量层弹层打开后立刻自己关掉」的红相判据。
        ///
        /// 宿主开重量层时焦点会移进弹层窗口，主控件随即 LostFocus → BlurGrid + CaptureLost。
        /// 旧实现在 OnCaptureLost 末尾无条件 Popups.Close()，于是刚打开的层被自己收掉；
        /// Avalonia 更严重：那次 Close 会回灌到 Popup.IsOpen=false，正好落在
        /// IsOpen=true 的 setter 里，构成重入关闭。
        ///
        /// 本条同时钉住"关机制没被触发"（HideCount==0），而不只是看 IsOpen：
        /// 只看 IsOpen 会被"Close 之后又重新 Show 了一次"这类假修法骗过去。
        /// </summary>
        [Fact]
        public void HeavyPopupSurvivesTheFocusLossCausedByOpeningItself()
        {
            using (LegEHost host = new LegEHost())
            using (UiRoot root = BuildRoot(host, new LegEStack()))
            {
                LegEStack scene = (LegEStack)root.Root.Items[0];
                PointerProbe probe = new PointerProbe();
                scene.AddAt(probe, new SKRect(0f, 0f, 100f, 40f));
                Layout(root);

                UiEventHandler handler = new UiEventHandler(root);
                handler.OnPointerDown(new PointerPoint(10f, 10f, Dpi));

                host.Popups.AcceptHeavy = true;
                Assert.True(handler.Popups.Show(new FakePopupContent(new SKRect(0f, 0f, 60f, 60f), 3, 20f)));
                Assert.Equal(PopupMode.Heavy, handler.Popups.Mode);
                Assert.True(handler.Popups.IsOpen);

                // 打开动作自身引发的那一次失焦。
                handler.OnCaptureLost();

                Assert.True(probe.CaptureLostCount == 1, "捕获者仍要收到回滚通知，实际=" + probe.CaptureLostCount);
                Assert.False(handler.IsPointerCaptured);
                Assert.True(handler.Popups.IsOpen, "刚打开的重量层不能被自己的失焦链路收掉");
                Assert.Equal(PopupMode.Heavy, handler.Popups.Mode);
                Assert.True(host.Popups.HideCount == 0,
                    "关机制不该被触发（旧实现会在这里向宿主要一次收层），实际=" + host.Popups.HideCount);
            }
        }

        /// <summary>正对照：豁免只给"开层那一次"，用户真的切走窗口仍要按既有契约收层。</summary>
        [Fact]
        public void HeavyPopupClosesOnARealSecondFocusLoss()
        {
            using (LegEHost host = new LegEHost())
            using (UiRoot root = BuildRoot(host, new LegEStack()))
            {
                UiEventHandler handler = new UiEventHandler(root);
                host.Popups.AcceptHeavy = true;
                Assert.True(handler.Popups.Show(new FakePopupContent(new SKRect(0f, 0f, 60f, 60f), 3, 20f)));
                Assert.Equal(PopupMode.Heavy, handler.Popups.Mode);

                handler.OnCaptureLost();   // 开层引发的失焦
                Assert.True(handler.Popups.IsOpen);

                handler.OnCaptureLost();   // 用户真的切走了窗口
                Assert.False(handler.Popups.IsOpen);
                Assert.Equal(1, host.Popups.HideCount);
            }
        }

        [Fact]
        public void TextInput_GoesOnlyToTheFocusedWidget()
        {
            using (LegEHost host = new LegEHost())
            using (UiRoot root = BuildRoot(host, new LegEStack()))
            {
                LegEStack scene = (LegEStack)root.Root.Items[0];
                TextProbe focused = new TextProbe();
                TextProbe other = new TextProbe();
                scene.AddAt(focused, new SKRect(0f, 0f, 50f, 20f));
                scene.AddAt(other, new SKRect(0f, 20f, 50f, 40f));
                Layout(root);

                UiEventHandler handler = new UiEventHandler(root);
                root.SetFocus(focused);

                handler.OnTextInput(new TextInputEvent("a"));
                handler.OnComposition(new TextCompositionEvent("ni", 0, 2));
                handler.OnCompositionCompleted("你");

                Assert.Equal(new[] { "a" }, focused.Inputs);
                Assert.Equal(new[] { "ni" }, focused.Compositions);
                Assert.Equal(new[] { "你" }, focused.Completions);
                Assert.Empty(other.Inputs);
                Assert.Empty(other.Compositions);
                Assert.Empty(other.Completions);
            }
        }

        [Fact]
        public void TheModifierState_IsTakenFromTheKeyEvent()
        {
            using (LegEHost host = new LegEHost())
            using (UiRoot root = BuildRoot(host, new LegEStack()))
            {
                UiEventHandler handler = new UiEventHandler(root);

                handler.OnKeyDown(new KeyInfo(KeyAction.Left, shift: true));
                Assert.True(handler.Modifiers.Shift);
                Assert.False(handler.Modifiers.Control);
                Assert.False(handler.Modifiers.Alt);

                handler.OnKeyUp(new KeyInfo(KeyAction.Left));
                Assert.True(handler.Modifiers.None);
            }
        }

        /// <summary>可获焦且能处理按键的探针。</summary>
        private sealed class KeyProbe : LegEWidget, IUiKeyHandler, IUiFocusable
        {
            /// <summary>是否消费按键。</summary>
            public bool Consume { get; set; }

            /// <summary>收到的按键次数。</summary>
            public int KeyCount { get; private set; }

            /// <inheritdoc />
            public bool CanFocus { get; set; } = true;

            /// <inheritdoc />
            public void FocusIn()
            {
            }

            /// <inheritdoc />
            public void FocusOut()
            {
            }

            /// <inheritdoc />
            public bool OnKey(KeyInfo key)
            {
                KeyCount++;
                return Consume;
            }
        }

        /// <summary>能处理文本输入的探针。</summary>
        private sealed class TextProbe : LegEWidget, IUiTextInputHandler, IUiFocusable
        {
            /// <summary>收到的字符输入。</summary>
            public List<string> Inputs { get; } = new List<string>();

            /// <summary>收到的组合串。</summary>
            public List<string> Compositions { get; } = new List<string>();

            /// <summary>收到的组合提交。</summary>
            public List<string> Completions { get; } = new List<string>();

            /// <inheritdoc />
            public bool CanFocus { get; set; } = true;

            /// <inheritdoc />
            public void FocusIn()
            {
            }

            /// <inheritdoc />
            public void FocusOut()
            {
            }

            /// <inheritdoc />
            public bool OnTextInput(string text)
            {
                Inputs.Add(text);
                return true;
            }

            /// <inheritdoc />
            public bool OnComposition(string composing, int start, int length)
            {
                Compositions.Add(composing);
                return true;
            }

            /// <inheritdoc />
            public bool OnCompositionCompleted(string text)
            {
                Completions.Add(text);
                return true;
            }
        }

        /// <summary>能处理指针的探针。</summary>
        private sealed class PointerProbe : LegEWidget, IUiPointerHandler
        {
            /// <summary>按下次数。</summary>
            public int PointerDownCount { get; private set; }

            /// <summary>移动次数。</summary>
            public int PointerMoveCount { get; private set; }

            /// <summary>抬起次数。</summary>
            public int PointerUpCount { get; private set; }

            /// <summary>捕获丢失次数。</summary>
            public int CaptureLostCount { get; private set; }

            /// <inheritdoc />
            public bool OnPointerDown(PointerPoint point)
            {
                PointerDownCount++;
                return true;
            }

            /// <inheritdoc />
            public bool OnPointerMove(PointerPoint point)
            {
                PointerMoveCount++;
                return true;
            }

            /// <inheritdoc />
            public bool OnPointerUp(PointerPoint point)
            {
                PointerUpCount++;
                return true;
            }

            /// <inheritdoc />
            public void OnPointerCaptureLost()
            {
                CaptureLostCount++;
            }
        }

        /// <summary>可控的弹层内容。</summary>
        private sealed class FakePopupContent : IPopupContent
        {
            private readonly List<string> _items = new List<string>();

            /// <summary>构造内容。</summary>
            /// <param name="surfaceBounds">表面坐标下的矩形。</param>
            /// <param name="itemCount">候选项数量。</param>
            /// <param name="itemHeight">单项高度。</param>
            public FakePopupContent(SKRect surfaceBounds, int itemCount, float itemHeight)
            {
                SurfaceBounds = surfaceBounds;
                ContentBounds = surfaceBounds;
                ItemHeight = itemHeight;
                for (int i = 0; i < itemCount; i++) _items.Add("item" + i);
            }

            /// <inheritdoc />
            public IReadOnlyList<string> Items
            {
                get { return _items; }
            }

            /// <inheritdoc />
            public int SelectedIndex { get; set; } = -1;

            /// <inheritdoc />
            public int OwnerCellIndex { get; set; } = -1;

            /// <inheritdoc />
            public object? Payload
            {
                get { return null; }
            }

            /// <inheritdoc />
            public float ItemHeight { get; }

            /// <inheritdoc />
            public SKRect ContentBounds { get; }

            /// <inheritdoc />
            public SKRect SurfaceBounds { get; }

            /// <inheritdoc />
            public void PaintContent(SKCanvas canvas, UiTheme theme, UiPaints paints)
            {
                canvas.DrawRect(SurfaceBounds, paints.PopupBg);
            }

            /// <inheritdoc />
            public bool SelectItem(int index)
            {
                if (index < 0 || index >= _items.Count) return false;
                SelectedIndex = index;
                return true;
            }
        }
    }
}
