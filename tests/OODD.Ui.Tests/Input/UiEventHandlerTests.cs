// L4 输入的验收：命中、指针捕获、焦点、焦序、滚轮。
//
// 每条断言都配了反证：
//   · "捕获期间移动只给捕获者"与"释放捕获后移动给命中者"成对出现——
//     只有成对，路由规则的开关才显形；
//   · "滚轮界内被消费"与"界外不被消费"、"到头不被消费"成对出现；
//   · Tab 与 Shift+Tab 的落点必须不同，否则方向开关等于没接。

using System;
using SkiaSharp;
using Xunit;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Input;
using OODD.Ui.Editors;
using OODD.Ui.Controls;

namespace OODD.Ui.Tests.Input
{
    /// <summary>输入腿的验收用例。</summary>
    public class UiEventHandlerTests
    {
        [Fact]
        public void HitTest_PicksDeepest_AndSkipsInvisibleAndDisabled()
        {
            using TestScene scene = new TestScene(new LegTestHost());

            TestStack inner = new TestStack();
            PointerProbe target = new PointerProbe();
            inner.AddAt(target, new SKRect(10f, 10f, 60f, 40f));
            scene.Stack.AddAt(inner, new SKRect(0f, 0f, 100f, 100f));
            scene.Layout();

            SKPoint inside = new SKPoint(20f, 20f);

            // 甲：最深的命中控件
            Assert.Same(target, scene.Handler.HitTest(inside));

            // 乙：不可见 → 不参与命中，命中退到它的父
            target.IsVisible = false;
            Assert.Same(inner, scene.Handler.HitTest(inside));

            // 丙：不可用 → 同样不参与命中
            target.IsVisible = true;
            target.IsEnabled = false;
            Assert.Same(inner, scene.Handler.HitTest(inside));

            // 丁：自顶向下——后加的兄弟压在上面
            target.IsEnabled = true;
            PointerProbe overlay = new PointerProbe();
            inner.AddAt(overlay, new SKRect(10f, 10f, 60f, 40f));
            scene.Layout();
            Assert.Same(overlay, scene.Handler.HitTest(inside));
        }

        [Fact]
        public void PointerCapture_RoutesMoveToCapturer_AndReleasesOnUp()
        {
            using TestScene scene = new TestScene(new LegTestHost());

            PointerProbe a = new PointerProbe();
            PointerProbe b = new PointerProbe();
            scene.Stack.AddAt(a, new SKRect(0f, 0f, 50f, 50f));
            scene.Stack.AddAt(b, new SKRect(60f, 0f, 110f, 50f));
            scene.Layout();

            scene.Handler.OnPointerDown(new PointerPoint(10f, 10f, 96f));
            Assert.Same(a, scene.Handler.CapturedWidget);
            Assert.Equal(1, a.DownCount);

            // 捕获期间：移动即使落在 b 上，也只送给捕获者 a
            scene.Handler.OnPointerMove(new PointerPoint(80f, 10f, 96f));
            Assert.Equal(1, a.MoveCount);
            Assert.Equal(0, b.MoveCount);

            // 释放之后：移动回到命中路由，b 收得到
            scene.Handler.OnPointerUp(new PointerPoint(80f, 10f, 96f));
            Assert.Equal(1, a.UpCount);
            Assert.False(scene.Handler.IsPointerCaptured);

            scene.Handler.OnPointerMove(new PointerPoint(80f, 10f, 96f));
            Assert.Equal(1, b.MoveCount);
            Assert.Equal(1, a.MoveCount);
        }

        [Fact]
        public void CaptureLost_RollsBackPendingWork_AndOnlyThatPathDoes()
        {
            using TestScene scene = new TestScene(new LegTestHost());

            PointerProbe probe = new PointerProbe();
            scene.Stack.AddAt(probe, new SKRect(0f, 0f, 50f, 50f));
            scene.Layout();

            scene.Handler.OnPointerDown(new PointerPoint(10f, 10f, 96f));
            Assert.True(probe.Pending);
            Assert.Equal(0, probe.CaptureLostCount);

            scene.Handler.OnCaptureLost();
            Assert.False(probe.Pending);
            Assert.Equal(1, probe.CaptureLostCount);
            Assert.False(scene.Handler.IsPointerCaptured);

            // 反证：不发捕获丢失时，未决操作不会被顺带清掉——
            // 说明上面那次回滚确实是捕获丢失这条路径干的。
            scene.Handler.OnPointerDown(new PointerPoint(10f, 10f, 96f));
            Assert.True(probe.Pending);
            Assert.Equal(1, probe.CaptureLostCount);
        }

        [Fact]
        public void Tab_WalksFocusRing_Forward_And_Backward()
        {
            using TestScene scene = new TestScene(new LegTestHost());

            FocusProbe p1 = new FocusProbe();
            FocusProbe p2 = new FocusProbe();
            FocusProbe skipped = new FocusProbe { CanFocus = false };
            FocusProbe p3 = new FocusProbe();
            scene.Stack.AddAt(p1, new SKRect(0f, 0f, 10f, 10f));
            scene.Stack.AddAt(p2, new SKRect(20f, 0f, 30f, 10f));
            scene.Stack.AddAt(skipped, new SKRect(40f, 0f, 50f, 10f));
            scene.Stack.AddAt(p3, new SKRect(60f, 0f, 70f, 10f));
            scene.Layout();

            scene.Root.SetFocus(null);
            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Tab));
            Assert.Same(p1, scene.Root.FocusedWidget);

            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Tab));
            Assert.Same(p2, scene.Root.FocusedWidget);   // 不可获焦的 skipped 被跳过

            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Tab));
            Assert.Same(p3, scene.Root.FocusedWidget);

            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Tab));
            Assert.Same(p1, scene.Root.FocusedWidget);   // 环绕

            // 反证：Shift+Tab 走反方向，落点与正向不同
            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Tab, shift: true));
            Assert.Same(p3, scene.Root.FocusedWidget);
        }

        [Fact]
        public void ArrowKeys_MoveAmongSiblings_HomeEndJumpToEnds()
        {
            using TestScene scene = new TestScene(new LegTestHost());

            FocusProbe p1 = new FocusProbe();
            FocusProbe p2 = new FocusProbe();
            FocusProbe p3 = new FocusProbe();
            scene.Stack.AddAt(p1, new SKRect(0f, 0f, 10f, 10f));
            scene.Stack.AddAt(p2, new SKRect(20f, 0f, 30f, 10f));
            scene.Stack.AddAt(p3, new SKRect(40f, 0f, 50f, 10f));
            scene.Layout();

            scene.Root.SetFocus(p2);
            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Left));
            Assert.Same(p1, scene.Root.FocusedWidget);

            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Right));
            Assert.Same(p2, scene.Root.FocusedWidget);

            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Right));
            Assert.Same(p3, scene.Root.FocusedWidget);

            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Home));
            Assert.Same(p1, scene.Root.FocusedWidget);

            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.End));
            Assert.Same(p3, scene.Root.FocusedWidget);
        }

        [Fact]
        public void EditKey_EntersEditMode_AndOnlyTheEditKeyDoes()
        {
            using TestScene scene = new TestScene(new LegTestHost());

            TextEditor editor = new TextEditor("Name", "abc");
            scene.Stack.AddAt(editor, new SKRect(0f, 0f, 80f, 20f));
            scene.Layout();
            scene.Root.SetFocus(editor);

            Assert.False(editor.IsEditing);
            scene.Handler.OnKeyDown(new KeyInfo(UiEditKey.Action));
            Assert.True(editor.IsEditing);

            // 反证：别的功能键不进编辑态
            scene.Root.SetFocus(null);
            scene.Root.SetFocus(editor);
            Assert.False(editor.IsEditing);
            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.PageUp));
            Assert.False(editor.IsEditing);
        }

        [Fact]
        public void Wheel_IsConsumedInsideBounds_NotOutside()
        {
            using TestScene scene = new TestScene(new LegTestHost());

            UiViewport viewport = new UiViewport { ContentHeight = 400f, RowHeight = 24f, WheelLines = 3f };
            scene.Stack.AddAt(viewport, new SKRect(0f, 0f, 100f, 60f));
            scene.Layout();

            // 甲：界内 → 消费，视图真的滚了
            scene.Handler.OnPointerWheel(new PointerPoint(50f, 30f, 96f), -120f);
            Assert.True(scene.Handler.LastWheelConsumed);
            Assert.True(viewport.ScrollOffset > 0f);

            // 乙：界外 → 不消费，交给父级或宿主；视图也不能动
            float before = viewport.ScrollOffset;
            scene.Handler.OnPointerWheel(new PointerPoint(150f, 150f, 96f), -120f);
            Assert.False(scene.Handler.LastWheelConsumed);
            Assert.Equal(before, viewport.ScrollOffset);
        }

        [Fact]
        public void Wheel_AtScrollLimit_IsNotConsumed()
        {
            using TestScene scene = new TestScene(new LegTestHost());

            UiViewport viewport = new UiViewport { ContentHeight = 400f, RowHeight = 24f, WheelLines = 3f };
            scene.Stack.AddAt(viewport, new SKRect(0f, 0f, 100f, 60f));
            scene.Layout();

            for (int i = 0; i < 8; i++)
            {
                scene.Handler.OnPointerWheel(new PointerPoint(50f, 30f, 96f), -120f);
            }
            Assert.Equal(viewport.MaxScroll, viewport.ScrollOffset);   // 现场量取：确实到底了

            float atLimit = viewport.ScrollOffset;
            scene.Handler.OnPointerWheel(new PointerPoint(50f, 30f, 96f), -120f);
            Assert.False(scene.Handler.LastWheelConsumed);
            Assert.Equal(atLimit, viewport.ScrollOffset);
        }

        [Fact]
        public void Wheel_NotConsumedByChild_ReachesTheParent()
        {
            using TestScene scene = new TestScene(new LegTestHost());

            WheelProbe parent = new WheelProbe();
            UiViewport viewport = new UiViewport { ContentHeight = 400f, RowHeight = 24f, WheelLines = 3f };
            parent.Add(viewport);
            scene.Stack.AddAt(parent, new SKRect(0f, 0f, 100f, 60f));
            scene.Layout();

            // 视图还能滚 → 孩子消费，父级不参与
            scene.Handler.OnPointerWheel(new PointerPoint(50f, 30f, 96f), -120f);
            Assert.True(scene.Handler.LastWheelConsumed);
            Assert.Equal(0, parent.WheelCount);

            // 滚到孩子消费不动为止
            int guard = 0;
            while (viewport.ScrollOffset < viewport.MaxScroll && guard < 64)
            {
                scene.Handler.OnPointerWheel(new PointerPoint(50f, 30f, 96f), -120f);
                guard++;
            }
            Assert.Equal(viewport.MaxScroll, viewport.ScrollOffset);
            int beforeEscalation = parent.WheelCount;   // 现场量取：到头之前父级一次都没参与

            // 再滚一次：孩子不消费，滚轮交给父级
            scene.Handler.OnPointerWheel(new PointerPoint(50f, 30f, 96f), -120f);
            Assert.True(scene.Handler.LastWheelConsumed);
            Assert.Equal(beforeEscalation + 1, parent.WheelCount);

            // 反证：父级也拒收 → 谁都不消费，宿主可以自己滚
            parent.Accept = false;
            scene.Handler.OnPointerWheel(new PointerPoint(50f, 30f, 96f), -120f);
            Assert.False(scene.Handler.LastWheelConsumed);
            Assert.Equal(beforeEscalation + 1, parent.WheelCount);
        }

        [Fact]
        public void Modifiers_AreUnified_AndFollowKeyEvents()
        {
            using TestScene scene = new TestScene(new LegTestHost());

            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Left, shift: true, control: true));
            Assert.True(scene.Handler.Modifiers.Shift);
            Assert.True(scene.Handler.Modifiers.Control);
            Assert.False(scene.Handler.Modifiers.Alt);
            Assert.False(scene.Handler.Modifiers.None);

            scene.Handler.OnKeyUp(new KeyInfo(KeyAction.None));
            Assert.True(scene.Handler.Modifiers.None);
        }

        [Fact]
        public void Focus_LivesOnlyInUiRoot_DirectSetFocusIsSeenByTheHandler()
        {
            using TestScene scene = new TestScene(new LegTestHost());

            FocusProbe p1 = new FocusProbe();
            FocusProbe p2 = new FocusProbe();
            scene.Stack.AddAt(p1, new SKRect(0f, 0f, 10f, 10f));
            scene.Stack.AddAt(p2, new SKRect(20f, 0f, 30f, 10f));
            scene.Layout();

            // 绕过处理器直接设焦点：处理器必须看到同一份状态，
            // 焦点只存在 UiRoot 一处，处理器不另存一份。
            scene.Root.SetFocus(p1);
            Assert.Equal(1, p1.FocusInCount);
            Assert.True(p1.IsFocused);
            Assert.Same(p1, scene.Root.FocusedWidget);

            // 处理器驱动焦点移动：旧控件收到失焦，新控件收到获焦
            scene.Handler.OnKeyDown(new KeyInfo(KeyAction.Tab));
            Assert.Same(p2, scene.Root.FocusedWidget);
            Assert.Equal(1, p1.FocusOutCount);
            Assert.False(p1.IsFocused);
            Assert.Equal(1, p2.FocusInCount);
            Assert.True(p2.IsFocused);
        }

        [Fact]
        public void ClickOnEmptySpace_ClearsFocus_AndCommitsPendingEdit()
        {
            using TestScene scene = new TestScene(new LegTestHost());

            TextEditor editor = new TextEditor("Name", "abc");
            scene.Stack.AddAt(editor, new SKRect(0f, 0f, 80f, 20f));
            scene.Layout();

            int commits = 0;
            editor.ValueCommitted += _ => commits++;

            scene.Handler.OnPointerDown(new PointerPoint(10f, 10f, 96f));
            Assert.Same(editor, scene.Root.FocusedWidget);
            scene.Handler.OnTextInput(new TextInputEvent("d"));
            Assert.Equal(0, commits);

            // 点空白：焦点清掉，未决编辑就此结掉
            scene.Handler.OnPointerDown(new PointerPoint(150f, 150f, 96f));
            Assert.Null(scene.Root.FocusedWidget);
            Assert.Equal(1, commits);
        }

        // ---------- 输入法组合协议 ----------
        //
        // IsCompositionReported 在内核是"私有账本 + 一个只读口"：以前零消费者，
        // 是 U17 审计里挂了号的"写了没人用"。这三条用例把它的完整生命周期钉住——
        // 组合开始前是 false，组合期间是 true，提交/换焦点/直接打字后回 false。
        // 桥替身 (FakeTextInputSource) 记账，"Start 不许重发"这类协议条款也有了判据。

        [Fact]
        public void Composition_StartsOnce_UpdatesAndEndsWithTheHostBridge()
        {
            using TestScene scene = new TestScene(new LegTestHost());
            FakeTextInputSource bridge = new FakeTextInputSource();
            scene.Host.TextBridge = bridge;

            TextEditor editor = new TextEditor("Name", "");
            scene.Stack.AddAt(editor, new SKRect(0f, 0f, 80f, 20f));
            scene.Layout();
            scene.Root.SetFocus(editor);

            // 组合没开始：账本平着，内核也没挂组合
            Assert.Equal(0, bridge.StartCount);
            Assert.False(scene.Handler.IsCompositionReported);

            scene.Handler.OnComposition(new TextCompositionEvent("zh", 0, 2));
            Assert.True(scene.Handler.IsCompositionReported);
            Assert.Equal(1, bridge.StartCount);
            Assert.Equal(1, bridge.UpdateCount);
            Assert.Equal("zh", bridge.LastComposing);
            Assert.Equal(2, bridge.LastCaretOffset);

            // 同一格继续组合：Start 不许重发——重发一次，宿主就重建一次候选窗，
            // 字还没选完窗就跳回第一个候选。这条是协议的核心，关掉目标判断它就红。
            scene.Handler.OnComposition(new TextCompositionEvent("zhong", 0, 5));
            Assert.Equal(1, bridge.StartCount);
            Assert.Equal(2, bridge.UpdateCount);
            Assert.Equal("zhong", bridge.LastComposing);

            scene.Handler.OnCompositionCompleted("中");
            Assert.False(scene.Handler.IsCompositionReported);
            Assert.Equal(1, bridge.EndCount);
            Assert.Equal("中", bridge.LastCommitted);
            Assert.Equal("中", editor.Text);
        }

        [Fact]
        public void DirectTyping_AfterComposition_ClosesTheHostBridge()
        {
            using TestScene scene = new TestScene(new LegTestHost());
            FakeTextInputSource bridge = new FakeTextInputSource();
            scene.Host.TextBridge = bridge;

            TextEditor editor = new TextEditor("Name", "");
            scene.Stack.AddAt(editor, new SKRect(0f, 0f, 80f, 20f));
            scene.Layout();
            scene.Root.SetFocus(editor);

            scene.Handler.OnComposition(new TextCompositionEvent("zh", 0, 2));
            Assert.True(scene.Handler.IsCompositionReported);

            // 直接键入的正文不属于任何组合：上一笔组合必须就地收掉，
            // 否则宿主以为仍在组合里，候选窗一直挂着。
            scene.Handler.OnTextInput(new TextInputEvent("a"));
            Assert.False(scene.Handler.IsCompositionReported);
            Assert.Equal(1, bridge.EndCount);
            Assert.Equal(string.Empty, bridge.LastCommitted);

            // 反证：没有挂着的组合时直接打字，桥上的 End 不再动——
            // 说明上面那次 End 确实是"直接键入收尾"这条路径干的，不是打字顺带的。
            scene.Handler.OnTextInput(new TextInputEvent("b"));
            Assert.Equal(1, bridge.EndCount);
        }

        [Fact]
        public void FocusLeavingComposingCell_ClosesTheHostBridge()
        {
            using TestScene scene = new TestScene(new LegTestHost());
            FakeTextInputSource bridge = new FakeTextInputSource();
            scene.Host.TextBridge = bridge;

            TextEditor first = new TextEditor("A", "");
            TextEditor second = new TextEditor("B", "");
            scene.Stack.AddAt(first, new SKRect(0f, 0f, 80f, 20f));
            scene.Stack.AddAt(second, new SKRect(0f, 30f, 80f, 50f));
            scene.Layout();

            scene.Handler.OnPointerDown(new PointerPoint(10f, 10f, 96f));
            scene.Handler.OnComposition(new TextCompositionEvent("zh", 0, 2));
            Assert.True(scene.Handler.IsCompositionReported);
            Assert.Equal(0, bridge.EndCount);

            // 焦点换了人：上一格没结完的组合收掉，候选窗不许挂在旧格上
            scene.Handler.OnPointerDown(new PointerPoint(10f, 40f, 96f));
            Assert.False(scene.Handler.IsCompositionReported);
            Assert.Equal(1, bridge.EndCount);
            Assert.Same(second, scene.Root.FocusedWidget);
        }
    }
}
